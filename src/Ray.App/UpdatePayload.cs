using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace Ray.App;

internal static class UpdatePayload
{
    internal const int MaxBytes = 8 * 1024 * 1024;
    private const int MaxExpandedBytes = 32 * 1024 * 1024;
    // Ray Development Only. Trust the key shipped in the running app, never one supplied by the ZIP.
    private const string PublicKey = "MIIBojANBgkqhkiG9w0BAQEFAAOCAY8AMIIBigKCAYEA6D6evfH7Mw8od7DIyhhbjDW0d6eCVh1l3ojO3S6YlBMyxpEVm4apq/7T+UvDm13nGJ92mvY3V2ABovuZhtb/avZBhoCJQaQf9EFYk08FPg7+jx1sPFfnOoulLZPB8Xuwva+uMVstPt/xgJjVzHJkg5dekUV1qr2SZgiGeKwdiZfNIRvG+noYNXuODHWc6OE2KQg8YtlkSB4eQJ4DIJcSnGLKQZ1JahZgwjpXBaFPK7BEGTHo/KCHaF6ACpvqqM4YSKWKvid4SCRnsXwMUrr+O1Javy1lFKBo54fXhtNQC8cnV5e27D+omcvlP6AG3lsaOlVvXr1Z6ObJLhR9xI5pLm8IRHUchuYDA+4QhMD9rYCkucU6cxkbYtTpCq/qhCIAfnzS3l5+B7BQ4p4ngwx66W8NIZ7Ban5IlFMvrejFObllGITKq3BzmJDWrozm90i8kjna6Rof90T8S2Gwa8TITgCD3x7UxDpBy/cR3NEqvbaKcIpyRFPxEAiBpYboCHBFAgMBAAE=";
    private static readonly string[] Files =
    [
        "Ray.exe", "Ray.dll", "Ray.Core.dll", "Ray.runtimeconfig.json",
        "Ray.deps.json", "Microsoft.Search.Interop.dll", "RayTray.ico",
        "plugins/Ray.Plugins.SystemTools.dll", "plugins/Ray.Plugins.Translation.dll"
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
        var canonical = new StringBuilder("Ray-Update-x64 ").Append(expected).Append('\n');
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
