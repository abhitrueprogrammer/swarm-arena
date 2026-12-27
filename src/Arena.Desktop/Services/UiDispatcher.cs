using System.Windows;

namespace Arena.Desktop.Services;

internal static class UiDispatcher
{
    /// <summary>
    /// Marshals an action onto <see cref="Application.Current"/>'s dispatcher (or invokes directly when on UI thread / in unit tests).
    /// </summary>
    public static void Dispatch(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            action();
            return;
        }

        if (!dispatcher.HasShutdownStarted && !dispatcher.HasShutdownFinished)
        {
            dispatcher.BeginInvoke(action);
        }
    }
}
