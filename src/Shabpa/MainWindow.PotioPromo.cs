using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Shabpa.Core;
using Shabpa.Kit;
using Shabpa.Tour;

namespace Shabpa;

public partial class MainWindow
{
    private Grid? _potioOverlay;
    private IInputElement? _potioPreviousFocus;
    private bool _potioFrameEnabled;
    private bool _potioPending, _potioSuppressed, _potioDirect;
    private long? _lastDirectPotio;
    private long? _potioEligibleSince, _potioLastInput;
    private long _potioNextCheck;

    private void InitPotioPromo()
    {
        Hub.I.Second += CheckPotioPromo;
        AddHandler(Mouse.PreviewMouseDownEvent, new MouseButtonEventHandler((_, _) => MarkPotioInput()), true);
        AddHandler(Mouse.PreviewMouseWheelEvent, new MouseWheelEventHandler((_, _) => MarkPotioInput()), true);
        AddHandler(Keyboard.PreviewKeyDownEvent, new System.Windows.Input.KeyEventHandler((_, _) => MarkPotioInput()), true);
        Deactivated += (_, _) => ResetPotioVisibility();
        IsVisibleChanged += (_, _) => { if (!Shown) ResetPotioVisibility(); };
        StateChanged += (_, _) => { if (!Shown) ResetPotioVisibility(); };
        Closed += (_, _) => { Hub.I.Second -= CheckPotioPromo; ResetPotioVisibility(); };
    }

    private void MarkPotioInput()
    {
        if (IsActive && Shown && _potioOverlay is null) _potioLastInput = Environment.TickCount64;
    }

    private bool PotioInputReady(long tick)
    {
        var focused = Keyboard.FocusedElement;
        var editingOrDragging = focused is TextBoxBase or PasswordBox or ComboBox ||
            Mouse.Captured is not null || Mouse.LeftButton == MouseButtonState.Pressed ||
            Mouse.RightButton == MouseButtonState.Pressed;
        return PotioPromo.ReadyAfterInput(tick, _potioLastInput, editingOrDragging);
    }

    private void ResetPotioVisibility()
    {
        _potioEligibleSince = null;
        _potioLastInput = null;
        ClosePotioPromo();
    }

    private bool PotioEligible(bool direct = false)
    {
        try
        {
            var hub = Hub.I;
            var hwnd = new WindowInteropHelper(this).Handle;
            return PotioPromo.Eligible(
                normalProfile: !hub.Demo && !hub.Store.ReadOnly && ((!hub.DryRun && !PrivateQa.Enabled) || (direct && PrivateQa.Enabled)),
                foreground: hwnd != IntPtr.Zero && hwnd == Native.GetForegroundWindow(),
                activeMain: IsLoaded && Shown && IsActive && IsEnabled && (_potioOverlay is not null || Frame.IsEnabled),
                onboardingComplete: (direct || _tourChecked && TourState.IsFinal(hub.Settings.TourStatus)) && _tour is null && _offer is null,
                dialogFree: _birthday is null && _halloween is null && (direct || !_popupOpen) && _reveal is null &&
                    (direct || Toast.Visibility != Visibility.Visible && UpdateOffer.Visibility != Visibility.Visible) &&
                    Application.Current is { } app && !app.Windows.OfType<Window>().Any(w => !ReferenceEquals(w, this) && w.IsVisible && w.Owner == this),
                gameFree: !hub.Snapshot.GameRunning && hub.Snapshot.GameIdentity is null && !hub.Snapshot.GameAwaitingExit && !hub.GameModeActive,
                shutdownFree: !hub.IsShuttingDown && !Dispatcher.HasShutdownStarted && !Dispatcher.HasShutdownFinished &&
                    !hub.CountdownActive && !hub.SleepActive && !hub.MacroBusy);
        }
        catch { return false; } // app startup/shutdown or unavailable UI must suppress the promotion
    }

    private async void CheckPotioPromo()
    {
        if (_potioOverlay is not null && _potioDirect)
        {
            if (!PotioEligible(direct: true)) ResetPotioVisibility();
            return;
        }
        if (_potioSuppressed && _potioOverlay is null) return;
        if (!PotioEligible()) { ResetPotioVisibility(); return; }
        if (_potioOverlay is not null || _potioSuppressed || _potioPending) return;
        var tick = Environment.TickCount64;
        _potioEligibleSince ??= tick;
        if (tick < _potioNextCheck || tick - _potioEligibleSince < PotioPromo.ForegroundDelay.TotalMilliseconds || !PotioInputReady(tick)) return;
        _potioPending = true;
        _potioNextCheck = tick + (long)TimeSpan.FromMinutes(30).TotalMilliseconds;
        string? token = null;
        bool displayed = false;
        var folder = Hub.I.Store.Folder;
        try
        {
            token = await Task.Run(() => PotioPromo.TryBeginAutomatic(folder, DateTimeOffset.UtcNow));
            if (token is null) return;
            if (PotioEligible() && _potioEligibleSince is { } since &&
                Environment.TickCount64 - since >= PotioPromo.ForegroundDelay.TotalMilliseconds && PotioInputReady(Environment.TickCount64))
                displayed = ShowPotioPromo();
            if (!await Task.Run(() => PotioPromo.TryFinishAutomatic(folder, token, DateTimeOffset.UtcNow, displayed)))
                _potioSuppressed = true; // durable pending token avoids immediate repeats after a failed commit
            token = null;
        }
        catch
        {
            if (token is { } pending && !displayed)
                _ = Task.Run(() => PotioPromo.TryFinishAutomatic(folder, pending, DateTimeOffset.UtcNow, false));
            _potioSuppressed = true;
        }
        finally { _potioPending = false; }
    }

    internal void RequestPotioFromChat()
    {
        // This is a deliberate local chat request, not a scheduled impression or opt-out reset.
        if (_potioOverlay is not null) return;
        var now = Environment.TickCount64;
        if (_lastDirectPotio is { } last && now - last < 3000) return;
        var hub = Hub.I;
        if (hub.IsShuttingDown || hub.CountdownActive || hub.SleepActive || hub.MacroBusy ||
            hub.Snapshot.GameRunning || hub.Snapshot.GameIdentity is not null || hub.GameModeActive || hub.Snapshot.GameAwaitingExit) return;
        _lastDirectPotio = now;
        if ((!Shown || !IsActive) && Application.Current is App app) app.ShowWindow();
        Dispatcher.BeginInvoke(() =>
        {
            try { if (_potioOverlay is null && PotioEligible(direct: true)) ShowPotioPromo(direct: true); }
            catch { ClosePotioPromo(); }
        },
            System.Windows.Threading.DispatcherPriority.ContextIdle);
    }

    private static bool OpenPotioLink()
    {
        // An explicit CTA behaves normally in production; QA never launches external destinations.
        return !PrivateQa.Enabled && PotioPromo.TryOpen(url => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }));
    }

    private static TextBlock PromoText(string fa, string en, double size, string colour, FontWeight weight)
    {
        var text = new TextBlock { Text = L.T(fa, en), FontSize = size, FontWeight = weight, TextWrapping = TextWrapping.Wrap };
        text.SetResourceReference(TextBlock.ForegroundProperty, colour);
        return text;
    }

    private bool ShowPotioPromo(bool direct = false)
    {
        if (_potioOverlay is not null || !PotioEligible(direct)) return false;
        var host = new Grid { Background = new SolidColorBrush(Color.FromArgb(178, 0, 0, 0)), Focusable = false };
        Panel.SetZIndex(host, 950);
        var card = new GlassCard { CornerRadius = new CornerRadius(22), Padding = new Thickness(26, 20, 26, 20),
            MaxWidth = 640, Margin = new Thickness(26), HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center, FlowDirection = Ui.Flow, Focusable = false };
        card.SetResourceReference(Border.BackgroundProperty, "Panel");
        KeyboardNavigation.SetTabNavigation(card, KeyboardNavigationMode.Cycle);
        KeyboardNavigation.SetControlTabNavigation(card, KeyboardNavigationMode.Cycle);
        var body = new StackPanel();
        card.Child = body;
        var top = new DockPanel { LastChildFill = true };
        var close = new Button { Content = "×", FontSize = 24, Width = 42, Height = 42, Padding = new Thickness(0), Style = K.Style("Btn") };
        System.Windows.Automation.AutomationProperties.SetName(close, L.T("بستن پیشنهاد تبلیغاتی", "Close promotional offer"));
        DockPanel.SetDock(close, Dock.Right); top.Children.Add(close);
        var brand = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var logo = new Image { Source = new BitmapImage(new Uri("pack://application:,,,/Assets/potio-logo.png")), Width = 76, Height = 76, Stretch = Stretch.Uniform };
        // Clip to actual circular brand rim; rectangular black corners never cover the themed card.
        logo.Clip = new EllipseGeometry(new Point(38, 38), 36.7, 36.7);
        var logoBox = new Border { Margin = new Thickness(0, 0, 12, 0), Child = logo };
        brand.Children.Add(logoBox);
        var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var brandName = PromoText("POTIO VPN", "POTIO VPN", 15, "Accent", FontWeights.Bold); brandName.FlowDirection = FlowDirection.LeftToRight;
        names.Children.Add(brandName);
        names.Children.Add(PromoText("پیشنهاد تبلیغاتی", "Advertisement", 11, "Muted", FontWeights.Medium));
        brand.Children.Add(names); top.Children.Add(brand); body.Children.Add(top);
        var title = PromoText("وی‌پی‌ان متناسب با نیازت رو انتخاب کن", "Choose a VPN that suits your needs", 23, "Text", FontWeights.Bold);
        title.Margin = new Thickness(0, 22, 0, 9); body.Children.Add(title);
        var desc = PromoText("از بسته‌های کم‌حجم تا سرویس‌های متنوع؛ قیمت‌ها و روش‌های اتصال رو مقایسه کن.", "From smaller data plans to different services, compare prices and connection options.", 14, "Muted", FontWeights.Medium);
        body.Children.Add(desc);
        var chips = new UniformGrid { Rows = 1, Columns = 3, Margin = new Thickness(0, 16, 0, 12) };
        foreach (var pair in new[] { ("قیمت مناسب", "Affordable prices"), ("مسیرهای متنوع", "Multiple routes"), ("پشتیبانی اختصاصی", "Dedicated support") })
        {
            var chip = new Border { CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), Padding = new Thickness(8, 10, 8, 10), Margin = new Thickness(3) };
            chip.SetResourceReference(Border.BackgroundProperty, "Card2Fill"); chip.SetResourceReference(Border.BorderBrushProperty, "Line");
            var text = PromoText(pair.Item1, pair.Item2, 13, "Text", FontWeights.SemiBold);
            text.TextAlignment = TextAlignment.Center; text.VerticalAlignment = VerticalAlignment.Center; chip.Child = text; chips.Children.Add(chip);
        }
        body.Children.Add(chips);
        var handle = new TextBox { Text = PotioPromo.Handle, IsReadOnly = true, FlowDirection = FlowDirection.LeftToRight,
            TextAlignment = TextAlignment.Center, FontSize = 15, FontWeight = FontWeights.Bold, Padding = new Thickness(10),
            Style = K.Style("Input"), Margin = new Thickness(0, 0, 0, 12) };
        handle.SetResourceReference(Control.ForegroundProperty, "Accent");
        System.Windows.Automation.AutomationProperties.SetName(handle, "Telegram: " + PotioPromo.Handle);
        body.Children.Add(handle);
        var cta = new Button { Content = L.T("دیدن قیمت‌ها و خرید اشتراک", "View prices and buy a subscription"),
            Style = K.Style("BtnPrimary"), FontSize = 15, MinHeight = 48, HorizontalAlignment = HorizontalAlignment.Stretch };
        body.Children.Add(cta);
        var error = PromoText("", "", 12, "Red", FontWeights.Medium); error.Visibility = Visibility.Collapsed;
        error.Margin = new Thickness(0, 8, 0, 0); body.Children.Add(error);
        var hide = new Button { Content = L.T("دیگه نشون نده", "Don't show again"), Style = K.Style("BtnIcon"),
            HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 0) };
        body.Children.Add(hide);
        bool confirming = false;
        void Decline()
        {
            ClosePotioPromo();
            if (IsActive && Shown)
                ShowToast(L.T("بوفی تسلیم شد! 😄", "Boofi surrenders! 😄"),
                    L.T("باشه، تو بردی! بوفی دیگه اصرار نمی‌کنه.", "All right, you win! Boofi won't insist."));
        }

        void AskSupport()
        {
            if (confirming || !ReferenceEquals(_potioOverlay, host)) return;
            confirming = true;
            // Replace the offer in the same in-app card. No second modal, blocked escape, sound or forced navigation.
            while (body.Children.Count > 1) body.Children.RemoveAt(1);
            var question = PromoText("قبل از اینکه بری، دوست داری از سازنده شب‌پا حمایت کنی؟", "Before you go, would you like to support Shabpa’s developer?", 21, "Text", FontWeights.Bold);
            question.Margin = new Thickness(0, 18, 0, 9); body.Children.Add(question);
            var detail = PromoText("با دیدن سرویس‌های پوتیو می‌تونی از ادامه ساخت شب‌پا حمایت کنی. انتخاب کاملاً با خودته. 🦉", "Exploring Potio’s plans is one way to support Shabpa. It’s entirely your choice. 🦉", 14, "Muted", FontWeights.Medium);
            body.Children.Add(detail);
            var choices = new UniformGrid { Rows = 1, Columns = 2, Margin = new Thickness(0, 18, 0, 0) };
            var yes = new Button { Content = L.T("می‌خوام حمایت کنم", "I’d like to support"), Style = K.Style("BtnPrimary"), MinHeight = 46, Margin = new Thickness(3) };
            var no = new Button { Content = L.T("نه، نمی‌خوام", "No, thanks"), Style = K.Style("Btn"), MinHeight = 46, Margin = new Thickness(3) };
            choices.Children.Add(yes); choices.Children.Add(no); body.Children.Add(choices);
            var supportError = PromoText("", "", 12, "Red", FontWeights.Medium);
            supportError.Visibility = Visibility.Collapsed; body.Children.Add(supportError);
            yes.Click += (_, _) =>
            {
                if (OpenPotioLink()) ClosePotioPromo();
                else { supportError.Text = L.T("باز کردن تلگرام ممکن نشد: " + PotioPromo.Handle, "Could not open Telegram: " + PotioPromo.Handle); supportError.Visibility = Visibility.Visible; }
            };
            no.Click += (_, _) => Decline();
            no.Focus(); // declining is as easy as supporting
        }

        close.Click += (_, _) => { if (confirming) Decline(); else AskSupport(); };
        cta.Click += (_, _) =>
        {
            if (OpenPotioLink()) ClosePotioPromo();
            else { error.Text = L.T("باز کردن تلگرام ممکن نشد. نام ربات را کپی کن.", "Could not open Telegram. Copy the bot handle instead."); error.Visibility = Visibility.Visible; }
        };
        hide.Click += async (_, _) =>
        {
            hide.IsEnabled = false;
            // Save immediately so escape, Alt+Tab or the optional support prompt cannot undo the user's opt-out.
            if (await Task.Run(() => PotioPromo.TryHideForever(Hub.I.Store.Folder)))
            {
                _potioSuppressed = true;
                if (ReferenceEquals(_potioOverlay, host) && PotioEligible(direct)) AskSupport();
            }
            else if (ReferenceEquals(_potioOverlay, host)) { error.Text = L.T("ذخیره تنظیم انجام نشد. دوباره تلاش کن.", "Could not save your preference. Please try again."); error.Visibility = Visibility.Visible; hide.IsEnabled = true; }
        };
        var scroll = new ScrollViewer { Focusable = false, IsTabStop = false, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = card };
        host.Children.Add(scroll);
        _potioPreviousFocus = Keyboard.FocusedElement;
        _potioFrameEnabled = Frame.IsEnabled;
        _potioOverlay = host;
        _potioDirect = direct;
        Root.Children.Add(host);
        Frame.IsEnabled = false;
        close.Focus();
        // Only count a foreground card actually attached and visible.
        if (ReferenceEquals(_potioOverlay, host) && host.IsVisible && IsActive && Shown) return true;
        ClosePotioPromo();
        return false;
    }

    private void ClosePotioPromo()
    {
        if (_potioOverlay is not { } layer) return;
        _potioOverlay = null;
        _potioDirect = false;
        Root.Children.Remove(layer);
        Frame.IsEnabled = _potioFrameEnabled;
        if (IsActive && Shown && _potioPreviousFocus is UIElement { IsVisible: true, IsEnabled: true } previous) previous.Focus();
        _potioPreviousFocus = null;
    }
}
