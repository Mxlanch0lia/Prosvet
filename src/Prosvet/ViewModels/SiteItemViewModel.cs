using Prosvet.Core;
using Prosvet.Infrastructure;

namespace Prosvet.ViewModels;

public sealed class SiteItemViewModel(string name) : ObservableObject
{
    private SiteState _state = SiteState.Unknown;

    public string Name { get; } = name;

    public SiteState State
    {
        get => _state;
        set
        {
            if (!SetProperty(ref _state, value)) return;
            OnPropertyChanged(nameof(Word));
            OnPropertyChanged(nameof(Glyph));
        }
    }

    public string Word => State switch
    {
        SiteState.Checking => "проверяем",
        SiteState.Ok => "открывается",
        SiteState.Blocked => "не открывается",
        _ => "не проверено",
    };

    public string Glyph => State switch
    {
        SiteState.Checking => "\uE895",
        SiteState.Ok => "\uE73E",
        SiteState.Blocked => "\uE711",
        _ => "\uE738",
    };
}

public sealed class ConflictItemViewModel(Conflict conflict)
{
    public Conflict Conflict { get; } = conflict;
    public string Name => Conflict.Name;
    public string Description => Conflict.Description;
    public bool CanRemove => Conflict.CanRemove;
    public bool HasHint => !Conflict.CanRemove;
    public string Hint => "Отключите её вручную и попробуйте снова.";
}
