using Prosvet.Core;

namespace Prosvet.Platform.Tests;

public sealed class SettingsStoreTests
{
    [Fact]
    public void Update_PersistsValuesAndReloadsThem()
    {
        using var temp = new TempFolder();
        var file = Path.Combine(temp.Root, "settings.json");
        var store = new SettingsStore(file);
        Assert.Equal(1443, store.Current.TelegramPort);
        Assert.Null(store.Current.TelegramSecret);
        Assert.True(store.Current.RestoreOnStart);

        const string secret = "0123456789abcdef0123456789abcdef";
        store.Update(s => s with
        {
            TelegramPort = 1555,
            TelegramSecret = secret,
            TelegramWasOn = true,
            Games = GameMode.On,
        });

        Assert.Equal(1555, store.Current.TelegramPort);
        Assert.True(store.Current.TelegramWasOn);
        Assert.True(File.Exists(file));
        Assert.False(File.Exists(file + ".tmp"));
        Assert.Contains("\"On\"", File.ReadAllText(file));

        var reloaded = new SettingsStore(file);
        Assert.Equal(1555, reloaded.Current.TelegramPort);
        Assert.Equal(secret, reloaded.Current.TelegramSecret);
        Assert.Equal(GameMode.On, reloaded.Current.Games);
        Assert.True(reloaded.Current.TelegramWasOn);
    }

    [Fact]
    public void CorruptFile_FallsBackToDefaultsAndRecoversOnUpdate()
    {
        using var temp = new TempFolder();
        var file = temp.Write("settings.json", "{ not valid json");
        var store = new SettingsStore(file);

        Assert.Equal(1443, store.Current.TelegramPort);
        Assert.False(store.Current.TelegramWasOn);

        store.Update(s => s with { TelegramPort = 1777 });
        var reloaded = new SettingsStore(file);
        Assert.Equal(1777, reloaded.Current.TelegramPort);
    }
}
