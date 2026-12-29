using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using Shabpa.Core;
using Shabpa.Kit;

namespace Shabpa.Pages;

public sealed class DiskDiagnosticsPage : PageBase
{
    private readonly Button _watch = ListUi.Btn(null, L.T("شروع پایش زنده", "Start live monitoring"), "BtnPrimary");
    private readonly Button _stop = ListUi.Btn(null, L.T("توقف", "Stop"));
    private readonly Button _scan = ListUi.Btn(null, L.T("بررسی کش شیدر", "Scan shader caches"), "BtnPrimary");
    private readonly Button _scanStop = ListUi.Btn(null, L.T("لغو اسکن", "Cancel scan"));
    private readonly TextBlock _status = DiagnosticUi.Text("", "Label");
    private readonly TextBlock _cacheStatus = DiagnosticUi.Text("", "Label");
    private readonly StackPanel _writes = new();
    private readonly StackPanel _caches = new();
    private CancellationTokenSource? _job, _scanJob;
    private readonly TextBlock _rate = MetricValue(), _total = MetricValue(), _count = MetricValue(), _lost = MetricValue();
    private readonly TextBlock _writeNote = DiagnosticUi.Text("", "Body");
    private readonly TextBlock _other = DiagnosticUi.Text("", "Tip");
    private readonly WriteRowView[] _rows = new WriteRowView[20];
    private DispatcherTimer? _uiTimer;
    private bool _watchUnloaded;
    public override string PageTitle => L.T("پایش دیسک و شیدر", "Disk and shader diagnostics");
    public override string PageSubtitle => L.T("نوشتن فیزیکی دیسک و اندازه کش را جداگانه اندازه بگیر.", "Measure physical disk writes and cache size separately.");

    public DiskDiagnosticsPage()
    {
        var root = new StackPanel();
        var hero = DiagnosticUi.Section(root, L.T("اندازه‌گیری نوشتن دیسک", "Measure disk writes"),
            L.T("پایش زنده ETW به تفکیک دیسک، پردازش و آخرین فایل شناسایی‌شده، با به‌روزرسانی هر ثانیه. با توقف، خروج از تب یا پس از ۱۵ دقیقه متوقف می‌شود. نوشتن System ممکن است از کش ویندوز باشد.",
            "Live ETW by disk, process and last identified file, updated once a second. Stops manually, on leaving this tab or after 15 minutes. System can include Windows cache writes."));
        var actions = DiagnosticUi.Actions(_watch, _stop);
        _watch.IsEnabled = Elevation.IsElevated;
        _stop.IsEnabled = false;
        if (!Elevation.IsElevated) actions.Children.Add(ListUi.Btn(null, L.T("باز کردن با دسترسی مدیر", "Open as administrator"), "Btn", () =>
        {
            if (Ask(L.T("اجرای مجدد؟", "Restart?"), L.T("شب‌پا بسته و با دسترسی مدیر باز می‌شود.", "Shabpa closes and restarts as administrator.")))
                (Application.Current as App)?.Restart(elevated: true, "files:activity");
        }));
        hero.Children.Add(actions); hero.Children.Add(_status);
        DiagnosticUi.SetState(_status, Elevation.IsElevated ? L.T("آماده پایش", "Ready to capture") : L.T("برای ثبت ETW دسترسی مدیر لازم است.", "ETW capture requires administrator rights."),
            Elevation.IsElevated ? "HueB" : "HueC");
        root.Children.Add(_writes); BuildWrites(); ResetWrites();
        root.Children.Add(new DiskHealthPanel { Margin = new Thickness(0, 12, 0, 0) });

        var cache = DiagnosticUi.Section(root, L.T("فضای کش شیدر", "Shader cache space"),
            L.T("اندازه پوشه‌های شناخته‌شده DirectX، AMD و NVIDIA. اسکن فقط برای خواندن است و هیچ فایلی را پاک نمی‌کند.",
                "Size of known DirectX, AMD and NVIDIA folders. Scan is read-only and deletes nothing."));
        _scanStop.IsEnabled = false;
        cache.Children.Add(DiagnosticUi.Actions(_scan, _scanStop));
        cache.Children.Add(_cacheStatus); cache.Children.Add(_caches);
        DiagnosticUi.Note(cache, L.T("پاک کردن کش می‌تواند باعث ساخت دوباره شیدرها و لگ موقت بازی شود.", "Clearing caches may rebuild shaders and cause temporary game stutter."), "Tip", "HueC");
        cache.Children.Add(DiagnosticUi.Actions(ListUi.Btn(null, L.T("رفتن به پاک‌سازی انتخابی", "Open selective clean-up"), "Btn", () =>
        {
            if (Ask(L.T("باز کردن پاک‌سازی؟", "Open clean-up?"), L.T("فقط صفحه پاک‌سازی باز می‌شود؛ هیچ فایلی حذف نمی‌شود.", "Only the clean-up page opens; no file is deleted.")))
                Hub.RequestPage("files:cleanup");
        })));
        DiagnosticUi.SetState(_cacheStatus, L.T("هنوز اسکن نشده", "Not scanned"));
        _watch.Click += async (_, _) => await Watch();
        _stop.Click += (_, _) =>
        {
            _stop.IsEnabled = false;
            DiagnosticUi.SetState(_status, L.T("در حال توقف…", "Stopping…"));
            _job?.Cancel();
        };
        _scan.Click += async (_, _) => await Scan();
        _scanStop.Click += (_, _) => _scanJob?.Cancel();
        Unloaded += (_, _) =>
        {
            _watchUnloaded = true;
            _uiTimer?.Stop();
            _job?.Cancel(); _scanJob?.Cancel();
            ResetWrites(); // Never retain captured file paths in a detached page.
        };
        Content = root;
    }

    private static TextBlock MetricValue() => DiagnosticUi.Text("—", "H2", "Muted");

    private void BuildWrites()
    {
        var metrics = new UniformGrid { Columns = 4, Margin = new Thickness(0, 10, 0, 0) };
        AddMetric(L.T("سرعت نوشتن", "Write rate"), _rate, L.T("آخرین نمونه", "Latest sample"));
        AddMetric(L.T("مجموع نوشتن", "Recorded writes"), _total, L.T("از شروع پایش", "Since start"));
        AddMetric(L.T("ردیف پردازش/دیسک", "Process / disk rows"), _count, L.T("تا ۲۰ ردیف", "Up to 20 rows"));
        AddMetric(L.T("رویداد از دست رفته", "Lost events"), _lost, L.T("کیفیت ثبت", "Capture quality"));
        _writes.Children.Add(metrics);
        var body = DiagnosticUi.Section(_writes, L.T("پردازش‌ها بر اساس سرعت نوشتن", "Processes by current write rate"),
            L.T("نام فایل فقط اگر خود ETW آن را به نوشتن مرتبط کرده باشد؛ مسیرها ذخیره نمی‌شوند.",
                "File names appear only when ETW correlates them to a write; paths are not saved."));
        _writeNote.Margin = new Thickness(0, 8, 0, 0);
        body.Children.Add(_writeNote);
        for (int i = 0; i < _rows.Length; i++)
        {
            _rows[i] = new WriteRowView(i == 0);
            body.Children.Add(_rows[i].Root);
        }
        _other.Margin = new Thickness(0, 8, 0, 0);
        body.Children.Add(_other);
        DiagnosticUi.Note(body, L.T("این اعداد فقط مربوط به ثبت ETW هستند؛ معادل نوشتن روزانه، فرسودگی SSD یا TBW نیستند.",
            "These figures cover only ETW observations; not daily writes, SSD wear or TBW."), "Tip");

        void AddMetric(string label, TextBlock value, string detail)
        {
            var card = new StackPanel();
            card.Children.Add(DiagnosticUi.Text(label, "Label"));
            value.Margin = new Thickness(0, 4, 0, 3);
            value.FontSize = 22; value.FontWeight = FontWeights.Bold;
            card.Children.Add(value);
            card.Children.Add(DiagnosticUi.Text(detail, "Tip"));
            metrics.Children.Add(DiagnosticUi.Flat(card, new Thickness(3)));
        }
    }

    private void ResetWrites()
    {
        foreach (var metric in new[] { _rate, _total, _count, _lost })
            DiagnosticUi.SetState(metric, "—");
        foreach (var row in _rows) row.Hide();
        _other.Text = "";
        DiagnosticUi.SetState(_writeNote, L.T("پایش را شروع کن تا نوشتن دیسک در لحظه نمایش داده شود.",
            "Start monitoring to see disk writes in real time."));
    }

    private async Task Watch()
    {
        if (_job is not null || _scanJob is not null || !Elevation.IsElevated) return;
        using var job = new CancellationTokenSource();
        _job = job; _watchUnloaded = false;
        _watch.IsEnabled = false; _stop.IsEnabled = true; _scan.IsEnabled = false;
        ResetWrites();
        DiagnosticUi.SetState(_status, L.T("در حال شروع ثبت زنده…", "Starting live capture…"), "Accent");

        var latest = new DiskWriteLatestSample();
        // At most one pending sample, even if the UI is busy. No queued progress callbacks.
        var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
        _uiTimer = timer;
        EventHandler tick = (_, _) =>
        {
            var sample = latest.Take();
            if (!_watchUnloaded && !job.IsCancellationRequested && sample is not null)
            {
                ShowWrites(sample);
                DiagnosticUi.SetState(_status, sample.EventsLost > 0 || sample.Problem is not null
                    ? L.T("پایش زنده؛ بخشی از رویدادها ممکن است ثبت نشده باشند.", "Live capture; some events may be missing.")
                    : L.T("در حال پایش زنده · هر ثانیه", "Live monitoring · every second"),
                    sample.EventsLost > 0 || sample.Problem is not null ? "HueC" : "HueB");
            }
        };
        timer.Tick += tick; timer.Start();
        try
        {
            var result = await DiskDiagnostics.WatchAsync(job.Token, latest.Offer);
            if (_watchUnloaded) return;
            ShowWrites(result);
            bool complete = result.Problem is null && result.EventsLost == 0;
            DiagnosticUi.SetState(_status, result.Problem switch
            {
                "needs-admin" => L.T("برای ثبت ETW دسترسی مدیر لازم است.", "ETW capture requires administrator rights."),
                "capture-in-use" => L.T("پایش دیگری در حال اجراست.", "Another capture is active."),
                _ when !complete => L.T("ثبت کامل نیست؛ مقادیر فقط مشاهده‌شده‌اند.", "Capture incomplete; values are observed only."),
                _ when job.IsCancellationRequested => L.T("پایش متوقف شد؛ مجموع ثبت باقی مانده است.", "Monitoring stopped; totals retained."),
                _ => L.T("سقف ۱۵ دقیقه پایش به پایان رسید.", "15-minute capture limit reached.")
            }, complete ? "HueB" : "HueC");
        }
        catch (OperationCanceledException)
        {
            if (!_watchUnloaded) DiagnosticUi.SetState(_status, L.T("پایش متوقف شد.", "Monitoring stopped."));
        }
        catch
        {
            if (!_watchUnloaded) DiagnosticUi.SetState(_status, L.T("پایش در دسترس نبود.", "Capture unavailable."), "HueC");
        }
        finally
        {
            timer.Stop(); timer.Tick -= tick; _uiTimer = null;
            latest.Take();
            _job = null; _watch.IsEnabled = Elevation.IsElevated; _stop.IsEnabled = false; _scan.IsEnabled = true;
        }
    }

    private static string Rate(double? bytes) => bytes.HasValue && double.IsFinite(bytes.Value) && bytes.Value >= 0
        ? Fa.Bytes((long)Math.Min(bytes.Value, long.MaxValue / 2d)) + L.T("/ثانیه", "/s") : "—";

    private void ShowWrites(DiskWriteResult result)
    {
        bool complete = result.Problem is null && result.EventsLost == 0;
        bool unavailable = result.Problem is not null && result.Rows.Count == 0;
        DiagnosticUi.SetState(_rate, Rate(result.BytesPerSecond), result.BytesPerSecond.HasValue ? "Accent" : "Muted");
        DiagnosticUi.SetState(_total, unavailable ? "—" : Fa.Bytes(result.Bytes), complete ? "Accent" : "HueC");
        DiagnosticUi.SetState(_count, unavailable ? "—" : Fa.Digits(result.Rows.Count.ToString()), "Accent");
        DiagnosticUi.SetState(_lost, unavailable && result.EventsLost == 0 ? "—" : Fa.Digits(result.EventsLost.ToString()), complete ? "HueB" : "HueC");
        DiagnosticUi.SetState(_writeNote, !complete
            ? L.T("ممکن است بعضی نوشتن‌ها ثبت نشده باشند.", "Some writes may not have been recorded.")
            : result.Rows.Count == 0 ? L.T("هنوز هیچ نوشتنی ثبت نشده است.", "No writes recorded yet.") : "",
            complete ? "Muted" : "HueC");
        for (int i = 0; i < _rows.Length; i++)
        {
            if (i < result.Rows.Count) _rows[i].Set(result.Rows[i]);
            else _rows[i].Hide();
        }
        _other.Text = result.UnlistedBytes > 0
            ? L.T("سایر نوشتن‌های ثبت‌شده: ", "Other recorded writes: ") + Fa.Bytes(result.UnlistedBytes) +
              (result.UnlistedBytesPerSecond.HasValue ? ListUi.Sep + Rate(result.UnlistedBytesPerSecond) : "")
            : "";
    }

    /// <summary>Reuse a fixed set of list rows; update the text rather than recreate controls per tick.</summary>
    private sealed class WriteRowView
    {
        internal Grid Root { get; }
        private readonly TextBlock _name, _info, _path, _rate, _bytes;
        internal WriteRowView(bool first)
        {
            var pill = ListUi.Pill("—", "Accent");
            _rate = (TextBlock)pill.Child;
            _bytes = DiagnosticUi.Text("", "Label");
            var trailing = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            trailing.Children.Add(pill); trailing.Children.Add(_bytes);
            Root = ListUi.Item("ecg", "Accent", "—", "—", trailing, first: first);
            var content = Root.Children.OfType<StackPanel>().First(x => Grid.GetColumn(x) == 1);
            _name = (TextBlock)content.Children[0]; _info = (TextBlock)content.Children[1];
            _path = DiagnosticUi.Text("", "Tip");
            _path.FlowDirection = FlowDirection.LeftToRight; _path.TextWrapping = TextWrapping.NoWrap;
            _path.TextTrimming = TextTrimming.CharacterEllipsis;
            _path.HorizontalAlignment = HorizontalAlignment.Stretch;
            ListUi.AddText(Root, _path);
            Hide();
        }

        internal void Set(DiskWriteRow row)
        {
            Root.Visibility = Visibility.Visible;
            _name.Text = row.Process ?? L.T("پردازش ناشناخته", "Unknown process");
            _info.Text = ListUi.Ltr(L.T("دیسک ", "Disk ") + row.Disk + ListUi.Sep + (row.Pid > 0 ? $"PID {row.Pid}" : "PID —") +
                (row.Pid == 4 ? ListUi.Sep + L.T("ممکن است نوشتن کش سیستم باشد", "May include system-cache writes") : ""));
            _rate.Text = Rate(row.BytesPerSecond);
            _bytes.Text = ListUi.Ltr(L.T("مجموع: ", "Total: ") + Fa.Bytes(row.Bytes));
            _path.Text = row.LastPath ?? (row.BytesPerSecond > 0 ?
                L.T("مسیر فایل ثبت نشده است", "File path unavailable") : "");
            _path.FlowDirection = row.LastPath is null ? Ui.Flow : FlowDirection.LeftToRight;
            _path.ToolTip = row.LastPath;
            _path.Visibility = _path.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        internal void Hide()
        {
            Root.Visibility = Visibility.Collapsed;
            _name.Text = ""; _info.Text = ""; _path.Text = ""; _path.ToolTip = null;
            _path.Visibility = Visibility.Collapsed; _rate.Text = ""; _bytes.Text = "";
        }
    }

    private async Task Scan()
    {
        if (_scanJob is not null || _job is not null) return;
        using var job = new CancellationTokenSource();
        _scanJob = job; _scan.IsEnabled = false; _scanStop.IsEnabled = true; _watch.IsEnabled = false;
        _caches.Children.Clear(); DiagnosticUi.SetState(_cacheStatus, L.T("در حال شمارش فایل‌های کش…", "Counting cache files…"), "Accent");
        try
        {
            var rows = await Task.Run(() => ShaderDetails.Scan(job.Token), job.Token);
            job.Token.ThrowIfCancellationRequested();
            bool partial = rows.Any(r => r.Partial);
            DiagnosticUi.SetState(_cacheStatus, L.T("مجموع اندازه مشاهده‌شده: ", "Total observed size: ") + Fa.Bytes(rows.Sum(r => r.Bytes)) +
                (partial ? L.T(" · اسکن ناقص", " · partial scan") : ""), partial ? "HueC" : "HueB");
            var first = true;
            foreach (var row in rows)
            {
                var desc = row.Exists ? (row.Files.ToString() + L.T(" فایل", " files") + (row.Partial ? L.T(" · اسکن ناقص", " · partial scan") : "")) :
                    L.T("پوشه موجود نیست", "Folder not present");
                _caches.Children.Add(ListUi.Item("folder", row.Partial ? "HueC" : "Accent", row.Name, desc,
                    row.Exists ? ListUi.Pill(Fa.Bytes(row.Bytes), row.Partial ? "HueC" : "Accent") : ListUi.PillMuted("—"), first: first, neutral: !row.Exists));
                first = false;
            }
            if (!partial && rows.Any(r => r.Exists)) Hub.Rewards.CompleteBeginnerAction("shaderScanCompleted");
        }
        catch (OperationCanceledException) { DiagnosticUi.SetState(_cacheStatus, L.T("اسکن لغو شد.", "Scan cancelled.")); }
        catch { DiagnosticUi.SetState(_cacheStatus, L.T("اسکن ممکن نبود.", "Scan unavailable."), "HueC"); _caches.Children.Clear(); }
        finally { _scanJob = null; _scan.IsEnabled = true; _scanStop.IsEnabled = false; _watch.IsEnabled = Elevation.IsElevated; }
    }
}
