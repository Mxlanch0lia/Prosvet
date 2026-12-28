using Prosvet.Infrastructure;

namespace Prosvet.ViewModels;

public abstract class PageViewModel : ObservableObject, IDisposable
{
    public virtual void Dispose()
    {
    }
}
