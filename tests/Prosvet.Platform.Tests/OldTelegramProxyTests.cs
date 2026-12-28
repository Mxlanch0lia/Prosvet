using Prosvet.Core;
using Prosvet.Platform;

namespace Prosvet.Platform.Tests;

public sealed class OldTelegramProxyTests
{
    private const string Secret = "0123456789abcdef0123456789abcdef";

    private const string ValidConfig = $$"""{"port": 1443, "secret": "{{Secret}}"}""";

    [Fact]
    public void ReadConfig_ValidFile_LowercasesSecret()
    {
        using var temp = new TempFolder();
        var path = temp.Write("config.json",
            """{"port": 2443, "secret": "0123456789ABCDEF0123456789ABCDEF"}""");

        var config = OldTelegramProxyFinder.ReadConfig(path);

        Assert.NotNull(config);
        Assert.Equal(2443, config.Value.Port);
        Assert.Equal(Secret, config.Value.Secret);
    }

    [Fact]
    public void ReadConfig_MissingPort_UsesDefault()
    {
        using var temp = new TempFolder();
        var path = temp.Write("config.json", $$"""{"secret": "{{Secret}}"}""");

        var config = OldTelegramProxyFinder.ReadConfig(path);

        Assert.NotNull(config);
        Assert.Equal(1443, config.Value.Port);
        Assert.Equal(Secret, config.Value.Secret);
    }

    [Fact]
    public void ReadConfig_BrokenPort_UsesDefault()
    {
        using var temp = new TempFolder();
        var path = temp.Write("config.json", $$"""{"port": "2000", "secret": "{{Secret}}"}""");

        var config = OldTelegramProxyFinder.ReadConfig(path);

        Assert.NotNull(config);
        Assert.Equal(1443, config.Value.Port);
    }

    [Fact]
    public void ReadConfig_MissingFile_ReturnsNull()
    {
        using var temp = new TempFolder();
        Assert.Null(OldTelegramProxyFinder.ReadConfig(Path.Combine(temp.Root, "missing.json")));
    }

    [Fact]
    public void ReadConfig_TooLarge_ReturnsNull()
    {
        using var temp = new TempFolder();
        var json = new string(' ', 1024 * 1024) + ValidConfig;
        var path = temp.Write("config.json", json);
        Assert.Null(OldTelegramProxyFinder.ReadConfig(path));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("""{"port": 1443, "secret": "0123456789abcdef0123456789abcde"}""")]
    [InlineData("""{"port": 1443, "secret": "0123456789abcdef0123456789abcdeg"}""")]
    [InlineData("""{"port": 1443, "secret": 123}""")]
    [InlineData("""{"port": 1023, "secret": "0123456789abcdef0123456789abcdef"}""")]
    [InlineData("""{"port": 65536, "secret": "0123456789abcdef0123456789abcdef"}""")]
    public void ReadConfig_InvalidContent_ReturnsNull(string json)
    {
        using var temp = new TempFolder();
        var path = temp.Write("config.json", json);
        Assert.Null(OldTelegramProxyFinder.ReadConfig(path));
    }

    [Fact]
    public void Find_LeftoverConfigWithoutRunningProgramOrAutostart_ReturnsNull()
    {
        using var fixture = new Fixture();
        fixture.WriteStandardConfig(ValidConfig);

        Assert.Null(fixture.Finder.Find());
    }

    [Fact]
    public void Find_AutostartOnly_ReturnsConfig()
    {
        using var fixture = new Fixture();
        fixture.WriteStandardConfig(ValidConfig);
        fixture.Startup.IsEnabled = true;

        var found = fixture.Finder.Find();

        Assert.NotNull(found);
        Assert.Equal(1443, found.Port);
        Assert.Equal(Secret, found.Secret);
        Assert.True(found.StartsWithWindows);
    }

    [Fact]
    public void Find_RunningProcess_ReturnsConfigWithoutAutostart()
    {
        using var fixture = new Fixture();
        fixture.WriteStandardConfig(ValidConfig);
        fixture.Processes.Processes.Add(new TgWsProxyProcess(100, "tgwsproxy", null));

        var found = fixture.Finder.Find();

        Assert.NotNull(found);
        Assert.Equal(1443, found.Port);
        Assert.Equal(Secret, found.Secret);
        Assert.False(found.StartsWithWindows);
    }

    [Fact]
    public void Find_RunningProcess_PrefersPortableConfig()
    {
        using var fixture = new Fixture();
        fixture.WriteStandardConfig(ValidConfig);
        var exe = fixture.Exe("portable");
        fixture.WritePortableConfig(exe,
            """{"port": 2443, "secret": "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"}""");
        fixture.Processes.Processes.Add(new TgWsProxyProcess(100, "TgWsProxy", exe));

        var found = fixture.Finder.Find();

        Assert.NotNull(found);
        Assert.Equal(2443, found.Port);
        Assert.Equal("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", found.Secret);
    }

    [Fact]
    public void Find_ExecutablePathUnavailable_FallsBackToStandardConfig()
    {
        using var fixture = new Fixture();
        fixture.WriteStandardConfig(ValidConfig);
        fixture.Processes.Processes.Add(new TgWsProxyProcess(100, "TgWsProxy", null));

        var found = fixture.Finder.Find();

        Assert.NotNull(found);
        Assert.Equal(1443, found.Port);
    }

    [Fact]
    public void Find_InvalidConfig_ReturnsNullEvenWhenRunning()
    {
        using var fixture = new Fixture();
        fixture.WriteStandardConfig("""{"port": 1443, "secret": "bad"}""");
        fixture.Processes.Processes.Add(new TgWsProxyProcess(100, "TgWsProxy", null));

        Assert.Null(fixture.Finder.Find());
    }

    [Fact]
    public void Find_IgnoresOwnProcess()
    {
        using var fixture = new Fixture();
        fixture.WriteStandardConfig(ValidConfig);
        fixture.Processes.Processes.Add(
            new TgWsProxyProcess(fixture.Processes.CurrentProcessId, "TgWsProxy", null));

        Assert.Null(fixture.Finder.Find());
    }

    [Fact]
    public async Task RemoveAsync_KillsAllTgWsProxyProcessesAndRemovesAutostart()
    {
        using var fixture = new Fixture();
        fixture.Startup.IsEnabled = true;
        fixture.Processes.Processes.AddRange(
        [
            new TgWsProxyProcess(10, "TgWsProxy", null),
            new TgWsProxyProcess(11, "TgWsProxy", null),
            new TgWsProxyProcess(fixture.Processes.CurrentProcessId, "TgWsProxy", null),
            new TgWsProxyProcess(12, "Notepad", null),
        ]);

        await fixture.Finder.RemoveAsync();

        Assert.Equal(new[] { 10, 11 }, fixture.Processes.Killed.Order().ToArray());
        Assert.Equal(1, fixture.Startup.DisableCalls);
        Assert.False(fixture.Startup.IsEnabled);
        Assert.Contains(fixture.Processes.Processes, p => p.Id == fixture.Processes.CurrentProcessId);
        Assert.Contains(fixture.Processes.Processes, p => p.Id == 12);
    }

    [Fact]
    public async Task RemoveAsync_NoProcesses_StillRemovesAutostart()
    {
        using var fixture = new Fixture();
        fixture.Startup.IsEnabled = true;

        await fixture.Finder.RemoveAsync();

        Assert.Equal(1, fixture.Startup.DisableCalls);
        Assert.False(fixture.Startup.IsEnabled);
    }

    [Fact]
    public async Task RemoveAsync_ProcessStillRunning_ThrowsCloseFailedMessage()
    {
        using var fixture = new Fixture();
        fixture.Processes.RemoveOnKill = false;
        fixture.Processes.Processes.Add(new TgWsProxyProcess(10, "TgWsProxy", null));

        var error = await Assert.ThrowsAsync<UserFacingException>(() => fixture.Finder.RemoveAsync());

        Assert.Equal(
            "Не удалось закрыть TgWsProxy. Закройте его через значок рядом с часами и попробуйте снова.",
            error.Message);
        Assert.Equal(0, fixture.Startup.DisableCalls);
    }

    [Fact]
    public async Task RemoveAsync_RegistryFailure_ThrowsUserFacingExceptionWithAdvice()
    {
        using var fixture = new Fixture();
        fixture.Startup.DisableError = new UnauthorizedAccessException("denied");

        var error = await Assert.ThrowsAsync<UserFacingException>(() => fixture.Finder.RemoveAsync());

        Assert.Contains("TgWsProxy", error.Message);
        Assert.Contains("настройках TgWsProxy", error.Message);
    }

    private sealed class FakeProcesses : ITgWsProxyProcesses
    {
        public int CurrentProcessId { get; set; } = 9000;
        public List<TgWsProxyProcess> Processes { get; } = [];
        public List<int> Killed { get; } = [];
        public bool RemoveOnKill { get; set; } = true;

        public IReadOnlyList<TgWsProxyProcess> Find() => Processes.ToList();

        public void Kill(int processId)
        {
            Killed.Add(processId);
            if (RemoveOnKill) Processes.RemoveAll(p => p.Id == processId);
        }
    }

    private sealed class FakeStartup : ITgWsProxyStartup
    {
        public bool IsEnabled { get; set; }
        public int DisableCalls { get; private set; }
        public Exception? DisableError { get; set; }

        public void Disable()
        {
            DisableCalls++;
            if (DisableError is not null) throw DisableError;
            IsEnabled = false;
        }
    }

    private sealed class Fixture : IDisposable
    {
        private readonly TempFolder _temp = new();
        public FakeProcesses Processes { get; } = new();
        public FakeStartup Startup { get; } = new();
        public OldTelegramProxyFinder Finder { get; }

        public Fixture()
        {
            var standardPath = Path.Combine(_temp.Root, "appdata", "TgWsProxy", "config.json");
            Finder = new OldTelegramProxyFinder(Processes, Startup, () => standardPath,
                TimeSpan.FromMilliseconds(50));
        }

        public void WriteStandardConfig(string json) =>
            _temp.Write(Path.Combine("appdata", "TgWsProxy", "config.json"), json);

        public string Exe(string relativeFolder) =>
            Path.Combine(_temp.Dir(relativeFolder), "TgWsProxy.exe");

        public void WritePortableConfig(string exePath, string json)
        {
            var folder = Path.GetDirectoryName(exePath)!;
            var relative = Path.Combine(Path.GetRelativePath(_temp.Root, folder), "TgWsProxy_data", "config.json");
            _temp.Write(relative, json);
        }

        public void Dispose() => _temp.Dispose();
    }
}
