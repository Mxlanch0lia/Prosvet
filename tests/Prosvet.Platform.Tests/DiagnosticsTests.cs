using Prosvet.Core;
using Prosvet.Platform;

namespace Prosvet.Platform.Tests;

public sealed class DiagnosticsTests
{
    [Fact]
    public async Task RunAsync_OrdersProblemsWarningsOk_AndReportsMissingBypassFiles()
    {
        using var temp = new TempFolder();
        var paths = new AppPaths(Path.Combine(temp.Root, "data"));
        var diagnostics = new Diagnostics(paths,
            () => [new Conflict("GoodbyeDPI", "Другая программа обхода мешает работе.", true)]);

        var items = await diagnostics.RunAsync(CancellationToken.None);

        Assert.NotEmpty(items);
        Assert.Equal(Severity.Problem, items[0].Severity);
        for (var i = 1; i < items.Count; i++)
            Assert.True((int)items[i - 1].Severity >= (int)items[i].Severity);
        Assert.All(items, item => Assert.False(string.IsNullOrWhiteSpace(item.Message)));
        Assert.All(items, item => Assert.False(string.IsNullOrWhiteSpace(item.Title)));
        Assert.Contains(items, item => item.Title == "Файлы обхода" && item.Severity == Severity.Problem);
        Assert.Contains(items, item => item.Title == "GoodbyeDPI" && item.Severity == Severity.Problem);
    }

    [Fact]
    public async Task RunAsync_ConflictsFailureBecomesWarning()
    {
        using var temp = new TempFolder();
        var paths = new AppPaths(Path.Combine(temp.Root, "data"));
        var diagnostics = new Diagnostics(paths, () => throw new InvalidOperationException("boom"));

        var items = await diagnostics.RunAsync(CancellationToken.None);

        var item = Assert.Single(items, i => i.Title == "Другие программы обхода");
        Assert.Equal(Severity.Warning, item.Severity);
        Assert.Contains("Не удалось проверить", item.Message);
    }

    [Fact]
    public async Task RunAsync_RespectsCancellation()
    {
        using var temp = new TempFolder();
        var paths = new AppPaths(Path.Combine(temp.Root, "data"));
        var diagnostics = new Diagnostics(paths, () => []);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => diagnostics.RunAsync(cts.Token));
    }
}
