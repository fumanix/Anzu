using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32;

namespace Anzu.App;

// Only the already installed app may request elevation. The child verifies the signed
// package independently. Neither the destination nor a program to run comes from IPC.
internal static class UpdateInstaller
{
    private const string UninstallKey=@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Anzu.Desktop_is1";
    private const string PipePrefix="Anzu.Update.";
    internal const string Mode="--apply-update";

    internal static void RequireInstalledCopy()
    {
        using var key=Registry.LocalMachine.OpenSubKey(UninstallKey);
        if (key?.GetValue("Inno Setup: App Path") is not string registered ||
            !Path.IsPathFullyQualified(registered) ||
            !string.Equals(Path.Combine(Path.GetFullPath(registered),"Anzu.exe"),Environment.ProcessPath,StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(Path.Combine(AppContext.BaseDirectory,"Anzu.exe"),Environment.ProcessPath,StringComparison.OrdinalIgnoreCase))
            throw new NotSupportedException();
        CheckDirectories(AppContext.BaseDirectory);
    }

    private static void CheckDirectories(string root)
    {
        for (var dir=new DirectoryInfo(Path.Combine(root,"plugins"));dir!=null;dir=dir.Parent)
            if (!dir.Exists || dir.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new IOException();
    }

    internal static async Task StartAsync(byte[] zip,Version version)
    {
        var nonce=Guid.NewGuid().ToString("N");
        var acl=new PipeSecurity();
        using var identity=WindowsIdentity.GetCurrent();
        acl.AddAccessRule(new PipeAccessRule(identity.User!,PipeAccessRights.FullControl,AccessControlType.Allow));
        acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid,null),
            PipeAccessRights.Read|PipeAccessRights.Synchronize,AccessControlType.Allow));
        using var pipe=NamedPipeServerStreamAcl.Create(PipePrefix+nonce,PipeDirection.Out,1,
            PipeTransmissionMode.Byte,PipeOptions.Asynchronous,0,65536,acl);
        using var child=Process.Start(new ProcessStartInfo(Environment.ProcessPath!)
        {
            UseShellExecute=true, Verb="runas", WorkingDirectory=AppContext.BaseDirectory,
            Arguments=$"{Mode} {version} {nonce}"
        }) ?? throw new IOException();
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(45));
        var connected=pipe.WaitForConnectionAsync(timeout.Token);
        var exited=child.WaitForExitAsync();
        if (await Task.WhenAny(connected,exited)!=connected) throw new IOException();
        await connected;
        await pipe.WriteAsync(BitConverter.GetBytes(zip.Length),timeout.Token);
        await pipe.WriteAsync(zip,timeout.Token);
        await pipe.FlushAsync(timeout.Token);
        // Once replacement starts, wait for a definite commit or rollback result.
        await exited;
        if (child.ExitCode==2) throw new InvalidDataException();
        if (child.ExitCode!=0) throw new IOException();
    }

    internal static int Apply(string[] args)
    {
        try
        {
            if (args.Length!=3 || !Version.TryParse(args[1],out var version) || version<=AppUpdates.Current ||
                version.Revision!=-1 || version.Build<0 || version.ToString()!=args[1] ||
                !Guid.TryParseExact(args[2],"N",out var nonce)) return 2;
            RequireInstalledCopy();
            using var pipe=new NamedPipeClientStream(".",PipePrefix+nonce.ToString("N"),PipeDirection.In,
                PipeOptions.Asynchronous,TokenImpersonationLevel.Anonymous);
            pipe.Connect(10000);
            var zip=ReceiveAsync(pipe).GetAwaiter().GetResult();
            var files=UpdatePayload.Verify(zip,version);
            using var registration=Registry.LocalMachine.OpenSubKey(UninstallKey,writable:true)
                ?? throw new IOException();
            string root=AppContext.BaseDirectory;
            using var updateLock=new FileStream(Path.Combine(root,".anzu-update.lock"),FileMode.CreateNew,
                FileAccess.Write,FileShare.None,1,FileOptions.DeleteOnClose);
            var local=FileVersionInfo.GetVersionInfo(Path.Combine(root,"Anzu.exe"));
            if (new Version(local.FileMajorPart,local.FileMinorPart,local.FileBuildPart)!=AppUpdates.Current)
                return 2;
            var displayName=registration.GetValue("DisplayName") as string;
            ReplaceFiles(root,files,()=>
            {
                if (displayName!=null)
                    registration.SetValue("DisplayName",displayName.Replace(AppUpdates.Current.ToString(),version.ToString()));
                try { registration.SetValue("DisplayVersion",version.ToString()); }
                catch
                {
                    if (displayName!=null) registration.SetValue("DisplayName",displayName);
                    throw;
                }
            });
            return 0;
        }
        catch (InvalidDataException) { return 2; }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return 1; }
    }

    private static async Task<byte[]> ReceiveAsync(Stream pipe)
    {
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var size=new byte[4];
        await pipe.ReadExactlyAsync(size,timeout.Token);
        int length=BitConverter.ToInt32(size);
        if (length is <=0 or >UpdatePayload.MaxBytes) throw new InvalidDataException();
        var data=new byte[length];
        await pipe.ReadExactlyAsync(data,timeout.Token);
        return data;
    }

    // Called only with the verifier's fixed file list. Stage on the destination volume.
    internal static void ReplaceFiles(string root,IReadOnlyDictionary<string,byte[]> files,Action commit)
    {
        CheckDirectories(root);
        var plan=new List<(string Target,string Stage,string Backup)>();
        var swapped=new Stack<(string Target,string Backup)>();
        try
        {
            foreach (var (name,bytes) in files.OrderBy(item=>item.Key=="Anzu.exe"))
            {
                var target=Path.Join(root,name);
                if ((File.GetAttributes(target)&(FileAttributes.ReparsePoint|FileAttributes.Directory))!=0)
                    throw new IOException();
                if (new FileInfo(target).Length==bytes.Length && File.ReadAllBytes(target).AsSpan().SequenceEqual(bytes))
                    continue;
                var stage=target+".anzu-new";
                var backup=target+".anzu-old";
                // A previous process may have kept its mapped image alive until exit.
                File.Delete(backup);
                File.Delete(stage);
                plan.Add((target,stage,backup));
                using var file=new FileStream(stage,FileMode.CreateNew,FileAccess.Write,FileShare.None);
                file.Write(bytes);
                file.Flush(true);
            }
            foreach (var item in plan)
            {
                File.Replace(item.Stage,item.Target,item.Backup);
                swapped.Push((item.Target,item.Backup));
            }
            commit();
        }
        catch
        {
            while (swapped.TryPop(out var old))
            {
                // A running image can be renamed but cannot be opened as a ReplaceFile source.
                try { File.Move(old.Backup,old.Target,overwrite:true); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* retain the backup */ }
            }
            throw;
        }
        finally
        {
            foreach (var item in plan) TryRemove(item.Stage);
        }
        foreach (var item in plan) TryRemove(item.Backup);
    }

    private static void TryRemove(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
