using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using Shabpa.Core;

namespace Shabpa;

/// <summary>Private QA entry point only. No configured endpoint, no background contact or automatic wallet credit.</summary>
internal sealed class PortableAccountWindow : Window
{
    private readonly Hub _hub;
    private readonly PortableCloudClient? _client;
    private readonly PortableJournal _journal;
    private readonly PortablePurchaseJournal _purchaseJournal;
    private readonly string _pendingFile;
    private readonly string _sessionFile, _exportFile, _bindingFile;
    private readonly CancellationTokenSource _stop = new();
    private readonly StackPanel _panel = new() { Margin = new Thickness(18) };
    private readonly CheckBox _progress = new(), _name = new(), _archive = new(), _history = new(), _walletConsent = new();
    private readonly ComboBox _products = new() { Margin = new Thickness(0, 5, 0, 0), DisplayMemberPath = "Label" };
    private readonly TextBlock _walletText = new() { TextWrapping = TextWrapping.Wrap };
    private PortableWalletRead? _wallet;
    private PortableLookSnapshot? _look;
    private readonly StackPanel _lookPanel = new();
    private readonly ContentControl _lookPreview = new();
    private readonly Dictionary<string,ComboBox> _lookSlots = new(StringComparer.Ordinal);
    private sealed record LookChoice(string? Id,string Label);
    private sealed record ProductRow(PortableProduct Product,string Label);
    private readonly CheckBox _automatic = new();
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0) };
    private PortableSession? _session;
    private PortableConsent _approved = new(false, false, false, false);
    private bool _busy;

    internal PortableAccountWindow(Hub hub)
    {
        _hub = hub;
        Title = L.T("پشتیبان ابری آزمایشی بوفی", "Boofi cloud backup (private staging)");
        Width = 570; MaxHeight = 760; SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        FlowDirection = L.En ? FlowDirection.LeftToRight : FlowDirection.RightToLeft;
        Content = new ScrollViewer { Content = _panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        _pendingFile = Path.Combine(hub.Store.Folder, "portable-v3-pending.json");
        _journal = new(_pendingFile);
        _purchaseJournal = new(Path.Combine(hub.Store.Folder,"portable-v3-wallet-pending.json"));
        _sessionFile = Path.Combine(hub.Store.Folder, "portable-v3-session.json");
        _bindingFile = Path.Combine(hub.Store.Folder, "portable-v3-binding.json");
        _exportFile = Path.Combine(hub.Store.Folder, "portable-v3-restored-summary.json");
        var uri=PortableCloudClient.QaOrigin(PrivateQa.Enabled,hub.Demo,hub.Store.ReadOnly,
            Environment.GetCommandLineArgs().Contains("--portable-account-staging",StringComparer.Ordinal),
            Environment.GetEnvironmentVariable("SHABPA_PORTABLE_ACCOUNT_STAGING"));
        _panel.Children.Add(new TextBlock { Text = L.T(
            "اختیاری: اتصال تأییدشده تلگرام، پشتیبان سطح و نشان‌ها و در صورت انتخاب نام، خلاصه بازی و دارایی محلی. پرها و خریدهای محلی فقط نسخهٔ پشتیبان تأییدنشده‌اند. کیف پول سروری جداگانه موجودی و مالکیت تأییدشده را نشان می‌دهد. رمزها، مسیر فایل‌ها و تاریخ تولد ارسال نمی‌شوند. خاموش‌کردن همگام‌سازی کپی قبلی را حذف نمی‌کند.",
            "Optional: verified Telegram login, level and achievement backup, and separately selected name, game summaries and local assets. Local feathers and purchases are unverified archives only; no local credit is issued. The separately authorized server wallet shows verified server balance and ownership. Passwords, file paths and birthdays are not sent. Turning sync off does not erase existing cloud copies."), TextWrapping = TextWrapping.Wrap });
        if (uri is null)
        {
            _panel.Children.Add(new TextBlock { Text = L.T("سرور آزمایشی تنظیم نشده است؛ هیچ اتصال شبکه‌ای برقرار نمی‌شود.", "No staging endpoint configured; no network request will be made."), TextWrapping = TextWrapping.Wrap });
            return;
        }
        _client = new(uri);
        _panel.Children.Add(new TextBlock { Text = uri.AbsoluteUri });
        AddCheck(_progress, L.T("سطح و نشان‌ها", "Level and achievements"));
        AddCheck(_name, L.T("نام نمایشی", "Display name"));
        AddCheck(_archive, L.T("نسخه پشتیبان دارایی محلی (غیرقابل خرج)", "Local asset archive (non-spendable)"));
        AddCheck(_history, L.T("خلاصه نام بازی، زمان و مدت", "Game name, start time and duration summaries"));
        AddCheck(_walletConsent,L.T("کیف پول تأییدشدهٔ سروری (جدا از پرهای محلی)", "Verified server wallet (separate from local feathers)"));
        AddCheck(_automatic, L.T("پشتیبان خودکار فقط پس از تغییر (بدون پر و خرید)", "Automatic change-triggered backup (no feathers or purchases)"));
        RestoreLocal();
        _automatic.IsChecked = _hub.PortableBackground?.Enabled == true;
        AddButton(L.T("ورود یا ادامه حساب تلگرام", "Sign in / resume Telegram account"), Login);
        AddButton(L.T("ذخیره انتخاب حریم خصوصی", "Save privacy selection"), SetConsent);
        AddButton(L.T("پشتیبان‌گیری اکنون / تلاش مجدد", "Backup now / retry pending changes"), Backup);
        AddButton(L.T("دریافت نسخه پشتیبان برای بررسی", "Download backup for review"), Restore);
        AddButton(L.T("دریافت موجودی و مالکیت سروری", "Read server balance and ownership"), ReadWallet);
        _panel.Children.Add(_walletText); _panel.Children.Add(_products);
        _panel.Children.Add(_lookPanel); _panel.Children.Add(_lookPreview);
        AddButton(L.T("ذخیره ظاهر تأییدشده حساب", "Save verified account look"), SaveLook);
        AddButton(L.T("پوشیدن لباس سروری در این نشست", "Wear saved server outfit for this session"), WearAccountLook);
        AddButton(L.T("بازگشت به لباس محلی", "Return to local outfit"), ReturnLocalLook);
        AddButton(L.T("خرید سروری / تلاش مجدد خرید در انتظار", "Buy server item / retry pending purchase"), BuyWallet);
        AddButton(L.T("ورود مجدد (حفظ حساب و درخواست‌ها)", "Reauthenticate (keep binding and pending requests)"), Relogin);
        AddButton(L.T("حذف پشتیبان ابری (بدون تغییر کیف پول)", "Delete cloud backup (wallet untouched)"), DeleteBackup);
        AddButton(L.T("توقف و خروج", "Disable and sign out"), SignOut);
        _panel.Children.Add(_status);
        Closed += (_, _) => { _stop.Cancel(); _client.Dispose(); _stop.Dispose(); };
    }
    private void AddCheck(CheckBox box, string label) { box.Content = label; box.Margin = new Thickness(0, 8, 0, 0); _panel.Children.Add(box); }
    private void AddButton(string label, Func<Task> action)
    {
        var b = new Button { Content = label, Margin = new Thickness(0, 6, 0, 0), Padding = new Thickness(8, 4, 8, 4) };
        b.Click += async (_, _) =>
        {
            if (_busy) return; _busy = true;
            try { await action(); }
            catch (OperationCanceledException) { }
            catch (Exception) { _status.Text = L.T("درخواست کامل نشد؛ داده محلی و درخواست در انتظار حفظ شدند.", "Request incomplete; local data and pending changes have been preserved."); }
            finally { _busy = false; }
        };
        _panel.Children.Add(b);
    }
    private void RestoreLocal()
    {
        if (!File.Exists(_sessionFile)) return;
        try
        {
            var saved = JsonSerializer.Deserialize<PortableSavedSession>(File.ReadAllText(_sessionFile), PortableCloudClient.Json);
            if (saved is null || saved.Origin != _client!.Origin.AbsoluteUri || !PortableCloudClient.Id(saved.AccountId, 43) || !PortableBinding.Matches(_bindingFile,_client.Origin,saved.AccountId)) return;
            var token = Secret.Unprotect(saved.ProtectedToken);
            if (!PortableCloudClient.Id(token, 43)) return;
            _session = new(saved.AccountId, token); _approved = saved.Consent;
            _progress.IsChecked = _approved.Progress; _name.IsChecked = _approved.Name;
            _archive.IsChecked = _approved.Archive; _history.IsChecked = _approved.History; _walletConsent.IsChecked = _approved.Wallet;
        }
        catch { /* no silent replacement of corrupt credentials */ }
    }
    private void SaveSession()
    {
        var s = _session ?? throw new InvalidOperationException();
        PortableJournal.AtomicWrite(_sessionFile, JsonSerializer.Serialize(new PortableSavedSession(
            _client!.Origin.AbsoluteUri, s.AccountId, Secret.Protect(s.Token), _approved), PortableCloudClient.Json), true);
    }
    private async Task Login()
    {
        if (_session is not null) { _status.Text = L.T("حساب محلی آماده است.", "Local account is available."); return; }
        if (File.Exists(_sessionFile)) throw new InvalidDataException("Existing session must be reviewed");
        var login = await _client!.Begin(_stop.Token);
        if (MessageBox.Show(L.T("پیوند ورود تلگرام باز شود؟", "Open the Telegram login link?"), Title,
            MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(login.Url) { UseShellExecute = true });
        using var ttl = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        ttl.CancelAfter(TimeSpan.FromSeconds(login.ExpiresIn));
        while (_session is null)
        {
            await Task.Delay(TimeSpan.FromSeconds(login.PollAfter), ttl.Token);
            var result = await _client.Poll(login, ttl.Token);
            if (result is null) continue;
            var pending = _journal.Read();
            if (pending is not null && (result.AccountId != pending.AccountId || pending.Origin != _client.Origin.AbsoluteUri))
            { await _client.Logout(result, ttl.Token); throw new InvalidDataException("Different account"); }
            var binding=PortableBinding.Read(_bindingFile);
            if (binding is not null && !PortableBinding.Matches(_bindingFile,_client.Origin,result.AccountId))
            { await _client.Logout(result,ttl.Token); throw new InvalidDataException("This local profile belongs to another account"); }
            if (binding is null && MessageBox.Show(L.T("این پروفایل محلی برای پشتیبان‌گیری به حساب تلگرام تأییدشده متصل شود؟ حساب‌های دیگر به این داده‌ها دسترسی نخواهند داشت.",
                "Bind this local profile to the verified Telegram account for backup? Other accounts cannot use this profile's data."),Title,MessageBoxButton.YesNo)!=MessageBoxResult.Yes)
            { await _client.Logout(result,ttl.Token); return; }
            PortableBinding.Bind(_bindingFile,_client.Origin,result.AccountId);
            _session = result; SaveSession();
        }
        _status.Text = L.T("حساب تأیید شد؛ ابتدا انتخاب حریم خصوصی را ذخیره کن.", "Account verified. Save privacy selection first.");
    }
    private PortableConsent Selection() => new(_progress.IsChecked == true, _name.IsChecked == true,
        _archive.IsChecked == true, _history.IsChecked == true, _walletConsent.IsChecked == true);
    private async Task SetConsent()
    {
        var session = _session ?? throw new InvalidOperationException();
        var selected = Selection();
        BoofiOutfit.ClearVerifiedAccount();
        ClearWalletView();
        // Turning off any category stops local writes immediately, even if the network fails.
        _approved = new(false, false, false, false); SaveSession();
        _hub.PortableBackground?.Disable();
        await _client!.Consent(session, selected, _stop.Token);
        _approved = selected; SaveSession();
        if (selected.Progress && _automatic.IsChecked == true) _hub.PortableBackground?.Enable(session.AccountId);
        _status.Text = L.T("انتخاب ذخیره شد.", "Privacy selection saved.");
    }
    private async Task Backup()
    {
        var session = _session ?? throw new InvalidOperationException();
        if (!_approved.Progress || Selection() != _approved) throw new InvalidOperationException("Consent not saved");
        var pending = _journal.Read();
        if (pending is null)
        {
            var snapshot = await _client!.Get(session, _stop.Token);
            var changes = PortableProfileProjection.Build(_hub, snapshot, _approved);
            if (_approved.Name && snapshot.Profile.GetProperty("name") is {ValueKind:JsonValueKind.String} remoteName &&
                _hub.Settings.Birthday.Name.Length>0 && remoteName.GetString()!=_hub.Settings.Birthday.Name &&
                PortableHistory.SafeText(_hub.Settings.Birthday.Name,60) && MessageBox.Show(
                    L.T("نام ذخیره‌شده در حساب با این دستگاه متفاوت است. نام این دستگاه جایگزین شود؟",
                        "The saved account name differs. Replace it with this device's name?"),Title,MessageBoxButton.YesNo)==MessageBoxResult.Yes)
                changes["name"]=_hub.Settings.Birthday.Name;
            if (changes.Count == 0) { _status.Text = L.T("تغییری برای ارسال وجود ندارد.", "No changes to send."); return; }
            pending = _journal.Create(_client.Origin, session.AccountId, snapshot.Rev, JsonSerializer.SerializeToElement(changes, PortableCloudClient.Json));
        }
        // A pending write must still match the currently selected scope.
        using var doc = JsonDocument.Parse(pending.Body);
        foreach (var field in doc.RootElement.GetProperty("changes").EnumerateObject())
            if (!(field.Name switch { "progress" => _approved.Progress, "name" => _approved.Name, "archive" => _approved.Archive, "history" => _approved.History, _ => false }))
                throw new InvalidOperationException("Pending change no longer has consent");
        if (!await _client!.Put(session, pending, _stop.Token))
        { _status.Text = L.T("تعارض نسخه؛ درخواست قبلی محفوظ است و هیچ داده‌ای بازنویسی نشد.", "Version conflict; pending request is preserved and no data was overwritten."); return; }
        _journal.Complete(pending);
        _status.Text = L.T("پشتیبان تأیید شد.", "Backup acknowledged.");
    }
    private async Task Restore()
    {
        var session = _session ?? throw new InvalidOperationException();
        if (!_approved.Progress || Selection() != _approved) throw new InvalidOperationException();
        var snapshot = await _client!.Get(session, _stop.Token);
        // Keep a review copy; never replace local histories/ownership or apply spendable credit.
        PortableJournal.AtomicWrite(_exportFile, JsonSerializer.Serialize(snapshot, PortableCloudClient.Json), true);
        if (!snapshot.Profile.TryGetProperty("progress", out var p) || !RewardsCloudProgress.TryRead(p, out var remote) || remote is null)
            throw new InvalidDataException("Invalid progress");
        if (MessageBox.Show(L.T("فقط سطح و نشان‌ها به صورت ادغام امن بازیابی شوند؟ پرها، خریدها و سوابق محلی تغییر نمی‌کنند.",
            "Merge only level and achievement metadata? Feathers, purchases and local history remain unchanged."), Title,
            MessageBoxButton.YesNo) == MessageBoxResult.Yes && remote.ApplyTo(_hub.Rewards.State))
            _hub.Store.Save();
        if (_approved.Name && snapshot.Profile.GetProperty("name") is { ValueKind: JsonValueKind.String } remoteName &&
            remoteName.GetString() is { Length: > 0 } n && PortableHistory.SafeText(n,BirthdaySettings.MaxName) &&
            _hub.Settings.Birthday.Name.Length==0 && MessageBox.Show(L.T("نام ذخیره‌شده روی این دستگاه بازیابی شود؟", "Restore the saved display name on this device?"),Title,MessageBoxButton.YesNo)==MessageBoxResult.Yes)
        { _hub.Settings.Birthday.Name=n; _hub.Store.Save(); }
        if (_approved.History)
        {
            var summaries=PortableHistory.Parse(snapshot.Profile.GetProperty("history"));
            if (summaries.Count>0 && MessageBox.Show(L.T("خلاصه سوابق بازی به تاریخچه اضافه شود؟ داده‌های قبلی حذف نمی‌شوند؛ نمودار و جزئیات حسگر در نسخه ابری وجود ندارند.",
                "Merge game session summaries? Existing records are not removed; charts and sensor details are not in this backup."),Title,MessageBoxButton.YesNo)==MessageBoxResult.Yes)
                _hub.GameLog.ImportPortableSummaries(summaries);
        }
        _status.Text = L.T("نسخه پشتیبان دریافت شد؛ فقط موارد تأییدشده ادغام شدند. اعتبار و خریدهای محلی تغییر نکردند.", "Backup downloaded; only confirmed fields were merged. Local wallet and purchases remained unchanged.");
    }
    private PortableSession WalletSession()
    {
        if(!_approved.Wallet||Selection()!=_approved)throw new InvalidOperationException("Wallet consent not saved");
        return _session??throw new InvalidOperationException("No verified session");
    }
    private void ClearWalletView()
    {
        _wallet=null;_look=null;_products.ItemsSource=null;_walletText.Text="";
        _lookPanel.Children.Clear();_lookSlots.Clear();_lookPreview.Content=null;
    }
    private static string ItemName(string id)
    {
        if(BoofiCatalog.Find(id) is { } part)return part.Name;
        if(id.StartsWith(PremiumTheme.Prefix,StringComparison.Ordinal)&&PremiumTheme.Find(id[PremiumTheme.Prefix.Length..]) is { } theme)return theme.Name;
        return id;
    }
    private async Task ReadWallet()
    {
        var session=WalletSession();BoofiOutfit.ClearVerifiedAccount();ClearWalletView();
        _wallet=await _client!.Wallet(session,_stop.Token);
        _products.ItemsSource=null;
        if(_wallet.Wallet is not { } w)
        { _walletText.Text=L.T("کیف پول سروری آماده نیست؛ هیچ اعتبار محلی منتقل نمی‌شود.","Server wallet is not available. No local credit is transferred.");return; }
        _walletText.Text=L.T($"موجودی سروری: {Fa.N(w.Balance)} پَر\nدارایی‌های سروری: {string.Join(", ",w.Owned.Select(ItemName))}",
            $"Server balance: {w.Balance} feathers\nServer-owned items: {string.Join(", ",w.Owned.Select(ItemName))}");
        _products.ItemsSource=_wallet.Catalog!.Where(p=>!w.Owned.Contains(p.Item)).Select(p=>new ProductRow(p,$"{ItemName(p.Item)} · {p.Price}")).ToArray();
        _look=await _client.ReadLook(session,w,_stop.Token);
        BuildLook(w,_look.Look);
    }
    private void BuildLook(PortableWallet wallet,PortableLook look)
    {
        _lookPanel.Children.Clear();_lookSlots.Clear();
        _lookPanel.Children.Add(new TextBlock{Text=L.T("ظاهر سروری (پیش‌نمایش؛ لباس و تم محلی تغییر نمی‌کنند)", "Server look preview; local outfit and theme are unchanged"),TextWrapping=TextWrapping.Wrap});
        foreach(var slot in BoofiCatalog.Slots.Append("theme"))
        {
            var choices=new List<LookChoice>{new(null,L.T("پیش‌فرض / بدون آیتم","Default / none"))};
            choices.AddRange(wallet.Owned.Where(id=>slot=="theme"?id.StartsWith(PremiumTheme.Prefix,StringComparison.Ordinal)&&PremiumTheme.Find(id[PremiumTheme.Prefix.Length..]) is not null:BoofiCatalog.Find(id)?.Slot==slot)
                .Select(id=>new LookChoice(id,ItemName(id))));
            var box=new ComboBox{ItemsSource=choices,DisplayMemberPath="Label",Margin=new Thickness(0,3,0,0)};
            var chosen=slot=="theme"?look.Theme:look.Worn.GetValueOrDefault(slot);
            box.SelectedItem=choices.FirstOrDefault(c=>c.Id==chosen)??choices[0];
            _lookSlots[slot]=box;
            _lookPanel.Children.Add(new TextBlock{Text=slot=="theme"?L.T("تم","Theme"):BoofiCatalog.SlotName(slot)});
            _lookPanel.Children.Add(box);
            box.SelectionChanged+=(_,_)=>PreviewLook();
        }
        PreviewLook();
    }
    private PortableLook ChosenLook()
    {
        var worn=_lookSlots.Where(x=>x.Key!="theme"&&x.Value.SelectedItem is LookChoice{Id:not null})
            .ToDictionary(x=>x.Key,x=>((LookChoice)x.Value.SelectedItem).Id!,StringComparer.Ordinal);
        return new(worn,(_lookSlots.GetValueOrDefault("theme")?.SelectedItem as LookChoice)?.Id);
    }
    private void PreviewLook()
    {
        var look=ChosenLook();
        var preview=new StackPanel{Orientation=Orientation.Horizontal};
        preview.Children.Add(Shabpa.Pages.BoofiArt.Make(look.Worn,BoofiCatalog.Whole,144));
        if(look.Theme is { } id&&PremiumTheme.Find(id[PremiumTheme.Prefix.Length..]) is { } theme&&Shabpa.Kit.ThemeScene.Thumb(theme.Key) is { } art)
            preview.Children.Add(new Image{Source=art,Width=180,Height=108,Stretch=System.Windows.Media.Stretch.Uniform});
        _lookPreview.Content=preview;
    }
    private async Task SaveLook()
    {
        var session=WalletSession();
        if(_wallet?.Wallet is not { } wallet||_look is null)throw new InvalidOperationException("Read account first");
        _look=await _client!.SaveLook(session,wallet,_look.Rev,Guid.NewGuid().ToString("N"),ChosenLook(),_stop.Token);
        _status.Text=L.T("ظاهر تأییدشده حساب ذخیره شد؛ داده محلی تغییر نکرد.","Verified account look saved; local outfit unchanged.");
    }
    private async Task WearAccountLook()
    {
        var session=WalletSession();
        BoofiOutfit.ClearVerifiedAccount();
        // Revalidate fresh server ownership immediately before showing account clothing.
        var wallet=await _client!.Wallet(session,_stop.Token);
        if(wallet.Wallet is not { } w)throw new InvalidOperationException("Wallet unavailable");
        var look=await _client.ReadLook(session,w,_stop.Token);
        if(!BoofiOutfit.UseVerifiedAccount(w,look))throw new InvalidDataException("Cannot show unverified appearance");
        _status.Text=L.T("لباس سروری فقط در نشست فعلی پوشیده شد؛ لباس و مالکیت محلی محفوظ‌اند.",
            "Server outfit is worn for this session only; local outfit and ownership remain intact.");
    }
    private Task ReturnLocalLook()
    {
        BoofiOutfit.ClearVerifiedAccount();
        return Task.CompletedTask;
    }
    private async Task BuyWallet()
    {
        var session=WalletSession();
        var pending=_purchaseJournal.Read();
        if(pending is null)
        {
            if(_wallet?.Wallet is not { } w||_products.SelectedItem is not ProductRow row)throw new InvalidOperationException("Select a server item first");
            if(MessageBox.Show(L.T($"خرید {row.Product.Item} با {Fa.N(row.Product.Price)} پر از کیف پول سروری؟",
                $"Buy {row.Product.Item} for {row.Product.Price} server feathers?"),Title,MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
            pending=_purchaseJournal.Create(_client!.Origin,session.AccountId,w,row.Product);
        }
        else if(MessageBox.Show(L.T("فقط همان خرید قبلی دوباره بررسی شود؟ هزینه تکراری نباید ثبت شود.","Retry only the same pending purchase? It must not charge twice."),Title,MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
        var result=await _client!.Buy(session,pending,_stop.Token);
        _purchaseJournal.Complete(pending);
        ClearWalletView();
        _walletText.Text=L.T($"خرید سروری تأیید شد؛ موجودی {Fa.N(result.Wallet!.Balance)} پَر. دارایی محلی بدون تغییر.",$"Server purchase confirmed; balance {result.Wallet!.Balance}. Local ownership unchanged.");
    }
    private async Task Relogin()
    {
        if(MessageBox.Show(L.T("ورود مجدد با همان حساب؟ درخواست‌های خرید و پشتیبان در انتظار حفظ می‌شوند.","Reauthenticate with the same account? Pending backup and purchase requests will be preserved."),Title,MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
        BoofiOutfit.ClearVerifiedAccount();
        _automatic.IsChecked=false;_walletConsent.IsChecked=false;
        _progress.IsChecked=_name.IsChecked=_archive.IsChecked=_history.IsChecked=false;
        _approved=new(false,false,false,false);
        if(_session is not null)
        {
            SaveSession();
            try{await _client!.Logout(_session,_stop.Token);}catch(System.Net.Http.HttpRequestException){/* expiry/offline: old token may remain until expiry */}
        }
        _hub.PortableBackground?.Disable();
        if(File.Exists(_sessionFile))File.Delete(_sessionFile);
        _session=null;ClearWalletView();
        await Login();
    }
    private async Task DeleteBackup()
    {
        var session=_session??throw new InvalidOperationException();
        var rev=await _client!.ProfileRevision(session,_stop.Token);
        if(MessageBox.Show(L.T("تمام نسخه‌های پشتیبان ابری این حساب حذف و همه نشست‌ها بسته شوند؟ کیف پول و داده‌های محلی حذف نمی‌شوند.",
            "Delete all cloud profile copies and revoke every session? The server wallet and local data are not deleted."),Title,MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
        // Stop future local automatic writes before deletion; preserve unacknowledged local backup separately.
        BoofiOutfit.ClearVerifiedAccount();
        _hub.PortableBackground?.Disable();_automatic.IsChecked=false;
        _approved=new(false,false,false,false);SaveSession();
        if(File.Exists(_pendingFile))File.Move(_pendingFile,_pendingFile+".deleted-backup-"+Guid.NewGuid().ToString("N"));
        await _client.DeleteProfile(session,rev,_stop.Token);
        File.Delete(_sessionFile);_session=null;ClearWalletView();
        _progress.IsChecked=_name.IsChecked=_archive.IsChecked=_history.IsChecked=_walletConsent.IsChecked=false;
        _status.Text=L.T("پشتیبان ابری حذف شد؛ کیف پول و داده‌های محلی حفظ شدند.","Cloud backup deleted; wallet and local data retained.");
    }
    private async Task SignOut()
    {
        BoofiOutfit.ClearVerifiedAccount();
        _automatic.IsChecked = false;
        _approved = new(false, false, false, false);
        _progress.IsChecked = _name.IsChecked = _archive.IsChecked = _history.IsChecked = _walletConsent.IsChecked = false;
        ClearWalletView();
        if (_session is null) { _hub.PortableBackground?.Disable(); return; }
        SaveSession();
        _hub.PortableBackground?.Disable();
        await _client!.Logout(_session, _stop.Token);
        File.Delete(_sessionFile); _session = null;
        _status.Text = L.T("خروج انجام شد؛ نسخه‌های قبلی حفظ شدند.", "Signed out; previous backups were retained.");
    }
}
