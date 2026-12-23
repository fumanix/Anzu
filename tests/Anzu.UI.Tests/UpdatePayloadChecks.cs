using System.IO;
using System.IO.Compression;
using Anzu.App;

internal static partial class Program
{
    private static void VerifyUpdatePayload()
    {
        var current = typeof(UpdatePayload).Assembly.GetName().Version!;
        var version = new Version(current.Major, current.Minor, current.Build);
        void Reject(byte[] bytes, string label, Version? expected = null)
        {
            try { UpdatePayload.Verify(bytes, expected ?? version); }
            catch (InvalidDataException) { Check(true, label); return; }
            Check(false, label);
        }

        Reject([1, 2, 3], "reject malformed update");
        Reject(new byte[UpdatePayload.MaxBytes + 1], "reject oversized update");
        using var buffer = new MemoryStream();
        using (var archive = new ZipArchive(buffer, ZipArchiveMode.Create, true))
        {
            foreach (var name in new[] { "manifest.txt", "manifest.sig", "Anzu.exe", "Anzu.dll",
                "Anzu.Core.dll", "Anzu.runtimeconfig.json", "Anzu.deps.json", "Microsoft.Search.Interop.dll",
                "AnzuTray.ico", "plugins/Anzu.Plugins.SystemTools.dll", "plugins/Anzu.Plugins.Translation.dll" })
            {
                using var stream = archive.CreateEntry(name).Open();
                stream.WriteByte(1);
            }
        }
        Reject(buffer.ToArray(), "reject forged update signature");

        // Release checks can exercise the actual signed ZIP without exposing a private key to tests.
        if (Environment.GetEnvironmentVariable("ANZU_TEST_UPDATE_ZIP") is not { Length: > 0 } path) return;
        var signed = File.ReadAllBytes(path);
        var files = UpdatePayload.Verify(signed, version);
        if (Environment.GetEnvironmentVariable("ANZU_TEST_PREVIOUS_APP") is { Length: > 0 } previous)
        {
            var root = Path.Combine(LocalStore.Root, "upgrade");
            Directory.CreateDirectory(Path.Combine(root, "plugins"));
            foreach (var name in files.Keys) File.Copy(Path.Join(previous, name), Path.Join(root, name));
            var extra = Path.Join(root, "plugins", "custom.json");
            File.WriteAllText(extra, "untouched");
            UpdateInstaller.ReplaceFiles(root, files, () => { });
            Check(files.All(item => File.ReadAllBytes(Path.Join(root, item.Key)).SequenceEqual(item.Value))
                && File.ReadAllText(extra) == "untouched", "signed upgrade from previous staging copy");
        }
        Check(files.Count == 9 && files.ContainsKey("Anzu.exe") && files.ContainsKey("plugins/Anzu.Plugins.Translation.dll"),
            "verify signed application update");
        Reject(signed, "reject wrong update version", new Version(version.Major, version.Minor, version.Build + 1));
        foreach (var name in new[] { "Anzu.dll", "Anzu.exe", "../Anzu.dll", "Anzu-Setup.exe" })
        {
            using var copy = new MemoryStream();
            copy.Write(signed);
            copy.Position = 0;
            using (var archive = new ZipArchive(copy, ZipArchiveMode.Update, true))
            {
                if (name != "Anzu-Setup.exe") archive.GetEntry("Anzu.dll")!.Delete();
                using var stream = archive.CreateEntry(name).Open();
                stream.WriteByte(1);
            }
            Reject(copy.ToArray(), "reject modified update entry " + name);
        }
    }
}
