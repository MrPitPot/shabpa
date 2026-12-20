using System.IO;
using System.Threading.Channels;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;

namespace Shabpa.Core;

// Closed vocabulary only. Never log the control, title, page, exception or user input.
// Neither the UI nor the stall detector performs file I/O or waits for the other.
internal static partial class TrayTrace
{
    private sealed record Step(Guid Id, string Name);
    private static volatile Step? _last;
    private static readonly Channel<string> Lines = Channel.CreateBounded<string>(
        new BoundedChannelOptions(256) { SingleReader = true, FullMode = BoundedChannelFullMode.DropOldest });
    private static Task? _writer;
    private static EventHandler? _frame;
    private static bool _hidden;
    private static bool _hasTrayCycle;
    private static volatile int _restore;
    private static volatile int _rendered;

    internal static void Attach(Window window, string folder)
    {
        _writer = Task.Run(async () =>
        {
            var path = Path.Combine(folder, "tray-trace.log");
            await foreach (var line in Lines.Reader.ReadAllAsync())
                try
                {
                    Directory.CreateDirectory(folder);
                    if (File.Exists(path) && new FileInfo(path).Length >= 2 * 1024 * 1024)
                        File.Move(path, path + ".1", true);
                    File.AppendAllText(path, line + Environment.NewLine);
                }
                catch { /* diagnostic loss must never block restore */ }
        });
        StartDiagnostics(window);
        window.IsVisibleChanged += (_, _) => Mark(window.IsVisible ? "visible" : "hidden");
        window.StateChanged += (_, _) => Mark("state-" + window.WindowState);
        window.Activated += (_, _) => Mark("activated");
        window.Deactivated += (_, _) => Mark("deactivated");
        window.IsKeyboardFocusWithinChanged += (_, _) => Mark(window.IsKeyboardFocusWithin ? "focus-in" : "focus-out");
        window.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((_, _) =>
        {
            Mark("button-click");
        }), true);
    }

    private static void Write(Guid id, string name) =>
        Lines.Writer.TryWrite($"{DateTime.UtcNow:O} {id:N} {name}");

    private static void Mark(string name)
    {
        if (_last is not { } last) return;
        _last = new(last.Id, name);
        Write(last.Id, name);
    }

    internal static volatile string NetworkStage = "outside";
    internal static void Stall(long ms)
    {
        if (_last is { } last) Write(last.Id, $"dispatcher-stall ms={ms} last={last.Name} net-ui={NetworkStage}");
    }

    private static void Detach()
    {
        if (_frame is not null) CompositionTarget.Rendering -= _frame;
        _frame = null;
        _restore++;
    }

    internal static void Hiding()
    {
        if (_writer == null) return;
        Detach();
        _hasTrayCycle = true;
        _hidden = true;
        _last = new(Guid.NewGuid(), "hide-request");
        Mark("hide-request");
    }

    internal static void Icon(bool probe = false)
    {
        if (_writer == null) return;
        _hasTrayCycle = true;
        if (!_hidden) _last = new(Guid.NewGuid(), "icon");
        _hidden = true;
        Mark(probe ? "icon-callback-test" : "icon-click");
    }

    internal static void Begin(Window window)
    {
        if (!_hidden) return;
        _hidden = false;
        Detach();
        var generation = _restore;
        Mark("restore-start-" + window.WindowState);
        _frame = (_, _) =>
        {
            if (!window.IsVisible || window.WindowState == WindowState.Minimized) return;
            _rendered = generation;
            Mark("first-render");
            CompositionTarget.Rendering -= _frame;
            _frame = null;
        };
        CompositionTarget.Rendering += _frame;
        var id = _last!.Id;
        _ = Task.Delay(3000).ContinueWith(_ =>
        {
            if (_restore == generation && _rendered != generation && _last is { } stage && stage.Id == id)
                Write(id, "render-overdue last=" + stage.Name);
        }, TaskScheduler.Default);
        window.Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (_restore != generation) return;
            Mark("input-queue-ack");
            // Refresh the actual root after WPF has processed show/activation, without changing GPU mode.
            if (window.Content is UIElement root) root.InvalidateVisual();
        });
    }

    internal static void End(Window window)
    {
        if (!_hasTrayCycle || _last is null) return;
        window.InvalidateVisual();
        Mark($"restore-end-{window.WindowState}-active-{window.IsActive}-focus-{window.IsKeyboardFocusWithin}");
    }

    internal static void Stop()
    {
        if (_writer == null) return;
        Detach();
        StopDiagnostics();
        Lines.Writer.TryComplete();
        _writer?.Wait(200);
    }
}
