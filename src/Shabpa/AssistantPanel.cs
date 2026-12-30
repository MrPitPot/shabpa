using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Shabpa.Core;

namespace Shabpa;

/// <summary>The typing part of the command box (hint, text field, result card), shared by the stand-alone window and the
/// speech bubble next to Bidar in the main window. The parser runs offline; nothing runs until the card with the exact time
/// is confirmed, and unclear text gets choices instead of a guess. Bidar's mood is reported through <see cref="Mood"/>.</summary>
public sealed class AssistantPanel : StackPanel
{
    private readonly TextBox _input;
    private readonly StackPanel _result = new() { Margin = new Thickness(0, 12, 0, 0) };
    private readonly TextBlock _hint = new() { TextWrapping = TextWrapping.Wrap };
    private PasswordBox? _ownerPassword;
    private CancellationTokenSource? _ownerAttempt;

    /// <summary>Bidar should look like this now.</summary>
    public event Action<BidarMood>? Mood;
    /// <summary>A reply was written (Bidar can talk).</summary>
    public event Action? Spoke;
    /// <summary>The person typed something or pressed a button (Bidar is not asleep).</summary>
    public event Action? Activity;

    public AssistantPanel(bool showSend = false)
    {
        FlowDirection = Ui.Flow;
        _hint.Style = (Style)Application.Current.Resources["Tip"];
        _input = new TextBox { Style = (Style)Application.Current.Resources["Input"], FontSize = 15, MaxLength = CommandText.MaxLength, Margin = new Thickness(0, 10, 0, 0) };
        _input.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            Understand();
        };
        InputMethod.SetIsInputMethodEnabled(_input, true);
        _input.TextChanged += (_, _) =>
        {
            if (BidarJokes.IsEnglish(_input.Text) is bool english)
                _input.FlowDirection = english ? FlowDirection.LeftToRight : FlowDirection.RightToLeft;
            else if (string.IsNullOrWhiteSpace(_input.Text)) _input.FlowDirection = Ui.Flow;
            Activity?.Invoke();
        };
        Children.Add(_hint);
        Children.Add(_input);
        if (showSend) Children.Add(Btn(L.T("ارسال", "Send"), "BtnPrimary", Understand));
        Children.Add(_result);
        Unloaded += (_, _) => CancelOwnerPrompt();
        Idle();
    }

    public void FocusInput()
    {
        FocusManager.SetFocusedElement(FocusManager.GetFocusScope(_input), _input);
        _input.Focus();
        Keyboard.Focus(_input);
    }

    /// <summary>Test aid: types <paramref name="text"/> and presses Enter.</summary>
    internal void Submit(string text)
    {
        _input.Text = text;
        Understand();
    }

    /// <summary>Back to the empty state (hint only).</summary>
    public void Reset()
    {
        _input.Clear();
        Idle();
    }

    private void Idle()
    {
        CancelOwnerPrompt();
        Mood?.Invoke(BidarMood.Idle);
        _hint.Text = L.T("مثلاً «ساعت ۲ شب خاموش کن»، «وقتی دانلود تموم شد بخوابون»، «نیم ساعت دیگه یادم بنداز چای رو بردارم». Enter برای فهمیدن.",
            "For example “shut down at 2am”, “sleep when the download is done”, “remind me in 30 min to check the tea”. Enter to read it.");
        _result.Children.Clear();
    }

    private static TextBlock Line(string text, string brush = "Text", double size = 14, FontWeight? weight = null)
    {
        var t = new TextBlock
        {
            Text = text, TextWrapping = TextWrapping.Wrap, FontSize = size, FontWeight = weight ?? FontWeights.Normal,
            FlowDirection = L.En ? FlowDirection.LeftToRight : FlowDirection.RightToLeft,
            LineHeight = 24, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, Margin = new Thickness(0, 4, 0, 4),
        };
        t.SetResourceReference(TextBlock.ForegroundProperty, brush); // follows a theme change while the box is open
        return t;
    }

    private Button Btn(string text, string style, Action click)
    {
        var b = new Button { Content = text, Style = (Style)Application.Current.Resources[style], Padding = new Thickness(16, 10, 16, 10), Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
        b.Click += (_, _) => { Activity?.Invoke(); click(); };
        return b;
    }

    private void Understand()
    {
        var text = _input.Text;
        if (string.IsNullOrWhiteSpace(text)) return;
        CancelOwnerPrompt();
        var english = BidarJokes.IsEnglish(text);
        using var chat = L.Scope(english); // the card and the answer are in the language the person writes in
        if (SupportOwnerCommand.Matches(text))
        {
            // Never feed a support password typed by mistake into parsing, chat history, logs or undo.
            _input.Clear();
            _input.IsUndoEnabled = false;
            _input.IsUndoEnabled = true;
            ShowOwnerPrompt(english);
            return;
        }
        if (PotioRequest.Matches(text))
        {
            _input.Clear();
            _result.Children.Clear();
            Mood?.Invoke(BidarMood.Happy);
            _result.Children.Add(Line(L.T("اگه دنبال وی‌پی‌ان هستی، پوتیو وی‌پی‌ان رو معرفی می‌کنم. می‌تونی سرویس‌ها و قیمت‌ها رو بررسی کنی؛ انتخاب با خودته: " + PotioPromo.Handle,
                "If you're looking for a VPN, here's Potio VPN. You can review its services and prices and decide for yourself: " + PotioPromo.Handle), "Text"));
            void ShowOffer() { if (Application.Current?.MainWindow is MainWindow main) main.RequestPotioFromChat(); }
            _result.Children.Add(Btn(L.T("معرفی پوتیو وی‌پی‌ان", "About Potio VPN"), "Btn", ShowOffer));
            ShowOffer();
            Spoke?.Invoke();
            return;
        }
        var result = CommandParser.Parse(text, DateTime.Now);
        Log.Write($"assistant parse: {result.Status} {result.Command?.Intent} conf={result.Confidence:0.00}"); // never the text itself: it can be personal
        _result.Children.Clear();
        switch (result.Status)
        {
            case CommandStatus.Ready when result.Command is { Immediate: true } instant:
                // shows or tells, or changes something visible and undoable on the spot: no card to confirm
                if (instant.Value.StartsWith("gift:", StringComparison.Ordinal)) { _ = RedeemGift(instant.Value[5..]); break; }
                if (instant.Value.StartsWith("fcode:", StringComparison.Ordinal)) { _ = RedeemFeatherCode(instant.Value[6..]); break; }
                var reply = Hub.I.RunAssistant(instant, "box");
                Mood?.Invoke(reply.Ok ? BidarMood.Happy : BidarMood.Worried);
                _result.Children.Add(Line(L.En ? reply.En : reply.Fa, reply.Ok ? "Text" : "Red"));
                if (reply.Ok && (instant.Intent != CommandIntent.Info || instant.Value.StartsWith("admin:", StringComparison.Ordinal) || instant.Value.StartsWith("gift:", StringComparison.Ordinal))) _input.Clear();   // the owner's passphrase never stays on screen
                Spoke?.Invoke();
                break;
            case CommandStatus.Ready when result.Command is { } command:
                Confirm(command);
                break;
            default:
                Mood?.Invoke(result.Status == CommandStatus.Unknown ? BidarMood.Confused : BidarMood.Think);
                _result.Children.Add(Line(result.Question, "Text", 14.5, FontWeights.SemiBold));
                foreach (var choice in result.Choices)
                {
                    var c = choice;
                    _result.Children.Add(Btn(c.Summary(DateTime.Now), "Btn", () => Confirm(c)));
                }
                Spoke?.Invoke();
                break;
        }
    }

    private void CancelOwnerPrompt()
    {
        _ownerPassword?.Clear();
        _ownerPassword = null;
        var attempt = _ownerAttempt;
        _ownerAttempt = null;
        attempt?.Cancel();
        // The async handler owns disposal after the request has observed cancellation.
    }

    private void ShowOwnerPrompt(bool? english)
    {
        _ownerPassword?.Clear();
        _ownerPassword = null;
        _result.Children.Clear();
        var hub = Hub.I;
        if (hub.Demo || hub.DryRun)
        {
            _result.Children.Add(Line(L.T("ورود مدیر در پیش‌نمایش انجام نمی‌شود.", "Owner sign-in is unavailable in preview.")));
            return;
        }
        if (hub.Support.IsAdmin)
        {
            _result.Children.Add(Line(L.T("ورود مدیر پشتیبانی قبلاً توسط سرور تأیید شده.", "The support server has verified your owner sign-in."), "Accent"));
            _result.Children.Add(Btn(L.T("باز کردن تیکت‌ها", "Open support tickets"), "BtnPrimary", OpenOwnerTickets));
            _result.Children.Add(Btn(L.T("خروج مدیر", "Sign out"), "Btn", () => { hub.Support.SignOut(); ShowOwnerPrompt(english); }));
            return;
        }
        if (!hub.Support.Available)
        {
            _result.Children.Add(Line(L.T("آدرس سرور در پشتیبانی تنظیم نشده.", "The support server address is not configured."), "Red"));
            return;
        }
        _result.Children.Add(Line(L.T("کلید مدیر سرور پشتیبانی را فقط در کادر رمز وارد کن. کلید در چت نمی‌ماند و فقط پس از تأیید سرور رمزگذاری‌شده روی این ویندوز ذخیره می‌شود.",
            "Enter the support server owner key only in the masked field. It is not part of the chat and is saved encrypted for this Windows user only after server verification.")));
        var endpoint = hub.Support.Endpoint;
        _result.Children.Add(Line(endpoint, "Muted", 12.5));
        var password = new PasswordBox
        {
            Style = (Style)Application.Current.Resources["InputPass"], MaxLength = 256,
            FlowDirection = FlowDirection.LeftToRight, Margin = new Thickness(0, 8, 0, 0),
        };
        _ownerPassword = password;
        _result.Children.Add(password);
        var sign = new Button { Content = L.T("تأیید کلید و ورود", "Verify key and sign in"), Style = (Style)Application.Current.Resources["BtnPrimary"], Margin = new Thickness(0, 8, 0, 0) };
        var note = Line("", "Muted", 13);
        _result.Children.Add(sign);
        _result.Children.Add(note);
        _result.Children.Add(Btn(L.T("لغو", "Cancel"), "Btn", Idle));
        sign.Click += async (_, _) =>
        {
            using var chat = L.Scope(english);
            if (_ownerAttempt is not null) return;
            var key = password.Password;
            password.Clear();
            if (!SupportClient.ValidOwnerKey(key))
            {
                note.Text = L.T("کلید معتبر مدیر وارد نشده.", "Enter a valid owner key.");
                return;
            }
            if (endpoint != hub.Support.Endpoint)
            {
                note.Text = L.T("آدرس سرور تغییر کرد؛ دوباره ورود را باز کن.", "The server address changed; reopen sign-in.");
                return;
            }
            var attempt = new CancellationTokenSource();
            _ownerAttempt = attempt;
            sign.IsEnabled = password.IsEnabled = false;
            note.Text = L.T("در حال بررسی با سرور…", "Verifying with the server…");
            try
            {
                var (tickets, error) = await hub.Support.SignInAsync(endpoint, key, attempt.Token);
                if (!ReferenceEquals(_ownerAttempt, attempt)) return;
                _ownerAttempt = null;
                if (tickets is null || !hub.Support.IsAdmin)
                {
                    Mood?.Invoke(BidarMood.Worried);
                    note.Text = error ?? L.T("ورود تأیید نشد.", "Owner sign-in was not verified.");
                    sign.IsEnabled = password.IsEnabled = true;
                    password.Focus();
                    Spoke?.Invoke();
                    return;
                }
                Mood?.Invoke(BidarMood.Happy);
                Spoke?.Invoke();
                ShowOwnerPrompt(english);
            }
            finally { if (ReferenceEquals(_ownerAttempt, attempt)) _ownerAttempt = null; attempt.Dispose(); }
        };
        password.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            if (sign.IsEnabled) sign.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        };
        password.Focus();
    }

    private static void OpenOwnerTickets()
    {
        Hub.I.RequestPage("support");
        (Application.Current as App)?.ShowWindow();
    }

    /// <summary>A feather code goes to the bot, so the answer comes a moment later.</summary>
    private async Task RedeemFeatherCode(string code)
    {
        var english = BidarJokes.IsEnglish(_input.Text);
        using (L.Scope(english)) _result.Children.Add(Line(L.T("یه لحظه، دارم چک می‌کنم…", "One moment, checking…"), "Muted"));
        string text;
        using (L.Scope(english)) text = await Hub.I.RedeemFeatherCodeAsync(code);
        using var chat = L.Scope(english);
        _result.Children.Clear();
        var ok = text.Contains("اضافه شد") || text.Contains("were added");
        Mood?.Invoke(ok ? BidarMood.Happy : BidarMood.Confused);
        _result.Children.Add(Line(text, ok ? "Text" : "Red"));
        if (ok) _input.Clear();
        Spoke?.Invoke();
    }

    /// <summary>A gift code needs the server, so the answer comes a moment later; the box shows that it is checking meanwhile.</summary>
    private async Task RedeemGift(string code)
    {
        var english = BidarJokes.IsEnglish(_input.Text);
        using (L.Scope(english)) _result.Children.Add(Line(L.T("یه لحظه، دارم چک می‌کنم…", "One moment, checking…"), "Muted"));
        string text;
        using (L.Scope(english)) text = await Hub.I.RedeemGiftAsync(code);
        using var chat = L.Scope(english);
        _result.Children.Clear();
        var ok = text.Contains("پَر رایگان") || text.Contains("free feathers");
        Mood?.Invoke(ok ? BidarMood.Happy : BidarMood.Confused);
        _result.Children.Add(Line(text, ok ? "Text" : "Red"));
        if (ok) _input.Clear();                                       // the code never stays on screen
        Spoke?.Invoke();
    }

    /// <summary>The confirmation card: the exact time in words, then a confirm button. Power actions use the danger style.</summary>
    private void Confirm(AssistantCommand command)
    {
        using var chat = L.Scope(command.ChatEnglish);
        Mood?.Invoke(BidarMood.Think);
        _result.Children.Clear();
        var now = DateTime.Now;
        var danger = command.Intent == CommandIntent.Power && command.Action is not PowerAction.Lock;
        var box = new Border
        {
            CornerRadius = new CornerRadius(14), Padding = new Thickness(16, 12, 16, 12),
            Child = Line(command.Summary(now), danger ? "Red" : "Accent", 14.5, FontWeights.SemiBold),
        };
        box.SetResourceReference(Border.BackgroundProperty, danger ? "HueESoft" : "HueASoft");
        _result.Children.Add(box);
        if (command.Defaulted)
            _result.Children.Add(Line(L.T("ساعت دقیق رو نگفتی؛ این ساعت رو گذاشتم. اگه درست نیست، دقیق‌ترش رو بنویس.", "You did not give an exact time, so I picked this one. If it is wrong, type it more exactly."), "Muted", 12.5));
        if (command.Intent == CommandIntent.Wake)
            _result.Children.Add(Line(L.T("سیستم فقط از حالت خواب یا هایبرنیت بیدار می‌شه، نه از خاموشی کامل.", "The PC can only wake from sleep or hibernation, not from fully off."), "Muted", 12.5));
        _result.Children.Add(Btn(L.T("تأیید", "Confirm"), danger ? "BtnDanger" : "BtnPrimary", () => Run(command)));
        _result.Children.Add(Btn(L.T("نه، بی‌خیال", "No, never mind"), "Btn", Idle));
        Spoke?.Invoke();
    }

    private void Run(AssistantCommand command)
    {
        using var chat = L.Scope(command.ChatEnglish);
        var reply = Hub.I.RunAssistant(command, "box");
        _result.Children.Clear();
        Mood?.Invoke(reply.Ok ? BidarMood.Happy : BidarMood.Worried);
        _result.Children.Add(Line(L.En ? reply.En : reply.Fa, reply.Ok ? "Text" : "Red"));
        if (reply.Ok) _input.Clear();
        _input.Focus();
        Spoke?.Invoke();
    }
}
