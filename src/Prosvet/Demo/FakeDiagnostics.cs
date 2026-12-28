using Prosvet.Core;

namespace Prosvet.Demo;

public sealed class FakeDiagnostics : IDiagnostics
{
    private sealed class Entry
    {
        public required string Title { get; init; }
        public Severity Severity { get; set; }
        public required string Message { get; set; }
        public string? FixTitle { get; set; }
        public Action? Fix { get; set; }
    }

    private readonly Entry[] _entries =
    [
        new()
        {
            Title = "Права администратора",
            Severity = Severity.Ok,
            Message = "Программа запущена с нужными правами.",
        },
        new()
        {
            Title = "Файлы обхода",
            Severity = Severity.Ok,
            Message = "Файлы на месте и готовы к работе.",
        },
        new()
        {
            Title = "Другая программа обхода",
            Severity = Severity.Warning,
            Message = "Найдена похожая программа. Она может мешать обходу.",
            FixTitle = "Отключить",
            Fix = () => { },
        },
        new()
        {
            Title = "Служба Windows",
            Severity = Severity.Problem,
            Message = "Служба остановлена. Обход может не работать.",
            FixTitle = "Запустить",
            Fix = () => { },
        },
    ];

    public FakeDiagnostics()
    {
        _entries[2].Fix = () =>
        {
            _entries[2].Severity = Severity.Ok;
            _entries[2].Message = "Другая программа отключена. Обходу ничего не мешает.";
            _entries[2].FixTitle = null;
        };
        _entries[3].Fix = () =>
        {
            _entries[3].Severity = Severity.Ok;
            _entries[3].Message = "Служба запущена.";
            _entries[3].FixTitle = null;
        };
    }

    public async Task<IReadOnlyList<DiagnosticItem>> RunAsync(CancellationToken ct)
    {
        await Task.Delay(250, ct).ConfigureAwait(false);
        var items = new List<DiagnosticItem>();
        foreach (var entry in _entries)
        {
            var fix = entry.Fix;
            items.Add(new DiagnosticItem(
                entry.Title,
                entry.Severity,
                entry.Message,
                entry.FixTitle,
                fix is null
                    ? null
                    : async () =>
                    {
                        await Task.Delay(250).ConfigureAwait(false);
                        fix();
                    }));
        }
        return items;
    }
}
