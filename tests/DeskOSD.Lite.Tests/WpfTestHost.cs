using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using DeskOSD.Lite.App.Helpers;

namespace DeskOSD.Lite.Tests;

internal static class WpfTestHost
{
    private static readonly Lazy<Dispatcher> UiDispatcher = new(StartStaDispatcher, LazyThreadSafetyMode.ExecutionAndPublication);

    public static void Run(Action action)
    {
        Exception? captured = null;
        UiDispatcher.Value.Invoke(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                captured = ex;
            }
        });

        if (captured is not null)
        {
            throw captured;
        }
    }

    private static Dispatcher StartStaDispatcher()
    {
        var ready = new ManualResetEventSlim(false);
        Dispatcher? dispatcher = null;

        var thread = new Thread(() =>
        {
            var app = Application.Current ?? new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            if (!app.Resources.Contains("BoolToVisibility"))
            {
                app.Resources["BoolToVisibility"] = new BooleanToVisibilityConverter();
            }

            if (!app.Resources.Contains("InverseBoolToVisibility"))
            {
                app.Resources["InverseBoolToVisibility"] = new InverseBoolToVisibilityConverter();
            }

            dispatcher = Dispatcher.CurrentDispatcher;
            ready.Set();
            Dispatcher.Run();
        })
        {
            IsBackground = true,
            Name = "WpfTestHost-STA"
        };

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        ready.Wait();
        return dispatcher!;
    }
}
