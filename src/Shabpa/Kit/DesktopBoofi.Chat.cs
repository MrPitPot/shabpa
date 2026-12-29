using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Shabpa.Core;
namespace Shabpa.Kit;

internal sealed partial class DesktopBoofi
{
    private Window? _chat;
    private AssistantPanel? _chatPanel;
    private bool CanChat => BoofiInteraction.CanChat(IsVisible, _closed, _paused, _anger.Sulking(DateTime.Now));

    // The owl is intentionally non-activating. Its chat is a separate, ordinary focusable window,
    // not an owned child of the passive HWND. Open after the owl's mouse capture has been released.
    internal void OpenChat()
    {
        if (!CanChat) return;
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(ShowChat));
    }

    private void ShowChat()
    {
        if (!CanChat) return;
        if (_chat is { } existing)
        {
            existing.Activate();
            _chatPanel?.FocusInput();
            return;
        }
        Hush();
        StopMotion();
        _owl.SetMood(BidarMood.Happy);
        _owl.Talk(2);
        var panel = new AssistantPanel(showSend: true);
        _chatPanel = panel;
        var title = new TextBlock { Text = L.T("چی کار کنم؟", "What should I do?"), FontSize = 17, FontWeight = FontWeights.Bold,
            VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        title.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        var close = new Button { Style = (Style)Application.Current.Resources["Btn"], Content = "×", Width = 32, Height = 32,
            Padding = new Thickness(0), Margin = new Thickness(8, 0, 0, 0), ToolTip = L.T("بستن (Esc)", "Close (Esc)"), FontSize = 18 };
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 8), LastChildFill = true };
        DockPanel.SetDock(close, Dock.Right);
        header.Children.Add(close);
        header.Children.Add(title);
        var status = new TextBlock { Text = AngerMeter.PlayLine(L.En, _rng), FontSize = 13, TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 8) };
        status.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        var content = new StackPanel();
        content.Children.Add(header);
        content.Children.Add(status);
        content.Children.Add(panel);
        // Same opaque backing + themed glass card as the in-app speech bubble. Independent of wallpaper/theme.
        var plate = new Border { CornerRadius = new CornerRadius(20), Margin = new Thickness(1) };
        plate.SetResourceReference(Border.BackgroundProperty, "Bg");
        var bubble = new GlassCard { CornerRadius = new CornerRadius(20), Padding = new Thickness(18, 14, 18, 16), Child = content };
        bubble.SetResourceReference(Control.BackgroundProperty, "FlyoutFill");
        var root = new Grid();
        root.Children.Add(plate);
        root.Children.Add(bubble);
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = root };
        var scale = Math.Max(0.5, _monitor.Scale);
        var win = new Window
        {
            Title = L.T("گفت‌وگو با بوفی", "Chat with Boofi"), ShowInTaskbar = false, ShowActivated = true, Focusable = true,
            Topmost = true, AllowsTransparency = true, WindowStyle = WindowStyle.None, Background = Brushes.Transparent,
            ResizeMode = ResizeMode.NoResize, Width = Math.Min(400, Math.Max(200, Work.W / scale - 12)),
            MaxHeight = Math.Max(160, Work.H / scale - 20), SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.Manual, FlowDirection = Ui.Flow, Content = scroll,
            FontFamily = (FontFamily)Application.Current.Resources["Ui"], UseLayoutRounding = true,
        };
        TextOptions.SetTextFormattingMode(win, TextFormattingMode.Ideal);
        _chat = win;
        Action<BidarMood> mood = m => { if (CanChat && _chat == win) _owl.SetMood(m); };
        Action spoke = () => { if (CanChat && _chat == win) _owl.Talk(); };
        Action active = () => { if (CanChat && _chat == win) _owl.Touch(); };
        panel.Mood += mood;
        panel.Spoke += spoke;
        panel.Activity += active;
        win.Closed += (_, _) =>
        {
            panel.Mood -= mood;
            panel.Spoke -= spoke;
            panel.Activity -= active;
            panel.Reset();
            if (_chat == win) { _chat = null; _chatPanel = null; }
            _next = Environment.TickCount64 + 26000;
            if (!_closed && !_paused && IsVisible && !_framesActive) Stand();
        };
        close.Click += (_, _) => win.Close();
        win.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; win.Close(); } };
        void FocusReady()
        {
            if (_chat == win && win.IsVisible && win.IsActive && CanChat && !panel.IsKeyboardFocusWithin)
                panel.FocusInput();
        }
        win.Activated += (_, _) => win.Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(FocusReady));
        win.Loaded += (_, _) =>
        {
            win.UpdateLayout();
            PlaceChat(win);
            win.Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(FocusReady));
        };
        win.SizeChanged += (_, _) => { if (win.IsVisible) PlaceChat(win); };
        win.Show();
        win.Activate();
        win.Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(FocusReady));
    }

    private void PlaceChat(Window win)
    {
        var handle = new WindowInteropHelper(win).Handle;
        if (handle == IntPtr.Zero || !OverlayWin.Rect(handle, out var r)) return;
        var above = _pos.Y - r.H - 10;
        var y = above >= Work.Y ? above : _pos.Y + H + 10;
        var p = DeskSpace.Fit(new Pt(_pos.X + (W - r.W) / 2.0, y), Work, r.W, r.H);
        OverlayWin.MoveTo(handle, (int)p.X, (int)p.Y);
    }
}
