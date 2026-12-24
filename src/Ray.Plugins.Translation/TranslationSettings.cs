using System.Security.Cryptography;
using System.Text;

namespace Ray.Plugins.Translation;

public enum TranslationProvider { Azure, Baidu, DeepSeek, Qwen }

internal readonly record struct TranslationSelection(TranslationProvider Provider, string ServiceName,
    bool Automatic, bool Configured, long Version);

public sealed class TranslationSettings
{
    private readonly string root;
    private string path = "";
    private readonly Lock gate = new();
    private byte[]? encrypted;
    private string account = "";

    private long version;
    public TranslationProvider Provider { get; private set; }
    public string ServiceName => Provider switch
    {
        TranslationProvider.Baidu => "百度翻译",
        TranslationProvider.Qwen => "通义千问",
        _ => Provider.ToString()
    };
    public bool AutoTranslate { get; set; }
    public bool HasKey { get { lock (gate) return encrypted != null; } }
    public string Account { get { lock (gate) return account; } }

    internal TranslationSelection Snapshot()
    {
        lock (gate) return new(Provider, ServiceName, AutoTranslate, encrypted != null, version);
    }

    public TranslationSettings(string root, TranslationProvider provider = TranslationProvider.Azure)
    {
        this.root = root;
        Select(provider, false);
    }

    public void Select(TranslationProvider provider, bool automatic)
    {
        if (!Enum.IsDefined(provider)) throw new ArgumentOutOfRangeException(nameof(provider));
        lock (gate)
        {
            version++;
            Provider = provider;
            AutoTranslate = automatic;
            path = Path.Combine(root, provider == TranslationProvider.Azure
                ? "translator.dpapi" : $"translator-{provider.ToString().ToLowerInvariant()}.dpapi");
            encrypted = null;
            account = "";
            Load();
        }
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(path)) return;
            var data = ReadFile();
            account = Decode(data).Account;
            encrypted = data;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException or ArgumentException)
        {
            // Leave an unreadable file intact until the user replaces or clears it.
        }
    }

    public void Save(string key, string account)
    {
        lock (gate)
        {
            key = key.Trim();
            account = account.Trim().ToLowerInvariant();
            Validate(key, account);
            var plain = Encoding.UTF8.GetBytes(account + "\n" + key);
            byte[] data;
            try { data = ProtectedData.Protect(plain, Entropy, DataProtectionScope.CurrentUser); }
            finally { CryptographicOperations.ZeroMemory(plain); }
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temp = path + "." + Guid.NewGuid().ToString("N");
            try
            {
                File.WriteAllBytes(temp, data);
                File.Move(temp, path, overwrite: true);
                version++;
                encrypted = data;
                this.account = account;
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
            version++;
            encrypted = null;
            account = "";
        }
    }

    internal (string Key, string Account)? Read(TranslationSelection selection)
    {
        lock (gate)
        {
            if (selection.Version != version || selection.Provider != Provider || encrypted == null) return null;
            // Another session may have removed or replaced the key while a query was open.
            if (!File.Exists(path) || !ReadFile().AsSpan().SequenceEqual(encrypted))
            {
                encrypted = null;
                account = "";
                AutoTranslate = false;
                return null;
            }
            return Decode(encrypted);
        }
    }

    // Keep the original Azure format and bind other credentials to distinct purposes.
    private byte[]? Entropy => Provider == TranslationProvider.Azure ? null : Encoding.UTF8.GetBytes($"Ray.{Provider}");

    private byte[] ReadFile()
    {
        using var stream = File.OpenRead(path);
        if (stream.Length is <= 0 or > 16384) throw new IOException("Invalid translation credential file");
        var bytes = new byte[(int)stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }

    private (string Key, string Account) Decode(byte[] data)
    {
        byte[] plain;
        try { plain = ProtectedData.Unprotect(data, Entropy, DataProtectionScope.CurrentUser); }
        catch (CryptographicException) when (Provider != TranslationProvider.Azure)
        {
            // Read pre-0.0.8 settings in place. New saves always use the Ray purpose.
            plain = ProtectedData.Unprotect(data, Encoding.UTF8.GetBytes($"Anzu.{Provider}"), DataProtectionScope.CurrentUser);
        }
        try
        {
            var separator = Array.IndexOf(plain, (byte)'\n');
            if (separator < 0) throw new CryptographicException();
            var account = Encoding.UTF8.GetString(plain, 0, separator);
            var key = Encoding.UTF8.GetString(plain.AsSpan(separator + 1));
            Validate(key, account);
            return (key, account);
        }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    private void Validate(string key, string account)
    {
        if (key.Length is 0 or > 512 || key.Any(c => c is < '!' or > '~'))
            throw new ArgumentException("请检查密钥，不能包含空格或换行。");
        if (Provider == TranslationProvider.Baidu && (account.Length is 0 or > 64 || !account.All(char.IsAsciiDigit)))
            throw new ArgumentException("请填写百度翻译开放平台的数字 APP ID。");
        if (Provider is TranslationProvider.DeepSeek or TranslationProvider.Qwen && account.Length != 0)
            throw new ArgumentException("该服务只需填写 API Key。");
        if (account.Length > 64 || account.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-'))
            throw new ArgumentException("请填写区域代码，例如 eastus。");
    }
}
