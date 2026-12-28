using System.Windows;
using System.Windows.Threading;

namespace Prosvet.Infrastructure;

public interface IUiDispatcher
{
    void Post(Action action);
}

public sealed class WpfUiDispatcher : IUiDispatcher
{
    public void Post(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            action();
            return;
        }
        if (dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished) return;
        try
        {
            dispatcher.BeginInvoke(action, DispatcherPriority.Normal);
        }
        catch (Exception ex) when (ex is InvalidOperationException or TaskCanceledException)
        {
            AppLog.Error("Dispatcher.Post", ex);
        }
    }
}
