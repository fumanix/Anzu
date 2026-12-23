using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace Anzu.App;

internal static class UpdatePayload
{
    internal const int MaxBytes = 8 * 1024 * 1024;
    private const int MaxExpandedBytes = 32 * 1024 * 1024;
    // Anzu Development Only. Trust the key shipped in the running app, never one supplied by the ZIP.
    private const string PublicKey = "MIIBojANBgkqhkiG9w0BAQEFAAOCAY8AMIIBigKCAYEA4NmDIUzv6e7g19wdSi15rRlwupRLa8xGOW3rutX2tuGBh3HkSgNJb6GSSB3xPbt7X8AO/W4mhEk6xLQfFTHlXeNDLeJuUuPufWk3YQnQQDQkHTIRiYEMCqcs5RxcB3brEAKmQ+gixlRvsBoQaXuiFJ4qY4a/FZ/ZKxlfpe6JJshMUAswQqmsmEGih8uqN+AMfE9RHXbXRrAieNqwDQWp4YBIzN0bbc6Wwq0lh02QkBzgkbXcPfGv61ebfCcs9sitdChaLoekv0XgjKFntMOcEWKXavdHLMkMrGa10o747l2CDYwKLCrgkGnYh6POnVntquxb9uy6mzAI4xJuRIA8CgLvfUFFNP3iI/sZTBP9XqLv/TVnWS6PQHbdfd4wr1SkpVs/QS1mBV2Tvk7xtO32L5yC9bMu66SC9wb1xTDML6ilyrqQQf0TKD1bv7lZS0luHmGURWe/aogtj2aCUFVgWpGey6CketUitsf2Lte3MUv/xIm36l6YBNwZ5EMC9hrNAgMBAAE=";
    private static readonly string[] Files =
    [
        "Anzu.exe", "Anzu.dll", "Anzu.Core.dll", "Anzu.runtimeconfig.json",
        "Anzu.deps.json", "Microsoft.Search.Interop.dll", "AnzuTray.ico",
        "plugins/Anzu.Plugins.SystemTools.dll", "plugins/Anzu.Plugins.Translation.dll"
    ];

    internal static IReadOnlyDictionary<string, byte[]> Verify(byte[] zip, Version expected)
    {
        if (zip.Length is 0 or > MaxBytes) throw new InvalidDataException("更新包大小异常。");
        using var archive = new ZipArchive(new MemoryStream(zip, writable: false), ZipArchiveMode.Read);
        // Exact count plus exact lookup of every required name also excludes aliases and duplicates.
        if (archive.Entries.Count != Files.Length + 2) throw new InvalidDataException("更新包文件数量异常。");
        var manifest = ReadEntry(archive, "manifest.txt", 4096);
        var signature = ReadEntry(archive, "manifest.sig", 512);
        using var rsa = RSA.Create();
        rsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(PublicKey), out _);
        if (!rsa.VerifyData(manifest, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))
            throw new InvalidDataException("更新包签名无效。");

        // Reconstruct the canonical UTF-8 manifest, including the requested version and exact file order.
        var canonical = new StringBuilder("Anzu-Update-x64 ").Append(expected).Append('\n');
        var remaining = MaxExpandedBytes;
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var name in Files)
        {
            var bytes = ReadEntry(archive, name, remaining);
            remaining -= bytes.Length;
            files.Add(name, bytes);
            canonical.Append(Convert.ToHexString(SHA256.HashData(bytes))).Append("  ").Append(name).Append('\n');
        }
        if (!manifest.AsSpan().SequenceEqual(Encoding.UTF8.GetBytes(canonical.ToString())))
            throw new InvalidDataException("更新包版本或文件校验失败。");
        return files;
    }

    private static byte[] ReadEntry(ZipArchive archive, string name, int limit)
    {
        var entry = archive.GetEntry(name);
        if (entry == null || entry.Length <= 0 || entry.Length > limit)
            throw new InvalidDataException("更新包文件缺失或大小异常。");
        using var stream = entry.Open();
        var bytes = new byte[(int)entry.Length];
        try { stream.ReadExactly(bytes); }
        catch (EndOfStreamException ex) { throw new InvalidDataException("更新包不完整。", ex); }
        if (stream.ReadByte() != -1) throw new InvalidDataException("更新包文件长度异常。");
        return bytes;
    }
}
