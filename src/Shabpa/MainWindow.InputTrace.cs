using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Shabpa.Core;

namespace Shabpa;

internal static class InputLayer
{
    internal static void Show(UIElement layer)
    {
        layer.IsHitTestVisible = true;
        layer.Visibility = Visibility.Visible;
    }

    internal static bool BeginClose(UIElement layer)
    {
        if (layer.Visibility != Visibility.Visible || layer.ReadLocalValue(UIElement.IsHitTestVisibleProperty) is false) return false;
        layer.IsHitTestVisible = false;
        return true;
    }
}

public partial class MainWindow
{
    private bool _traceInputs;
    private int _inputId;
    private Action? _clearInputFrame;

    private void TraceShortcut()
    {
        if (!_traceInputs) return;
        _inputId++;
        TraceInput("shortcut");
    }

    internal void EnableInputTrace()
    {
        if (_traceInputs) return;
        _traceInputs = true;
        AddHandler(Mouse.PreviewMouseDownEvent, new MouseButtonEventHandler((_, e) =>
        {
            if (e.ChangedButton != MouseButton.Left) return;
            _inputId++;
            TraceInput("down");
        }), true);
        AddHandler(Mouse.PreviewMouseUpEvent, new MouseButtonEventHandler((_, e) =>
        {
            if (e.ChangedButton == MouseButton.Left) TraceInput("up");
        }), true);
        AddHandler(Keyboard.PreviewKeyDownEvent, new KeyEventHandler((_, e) =>
        {
            if (e.IsRepeat || Keyboard.FocusedElement is not ButtonBase ||
                e.Key is not (Key.Enter or Key.Space)) return;
            _inputId++;
            TraceInput("activation");
        }), true);
        AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((_, e) =>
            TraceInput(e.Source is RadioButton ? "radio-click" : "button-click")), true);
        StateChanged += (_, _) => TraceInput("window-" + WindowState, true);
        IsVisibleChanged += (_, _) => { if (!IsVisible) _clearInputFrame?.Invoke(); };
        Closed += (_, _) => _clearInputFrame?.Invoke();
        TraceInput("enabled");
    }

    // Local routed events only. A composition callback is not evidence of on-screen presentation.
    private void TraceInput(string phase, bool state = false)
    {
        if (!_traceInputs) return;
        var id = _inputId;
        var start = Environment.TickCount64;
        void Note(string stage) => TrayTrace.Signal($"input={id} {phase} {stage} ms={Environment.TickCount64-start}");
        var hit = Mouse.DirectlyOver as DependencyObject;
        while (hit is Visual && hit is not ButtonBase) hit = VisualTreeHelper.GetParent(hit);
        var target = hit is RadioButton ? "radio" : hit is ButtonBase ? "button" : "other";
        Note($"target={target} enabled={IsEnabled} active={IsActive} focus={IsKeyboardFocusWithin} captured={Mouse.Captured != null} hit={IsHitTestVisible} toast={Toast.IsMouseOver} assistant={BidarLayer.IsMouseOver} software={Motion.SoftwareRendering}");
        if (phase is "up" or "activation" or "button-click" or "radio-click" || state)
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => Note("ack")));
        if (!state) return;
        _clearInputFrame?.Invoke();
        if (!IsVisible || WindowState == WindowState.Minimized) return;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        void Clear()
        {
            timer.Stop();
            CompositionTarget.Rendering -= Render;
            _clearInputFrame = null;
        }
        void Render(object? sender, EventArgs e)
        {
            Clear();
            Note($"composition matched={ReferenceEquals(Host.Content,_current)} visible={Host.IsVisible} opaque={PageStack.Opacity > .5}");
        }
        _clearInputFrame = Clear;
        timer.Tick += (_, _) => { Clear(); Note("composition-timeout"); };
        CompositionTarget.Rendering += Render;
        timer.Start();
    }
}
