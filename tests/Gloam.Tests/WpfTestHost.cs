using System.Runtime.ExceptionServices;
using System.Threading;
using System.Windows.Threading;

namespace Gloam.Tests;

/// <summary>Shared STA and dispatcher harness for WPF structure/layout regression tests.</summary>
internal static class WpfTestHost
{
    // One STA thread for every WPF test, kept alive for the whole run. The first test to need
    // the App creates it on this thread, and its theme resources (brushes that cannot be frozen)
    // belong to it; a test on a thread of its own would then fail with "cannot access Freezable
    // across threads" as soon as an element picked up an implicit style, depending on test order.
    private static readonly Lazy<Dispatcher> Host = new(StartDispatcher);

    internal static void Run(Action body)
    {
        ExceptionDispatchInfo? failure = null;
        Host.Value.Invoke(() =>
        {
            try { body(); }
            catch (Exception ex) { failure = ExceptionDispatchInfo.Capture(ex); }
        });
        failure?.Throw();
    }

    internal static void Pump(TimeSpan duration)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = duration,
        };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            frame.Continue = false;
        };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    private static Dispatcher StartDispatcher()
    {
        Dispatcher? dispatcher = null;
        using var ready = new ManualResetEventSlim();
        var thread = new Thread(() =>
        {
            dispatcher = Dispatcher.CurrentDispatcher;
            ready.Set();
            Dispatcher.Run();
        })
        {
            IsBackground = true,
            Name = "WPF tests",
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        ready.Wait();
        return dispatcher!;
    }
}
