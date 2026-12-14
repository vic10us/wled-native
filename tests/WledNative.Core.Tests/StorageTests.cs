using WledNative.Core.Storage;

namespace WledNative.Core.Tests;

public class StorageTests
{
    [Fact]
    public void Settings_RoundTrip()
    {
        var dir = Path.Combine(Path.GetTempPath(), "wledstore-" + Guid.NewGuid().ToString("N"));
        var store = new AppSettingsStore(dir);
        store.Save(new AppSettings { Theme = "Dark", Devices = [new SavedDevice { Host = "10.0.0.2", Mac = "aa" }] });
        var loaded = new AppSettingsStore(dir).Load();
        Assert.Equal("Dark", loaded.Theme);
        Assert.Equal("10.0.0.2", Assert.Single(loaded.Devices).Host);
        Directory.Delete(dir, true);
    }
}
