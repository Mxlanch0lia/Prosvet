using Prosvet.Core;

namespace Prosvet.Platform.Tests;

public sealed class OldSetupImporterTests
{
    private const string Secret = "0123456789abcdef0123456789abcdef";

    [Fact]
    public void Find_AfterDecline_ReturnsNull()
    {
        var f = new Fixture();
        f.ZapretFinder.Result = new OldZapret("general", GameMode.Off, null, [], false);

        Assert.NotNull(f.Importer.Find());
        f.Importer.Decline();

        Assert.True(f.Settings.Current.OldSetupAnswered);
        Assert.Null(f.Importer.Find());
    }

    [Fact]
    public void Find_BothFindersReturnNull_ReturnsNull()
    {
        var f = new Fixture();

        Assert.Null(f.Importer.Find());
        Assert.Equal(1, f.ZapretFinder.Calls);
        Assert.Equal(1, f.TelegramFinder.FindCalls);
    }

    [Fact]
    public void Find_TelegramPortUsed_IgnoresTelegram()
    {
        var f = new Fixture();
        f.Settings.Current = new AppSettings { TelegramPortUsed = true };
        f.TelegramFinder.Result = new OldTelegramProxy(2443, Secret, false);

        Assert.Null(f.Importer.Find());
        Assert.Equal(0, f.TelegramFinder.FindCalls);

        f.ZapretFinder.Result = new OldZapret("general", GameMode.Off, null, [], false);
        var found = f.Importer.Find();
        Assert.NotNull(found);
        Assert.NotNull(found.Zapret);
        Assert.Null(found.Telegram);
    }

    [Fact]
    public async Task Import_SavesSettingsBeforeRemovingOldPrograms()
    {
        var f = new Fixture();
        var setup = new OldSetup(
            new OldZapret("general", GameMode.On, "default", [], false),
            new OldTelegramProxy(2443, Secret, false));
        AppSettings? seenByConflictRemoval = null;
        AppSettings? seenByTelegramRemoval = null;
        f.Bypass.AfterRemoveStarts = () => seenByConflictRemoval = f.Settings.Current;
        f.TelegramFinder.OnRemove = () => seenByTelegramRemoval = f.Settings.Current;

        await f.Importer.ImportAsync(setup, startWithWindows: false);

        var atConflicts = Assert.IsType<AppSettings>(seenByConflictRemoval);
        Assert.Equal("general", atConflicts.Strategy);
        Assert.Equal(GameMode.On, atConflicts.Games);
        Assert.Equal(2443, atConflicts.TelegramPort);
        Assert.Equal(Secret, atConflicts.TelegramSecret);

        var atTelegram = Assert.IsType<AppSettings>(seenByTelegramRemoval);
        Assert.Equal("general", atTelegram.Strategy);
        Assert.Equal(2443, atTelegram.TelegramPort);
        Assert.Equal(Secret, atTelegram.TelegramSecret);
    }

    [Fact]
    public async Task Import_UnknownStrategy_LeavesStrategyNullAndBypassWasOff()
    {
        var f = new Fixture();
        var setup = new OldSetup(new OldZapret("old-winws1-bat", GameMode.On, null, [], true), null);

        await f.Importer.ImportAsync(setup, startWithWindows: false);

        Assert.Null(f.Settings.Current.Strategy);
        Assert.False(f.Settings.Current.BypassWasOn);
        Assert.Equal(GameMode.On, f.Settings.Current.Games);
    }

    [Fact]
    public async Task Import_DefaultYouTubeMode_StoredAsNull()
    {
        var f = new Fixture();
        var setup = new OldSetup(new OldZapret("general", GameMode.Off, "default", [], false), null);

        await f.Importer.ImportAsync(setup, startWithWindows: false);

        Assert.Null(f.Settings.Current.YouTubeMode);
    }

    [Fact]
    public async Task Import_SitesMergedWithoutDuplicates()
    {
        var f = new Fixture();
        f.Sites.Stored.AddRange(["example.com", "Test.ru"]);
        var setup = new OldSetup(
            new OldZapret("general", GameMode.Off, null, ["test.ru", "new.org"], false), null);

        await f.Importer.ImportAsync(setup, startWithWindows: false);

        var saved = Assert.IsType<List<string>>(f.Sites.Saved);
        Assert.Equal(new[] { "example.com", "Test.ru", "new.org" }, saved);
    }

    [Fact]
    public async Task Import_Telegram_TakesOverPortAndSecret()
    {
        var f = new Fixture();
        var setup = new OldSetup(null, new OldTelegramProxy(2443, Secret, true));

        await f.Importer.ImportAsync(setup, startWithWindows: false);

        var current = f.Settings.Current;
        Assert.Equal(2443, current.TelegramPort);
        Assert.Equal(Secret, current.TelegramSecret);
        Assert.True(current.TelegramPortUsed);
        Assert.True(current.TelegramWasOn);
        Assert.Equal(1, f.TelegramFinder.RemoveCalls);
    }

    [Fact]
    public async Task Import_WhenConflictRemovalThrows_AnsweredStaysFalse_AndSecondCallSucceeds()
    {
        var f = new Fixture();
        f.Bypass.Conflicts.Add(new Conflict("old", "description", true));
        f.Bypass.ThrowRemovalErrors = 1;
        var setup = new OldSetup(new OldZapret("general", GameMode.Off, null, [], false), null);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => f.Importer.ImportAsync(setup, startWithWindows: false));
        Assert.False(f.Settings.Current.OldSetupAnswered);
        Assert.Equal("general", f.Settings.Current.Strategy);
        Assert.Equal(1, f.Bypass.RemoveConflictsCalls);

        await f.Importer.ImportAsync(setup, startWithWindows: false);

        Assert.True(f.Settings.Current.OldSetupAnswered);
        Assert.Equal(2, f.Bypass.RemoveConflictsCalls);
    }

    [Fact]
    public async Task Import_AutostartOnlyWhenAsked()
    {
        var setup = new OldSetup(null, new OldTelegramProxy(2443, Secret, false));

        var notAsked = new Fixture();
        await notAsked.Importer.ImportAsync(setup, startWithWindows: false);
        Assert.Empty(notAsked.Autostart.SetCalls);

        var asked = new Fixture();
        await asked.Importer.ImportAsync(setup, startWithWindows: true);
        Assert.Equal(new[] { true }, asked.Autostart.SetCalls);
    }

    private sealed class Fixture
    {
        public List<string> Events { get; } = [];
        public FakeSettings Settings { get; } = new();
        public FakeBypass Bypass { get; }
        public FakeSites Sites { get; } = new();
        public FakeAutostart Autostart { get; }
        public FakeZapretFinder ZapretFinder { get; } = new();
        public FakeTelegramFinder TelegramFinder { get; }
        public OldSetupImporter Importer { get; }

        public Fixture()
        {
            Bypass = new FakeBypass(Events);
            Autostart = new FakeAutostart(Events);
            TelegramFinder = new FakeTelegramFinder(Events);
            Settings.OnUpdate = _ => Events.Add("settings");
            Importer = new OldSetupImporter(Settings, Bypass, Sites, Autostart, ZapretFinder, TelegramFinder);
        }
    }

    private sealed class FakeSettings : ISettingsStore
    {
        public AppSettings Current { get; set; } = new();
        public Action<AppSettings>? OnUpdate { get; set; }

        public void Update(Func<AppSettings, AppSettings> change)
        {
            Current = change(Current);
            OnUpdate?.Invoke(Current);
        }
    }

    private sealed class FakeBypass : IBypassService
    {
        private readonly List<string> _events;

        public FakeBypass(List<string> events) => _events = events;

        public List<Strategy> StrategyList { get; } = [new("general", "general.bat"), new("alt", "alt.bat")];
        public List<(string Id, string Title)> YouTubeModeList { get; } = [("default", "Стандартный"), ("alt", "ALT")];
        public IReadOnlyList<Strategy> Strategies => StrategyList;
        public IReadOnlyList<(string Id, string Title)> YouTubeModes => YouTubeModeList;
        public string DefaultYouTubeMode => "default";

        public List<Conflict> Conflicts { get; } = [];
        public int RemoveConflictsCalls { get; private set; }
        public int ThrowRemovalErrors { get; set; }
        public Action? AfterRemoveStarts { get; set; }

        public ServiceState State => ServiceState.Off;
        public string? Error => null;
        public event EventHandler? Changed { add { } remove { } }

        public Task StartAsync(CancellationToken ct = default) => Task.CompletedTask;
        public Task StopAsync() => Task.CompletedTask;
        public void Reload() { }
        public Task RestartIfOnAsync() => Task.CompletedTask;
        public IReadOnlyList<Conflict> FindConflicts() => Conflicts.ToList();

        public Task RemoveConflictsAsync(IEnumerable<Conflict> conflicts)
        {
            RemoveConflictsCalls++;
            _events.Add("remove-conflicts");
            AfterRemoveStarts?.Invoke();
            _ = conflicts.ToList();
            if (ThrowRemovalErrors > 0)
            {
                ThrowRemovalErrors--;
                throw new InvalidOperationException("remove failed");
            }
            return Task.CompletedTask;
        }
    }

    private sealed class FakeSites : IUserSites
    {
        public List<string> Stored { get; } = [];
        public List<string>? Saved { get; private set; }

        public IReadOnlyList<string> Load() => Stored.ToList();

        public void Save(IEnumerable<string> lines)
        {
            Saved = lines.ToList();
            Stored.Clear();
            Stored.AddRange(Saved);
        }
    }

    private sealed class FakeAutostart : IAutostart
    {
        private readonly List<string> _events;

        public FakeAutostart(List<string> events) => _events = events;

        public bool IsEnabled { get; private set; }
        public List<bool> SetCalls { get; } = [];

        public Task SetAsync(bool enabled)
        {
            SetCalls.Add(enabled);
            _events.Add("autostart");
            IsEnabled = enabled;
            return Task.CompletedTask;
        }

        public Task RefreshAsync() => Task.CompletedTask;
    }

    private sealed class FakeZapretFinder : IOldZapretFinder
    {
        public OldZapret? Result { get; set; }
        public int Calls { get; private set; }

        public OldZapret? Find()
        {
            Calls++;
            return Result;
        }
    }

    private sealed class FakeTelegramFinder : IOldTelegramProxyFinder
    {
        private readonly List<string> _events;

        public FakeTelegramFinder(List<string> events) => _events = events;

        public OldTelegramProxy? Result { get; set; }
        public int FindCalls { get; private set; }
        public int RemoveCalls { get; private set; }
        public Action? OnRemove { get; set; }

        public OldTelegramProxy? Find()
        {
            FindCalls++;
            return Result;
        }

        public Task RemoveAsync()
        {
            RemoveCalls++;
            _events.Add("remove-telegram");
            OnRemove?.Invoke();
            return Task.CompletedTask;
        }
    }
}
