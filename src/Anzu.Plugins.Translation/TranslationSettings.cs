using System.Security.Cryptography;
using System.Text;

namespace Anzu.Plugins.Translation;

public sealed class TranslationSettings
{
    private readonly string path;
    private readonly Lock gate = new();
    private byte[]? encrypted;
    private string region = "";

    public bool AutoTranslate { get; set; }
    public bool HasKey { get { lock (gate) return encrypted != null; } }
    public string Region { get { lock (gate) return region; } }

    public TranslationSettings(string root)
    {
        path = Path.Combine(root, "translator.dpapi");
        try
        {
            if (!File.Exists(path)) return;
            var data = ReadFile();
            region = Decode(data).Region;
            encrypted = data;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException or ArgumentException)
        {
            // Leave an unreadable file intact until the user replaces or clears it.
        }
    }

    public void Save(string key, string region)
    {
        key = key.Trim();
        region = region.Trim().ToLowerInvariant();
        Validate(key, region);
        var plain = Encoding.UTF8.GetBytes(region + "\n" + key);
        byte[] data;
        try { data = ProtectedData.Protect(plain, null, DataProtectionScope.CurrentUser); }
        finally { CryptographicOperations.ZeroMemory(plain); }
        lock (gate)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temp = path + "." + Guid.NewGuid().ToString("N");
            try
            {
                File.WriteAllBytes(temp, data);
                File.Move(temp, path, overwrite: true);
                encrypted = data;
                this.region = region;
            }
            finally { File.Delete(temp); }
        }
    }

    public void Clear()
    {
        lock (gate)
        {
            try { File.Delete(path); }
            catch (DirectoryNotFoundException) { }
            encrypted = null;
            region = "";
        }
    }

    internal (string Key, string Region)? Read()
    {
        lock (gate)
        {
            if (encrypted == null) return null;
            // Another session may have removed or replaced the key while a query was open.
            if (!File.Exists(path) || !ReadFile().AsSpan().SequenceEqual(encrypted))
            {
                encrypted = null;
                region = "";
                AutoTranslate = false;
                return null;
            }
            return Decode(encrypted);
        }
    }

    private byte[] ReadFile()
    {
        using var stream = File.OpenRead(path);
        if (stream.Length is <= 0 or > 16384) throw new IOException("Invalid translation credential file");
        var bytes = new byte[(int)stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }

    private static (string Key, string Region) Decode(byte[] data)
    {
        var plain = ProtectedData.Unprotect(data, null, DataProtectionScope.CurrentUser);
        try
        {
            var separator = Array.IndexOf(plain, (byte)'\n');
            if (separator < 0) throw new CryptographicException();
            var region = Encoding.UTF8.GetString(plain, 0, separator);
            var key = Encoding.UTF8.GetString(plain.AsSpan(separator + 1));
            Validate(key, region);
            return (key, region);
        }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    private static void Validate(string key, string region)
    {
        if (key.Length is 0 or > 512 || key.Any(c => c is < '!' or > '~'))
            throw new ArgumentException("请检查密钥，不能包含空格或换行。");
        if (region.Length > 64 || region.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-'))
            throw new ArgumentException("请填写区域代码，例如 eastus。");
    }
}
