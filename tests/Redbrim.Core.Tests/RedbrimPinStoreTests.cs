using Redbrim.Core.Pinning;
using Xunit;

namespace Redbrim.Core.Tests;

public sealed class RedbrimPinStoreTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _pinFile;

    public RedbrimPinStoreTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "RedbrimTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _pinFile = Path.Combine(_tempDir, "Settings", "redbrim-pins.json");
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public void DefaultPathLivesUnderLocalAppDataRedbrimSettings()
    {
        string expected = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Redbrim",
            "Settings",
            "redbrim-pins.json");
        Assert.Equal(expected, RedbrimPinStore.GetDefaultFilePath());
    }

    [Fact]
    public void PinPersistReloadAndUnpinWorksAtomicallyWithNoStrayTempFiles()
    {
        var store = new RedbrimPinStore(_pinFile);
        store.Pin("Global", "  WX  ", "app:wechat", "微信");
        store.Pin("files", "ht", "file:d:\\docs\\2026项目合同.docx", "2026项目合同.docx");

        Assert.True(store.IsPinned("global", "wx", "app:wechat"));
        Assert.True(store.TryGetPinnedKey("GLOBAL", "wx", out var key));
        Assert.Equal("app:wechat", key);

        string settingsDir = Path.GetDirectoryName(_pinFile)!;
        Assert.Empty(Directory.GetFiles(settingsDir, "*.tmp"));

        var reloaded = new RedbrimPinStore(_pinFile);
        reloaded.Load();
        Assert.Equal(2, reloaded.GetAllPins().Count);
        Assert.True(reloaded.IsPinned("global", "wx", "app:wechat"));
        Assert.True(reloaded.IsPinned("files", "HT", "file:d:\\docs\\2026项目合同.docx"));

        reloaded.Pin("global", "wx", "app:wecom", "企业微信");
        Assert.True(reloaded.IsPinned("global", "wx", "app:wecom"));
        Assert.False(reloaded.IsPinned("global", "wx", "app:wechat"));

        Assert.False(reloaded.UnpinIfMatches("global", "wx", "app:wechat"));
        Assert.True(reloaded.UnpinIfMatches("global", "wx", "app:wecom"));
        Assert.False(reloaded.TryGetPinnedKey("global", "wx", out _));

        int cleared = reloaded.ClearAll();
        Assert.Equal(1, cleared);
        Assert.Empty(reloaded.GetAllPins());

        var afterClear = new RedbrimPinStore(_pinFile);
        afterClear.Load();
        Assert.Empty(afterClear.GetAllPins());
    }

    [Fact]
    public void ClearAllOverwritesDiskFileEvenBeforeLoad()
    {
        var writer = new RedbrimPinStore(_pinFile);
        writer.Pin("global", "wx", "app:wechat", "微信");

        // Fresh instance has 0 entries in memory because Load() was not called yet.
        var unloaded = new RedbrimPinStore(_pinFile);
        Assert.Equal(0, unloaded.Count);
        unloaded.ClearAll();

        var verify = new RedbrimPinStore(_pinFile);
        verify.Load();
        Assert.Empty(verify.GetAllPins());
    }

    [Fact]
    public void CorruptJsonRecoversCleanlyWithoutThrowing()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_pinFile)!);
        File.WriteAllText(_pinFile, "{ not valid json !!!");

        var store = new RedbrimPinStore(_pinFile);
        store.Load();
        Assert.Empty(store.GetAllPins());
    }

    [Fact]
    public void EmptyQueryThrowsArgumentException()
    {
        var store = new RedbrimPinStore(_pinFile);
        Assert.Throws<ArgumentException>(() => store.Pin("global", "   ", "app:x"));
    }
}
