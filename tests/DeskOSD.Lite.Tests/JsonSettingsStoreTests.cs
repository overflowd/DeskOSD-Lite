using System.IO;
using DeskOSD.Lite.Core.Models;
using DeskOSD.Lite.Core.Services;

namespace DeskOSD.Lite.Tests;

public sealed class JsonSettingsStoreTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"DeskOSD_Lite_Tests_{Guid.NewGuid():N}");

    [Fact]
    public void SaveAndLoad_RoundTripsSelectedMonitorAndManualOffset()
    {
        var path = Path.Combine(_tempDir, "settings.json");
        var store = new JsonSettingsStore(path);

        store.Save(new LiteSettings(SelectedMonitorId: "DISPLAY2#0", ManualOffset: -48.5));
        var loaded = store.Load();

        Assert.Equal("DISPLAY2#0", loaded.SelectedMonitorId);
        Assert.Equal(-48.5, loaded.ManualOffset);
    }

    [Fact]
    public void Load_ReturnsDefaults_WhenJsonIsCorrupt()
    {
        Directory.CreateDirectory(_tempDir);
        var path = Path.Combine(_tempDir, "settings.json");
        File.WriteAllText(path, "{ not valid json !!!");

        var store = new JsonSettingsStore(path);
        var loaded = store.Load();

        Assert.Null(loaded.SelectedMonitorId);
        Assert.Equal(0, loaded.ManualOffset);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }
}
