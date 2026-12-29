using System.Globalization;
using System.Numerics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Shabpa.Core;
using Shabpa.Kit;
using Kind = Shabpa.Core.DiskHealthPresentation.Kind;

namespace Shabpa.Pages;

/// <summary>On-demand physical disk health; separate from ETW write rate and shader cache.</summary>
internal sealed class DiskHealthPanel : StackPanel
{
    private readonly Button _read = ListUi.Btn(null, L.T("خواندن سلامت دیسک‌ها", "Read disk health"), "BtnPrimary");
    private readonly Button _cancel = ListUi.Btn(null, L.T("لغو", "Cancel"));
    private readonly TextBlock _status = DiagnosticUi.Text("", "Label");
    private readonly StackPanel _drives = new();
    private CancellationTokenSource? _job;

    public DiskHealthPanel()
    {
        var panel = DiagnosticUi.Section(this, L.T("سلامت SSD و HDD (SMART)", "SSD & HDD health (SMART)"),
            L.T("مشخصات و داده‌های واقعی سلامت هر دیسک فیزیکی قابل مشاهده توسط ویندوز. این خواندن فقط با درخواست تو انجام می‌شود؛ بدون تعمیر، تست یا نصب درایور. ممکن است دیسکِ خوابیده بیدار شود.",
                "Read real health telemetry for physical disks exposed by Windows, only on request. No repair, self-test or driver installation. Reading can wake a sleeping disk."));
        _cancel.IsEnabled = false;
        panel.Children.Add(DiagnosticUi.Actions(_read, _cancel));
        panel.Children.Add(_status); panel.Children.Add(_drives);
        DiagnosticUi.Note(panel, L.T("درصد باقی‌مانده فقط عمر تخمینی نوشتن گزارش‌شده توسط SSD است، نه تضمین سلامت یا زمان خرابی. داده‌هایی که سازنده یا درایور ارائه نکرده نمایش داده نمی‌شوند. شمارنده‌های NVMe ممکن است مربوط به کل کنترلر باشند؛ مقادیر زنده ETW جدا هستند.",
            "Remaining endurance is the SSD's reported estimate, not guaranteed health or time to failure. Missing or unsupported measurements are hidden. NVMe lifetime counters may be controller-wide; live ETW is separate."));
        DiagnosticUi.SetState(_status, L.T("هنوز اطلاعات SMART خوانده نشده.", "SMART not read yet."));
        _read.Click += async (_, _) => await Read();
        _cancel.Click += (_, _) => { _cancel.IsEnabled = false; _job?.Cancel(); };
        Unloaded += (_, _) => { _job?.Cancel(); _drives.Children.Clear(); };
    }

    private async Task Read()
    {
        if (_job is not null) return;
        using var job = new CancellationTokenSource();
        _job = job; _read.IsEnabled = false; _cancel.IsEnabled = true;
        _drives.Children.Clear();
        DiagnosticUi.SetState(_status, L.T("در حال خواندن اطلاعات دیسک‌ها…", "Reading disk telemetry…"), "Accent");
        try
        {
            var result = await DiskHealthService.ReadAsync(job.Token);
            if (job.IsCancellationRequested || !IsLoaded) return;
            foreach (var drive in result.Drives) AddDrive(drive);
            var time = ListUi.Sep + result.CheckedAt.ToLocalTime().ToString("HH:mm:ss");
            DiagnosticUi.SetState(_status, result.Problem switch
            {
                "busy" => L.T("درخواست قبلی هنوز در حال پایان است. چند لحظه دیگر امتحان کن.", "Previous request is still finishing. Try again shortly."),
                "timeout" => L.T("پاسخ درایور در مهلت تعیین‌شده نرسید. داده‌ای تخمین زده نشد.", "Driver did not answer before the timeout. No values were estimated."),
                "no-devices" => L.T("دیسک فیزیکی قابل مشاهده پیدا نشد.", "No visible physical disks found."),
                null => L.T("آخرین خواندن ", "Last read ") + Fa.N(result.Drives.Count) + L.T(" دیسک", " disks") + time,
                _ => L.T("بخشی از اطلاعات در دسترس نبود.", "Some telemetry was unavailable.") + time,
            }, result.Problem is null ? "HueB" : "HueC");
        }
        catch (OperationCanceledException) { if (IsLoaded) DiagnosticUi.SetState(_status, L.T("خواندن لغو شد.", "Reading cancelled.")); }
        catch { if (IsLoaded) DiagnosticUi.SetState(_status, L.T("خواندن سلامت در دسترس نبود.", "Health reading unavailable."), "HueC"); }
        finally { _job = null; _read.IsEnabled = true; _cancel.IsEnabled = false; }
    }

    private void AddDrive(DiskHealthReading d)
    {
        var body = new StackPanel();
        var header = DiagnosticUi.Text(d.Model, "H2");
        header.FlowDirection = FlowDirection.LeftToRight; header.HorizontalAlignment = HorizontalAlignment.Left;
        body.Children.Add(header);
        var type = d.Medium switch { DiskMedium.Nvme => "NVMe SSD", DiskMedium.Ssd => "SSD", DiskMedium.Hdd => "HDD", _ => "" };
        var subtitle = L.T("دیسک فیزیکی ", "Physical disk ") + Fa.N(d.Number) + (type.Length > 0 ? ListUi.Sep + type : "") + (d.Bus.Length > 0 && type != "NVMe SSD" ? ListUi.Sep + d.Bus : "") + (d.CapacityBytes is { } cap ? ListUi.Sep + Bytes(cap) : "");
        body.Children.Add(DiagnosticUi.Text(ListUi.Ltr(subtitle), "Label"));
        if (d.IdentityChanged)
        {
            DiagnosticUi.Note(body, L.T("هویت دیسک هنگام خواندن تغییر کرد؛ دوباره بررسی کن.", "Disk identity changed during the query; refresh to read it again."), "Body", "HueC");
            _drives.Children.Add(DiagnosticUi.Flat(body, new Thickness(0, 10, 0, 0))); return;
        }
        // Lifetime media errors concern data integrity even when the current SMART warning bits
        // are clear or the drive reports plenty of remaining endurance.
        if (DiskHealthPresentation.MediaErrorWarning(d))
        {
            DiagnosticUi.Note(body, L.T(
                "هشدار مهم: دیسک خطای اصلاح‌نشدهٔ یکپارچگی داده ثبت کرده است. اول از فایل‌های مهم روی دیسک دیگری پشتیبان بگیر.",
                "Important: this drive reports unrecovered data integrity errors. Back up important files to another drive first."), "H2", "HueC");
            DiagnosticUi.Note(body, L.T(
                "تعداد خطاها از طول عمر کنترلر است، نه تعداد فایل خراب. درصد عمر باقی‌مانده هم تضمین سلامت نیست. پس از پشتیبان‌گیری عدد را دوباره بررسی کن؛ اگر افزایش یافت یا خطای خواندن دیدی، برای بررسی تخصصی و تعویض دیسک اقدام کن.",
                "This lifetime controller count is not a count of damaged files. Remaining endurance does not guarantee health. After backing up, check again; if the count rises or read errors appear, seek drive diagnostics and consider replacement."), "Body", "HueC");
        }
        else if (DiskHealthPresentation.OtherDataErrorWarning(d))
        {
            DiagnosticUi.Note(body, L.T("دیسک خطا یا جابه‌جایی سکتور گزارش کرده؛ ابتدا از داده‌های مهم روی دیسک دیگری پشتیبان بگیر و روند شمارنده‌ها را بررسی کن.",
                "The drive reports data errors or sector remapping. Back up important data to another drive first and monitor these counters."), "Body", "HueC");
        }
        bool warning = d.NvmeWarningFlags is > 0 || d.PredictFailure == true || d.WindowsHealthStatus is 1 or 2;
        if (d.NvmeWarningFlags is { } flags)
        {
            DiagnosticUi.Note(body, flags == 0
                ? L.T("SMART: هشدار بحرانیِ فعلی گزارش نشده", "SMART: no current critical warning reported")
                : L.T("SMART: هشدار بحرانی ", "SMART: critical warning ") + $"0x{flags:X2}", "Body", warning ? "HueC" : "Muted");
            if (flags != 0)
            {
                var reasons = new List<string>();
                if ((flags & 1) != 0) reasons.Add(L.T("ظرفیت ذخیره رزرو کمتر از حد مجاز", "spare capacity below threshold"));
                if ((flags & 2) != 0) reasons.Add(L.T("دما خارج از محدوده مجاز", "temperature outside allowed range"));
                if ((flags & 4) != 0) reasons.Add(L.T("افت قابلیت اطمینان دستگاه", "device reliability degraded"));
                if ((flags & 8) != 0) reasons.Add(L.T("دستگاه در حالت فقط خواندنی", "media in read-only mode"));
                if ((flags & 16) != 0) reasons.Add(L.T("خرابی پشتیبان حافظه فرّار", "volatile-memory backup failure"));
                if ((flags & 0xE0) != 0) reasons.Add(L.T("هشدار دیگری از کنترلر؛ معنی دقیق مشخص نیست", "another controller warning; exact meaning unavailable"));
                DiagnosticUi.Note(body, string.Join(ListUi.Sep, reasons), "Body", "HueC");
                if (!DiskHealthPresentation.MediaErrorWarning(d) && !DiskHealthPresentation.OtherDataErrorWarning(d))
                    DiagnosticUi.Note(body, L.T("ابتدا از داده‌های مهم پشتیبان بگیر و هشدار را با ابزار سازنده بررسی کن.", "Back up important data first; consult the drive vendor's diagnostics."), "Body", "HueC");
            }
        }
        else if (d.PredictFailure is { } predicted)
            DiagnosticUi.Note(body, predicted ? L.T("SMART: پیش‌بینی خرابی", "SMART: failure predicted")
                : L.T("SMART: پیش‌بینی خرابی گزارش نشده", "SMART: no failure predicted"), "Body", warning ? "HueC" : "Muted");
        if (d.WindowsHealthStatus is 0 or 1 or 2)
            DiagnosticUi.Note(body, L.T("وضعیت گزارش‌شده توسط ویندوز: ", "Windows-reported status: ") + (d.WindowsHealthStatus switch { 0 => L.T("سالم", "Healthy"), 1 => L.T("هشدار", "Warning"), _ => L.T("ناسالم", "Unhealthy") }), "Tip", warning ? "HueC" : "Muted");

        var grid = new UniformGrid { Columns = 3, Margin = new Thickness(0, 7, 0, 0) };
        foreach (var metric in DiskHealthPresentation.Metrics(d))
        {
            var (label, value, help) = Describe(metric);
            var item = new StackPanel(); item.Children.Add(DiagnosticUi.Text(label, "Label"));
            var text = DiagnosticUi.Text(value, "H2", metric.Caution ? "HueC" : "Accent"); text.FontSize = 18; text.Margin = new Thickness(0, 4, 0, 0); item.Children.Add(text);
            if (help is not null) DiagnosticUi.Note(item, help, "Tip");
            grid.Children.Add(DiagnosticUi.Flat(item, new Thickness(3)));
        }
        if (grid.Children.Count > 0) body.Children.Add(grid);
        var sources = new List<string>();
        if (d.NativeNvme) sources.Add("NVMe SMART log");
        if (d.NativePrediction) sources.Add("SMART failure prediction");
        if (d.WindowsReliability) sources.Add("Windows Storage Reliability");
        DiagnosticUi.Note(body, sources.Count == 0 ? L.T("سنسور معتبری توسط درایور ارائه نشد.", "Driver did not expose valid health telemetry.") : L.T("منبع: ", "Source: ") + string.Join(ListUi.Sep, sources));
        _drives.Children.Add(DiagnosticUi.Flat(body, new Thickness(0, 10, 0, 0)));
    }

    private static (string Label, string Value, string? Help) Describe(DiskHealthPresentation.Metric m)
    {
        string count = Fa.Digits(m.Value.ToString("N0", CultureInfo.InvariantCulture));
        string percent = count + "%";
        return m.Id switch
        {
            Kind.Temperature => (L.T("دمای دیسک", "Drive temperature"), count + " °C", null),
            Kind.Endurance => (L.T("عمر تخمینی باقی‌مانده SSD", "SSD remaining endurance"), percent, null),
            Kind.Wear => (L.T("فرسودگی گزارش‌شده", "Reported wear"), percent, null),
            Kind.Hours => (L.T("ساعت کارکرد", "Power-on hours"), count, null),
            Kind.Reads => (L.T("خواندن میزبان (کل عمر)", "Lifetime host reads"), Bytes(m.Value), null),
            Kind.Writes => (L.T("نوشتن میزبان (کل عمر)", "Lifetime host writes"), Bytes(m.Value), null),
            Kind.Spare => (L.T("ظرفیت ذخیره رزرو NVMe", "NVMe available spare"), percent, null),
            Kind.Cycles => (L.T("روشن شدن دستگاه", "Power cycles"), count, null),
            Kind.UnsafeShutdowns => (L.T("خاموشی ناایمن NVMe", "NVMe unsafe shutdowns"), count,
                L.T("قطع برق بدون اعلام خاموشی به کنترلر؛ لزوماً خرابی نیست.", "Power lost without a shutdown notification; not necessarily drive failure.")),
            Kind.MediaErrors => (L.T("خطای رسانه و یکپارچگی داده NVMe", "NVMe media & data integrity errors"), count,
                L.T("خطاهای اصلاح‌نشده مانند خطای تصحیح داده یا چک‌سام؛ علت دقیق یا فایل آسیب‌دیده از این عدد معلوم نیست.", "Unrecovered data errors, e.g. uncorrectable ECC or checksum failure. The count does not identify the exact cause or affected file.")),
            Kind.ErrorLogEntries => (L.T("تعداد ثبت خطای NVMe (کل عمر)", "Lifetime NVMe error log entries"), count,
                L.T("همه ثبت‌های دفتر خطا، نه فقط خرابی رسانه؛ شامل خطاهای فرمان نیز می‌شود. جزئیات هر رخداد از این شمارنده معلوم نیست.", "All error-log entries, not just media failures; may include command errors. This count cannot identify individual events.")),
            Kind.ReadErrors => (L.T("خطای خواندن اصلاح‌نشده (ویندوز)", "Uncorrected read errors (Windows)"), count,
                L.T("خواندن‌هایی که دستگاه نتوانسته خطایشان را اصلاح کند.", "Read errors the storage device could not correct.")),
            Kind.WriteErrors => (L.T("خطای نوشتن اصلاح‌نشده (ویندوز)", "Uncorrected write errors (Windows)"), count,
                L.T("خطاهایی که هنگام نوشتن داده اصلاح نشده‌اند.", "Write errors the storage device could not correct.")),
            Kind.Reallocated => (L.T("جابجایی سکتور SMART 05 (خام)", "Reallocated SMART 05 (raw)"), count,
                L.T("معمولاً سکتورهای معیوب منتقل‌شده به بخش رزرو؛ قالب مقدار خام وابسته به سازنده است.", "Typically bad sectors remapped to spare space; raw format depends on the vendor.")),
            Kind.Pending => (L.T("سکتور در انتظار SMART C5 (خام)", "Pending SMART C5 (raw)"), count,
                L.T("معمولاً سکتورهای مشکوک در انتظار بررسی یا جابه‌جایی؛ قالب خام وابسته به سازنده است.", "Typically suspect sectors awaiting resolution or remapping; raw format depends on the vendor.")),
            Kind.Uncorrectable => (L.T("اصلاح‌ناپذیر SMART C6 (خام)", "Uncorrectable SMART C6 (raw)"), count,
                L.T("معمولاً سکتورهایی که خطایشان قابل اصلاح نبوده؛ قالب خام وابسته به سازنده است.", "Typically sectors with unrecoverable errors; raw format depends on the vendor.")),
            _ => throw new ArgumentOutOfRangeException(nameof(m)),
        };
    }

    private static string Bytes(ulong n) => Bytes(new BigInteger(n));
    private static string Bytes(BigInteger? value)
    {
        if (value is not { } bytes) return "—";
        // Decimal units consistent with storage vendor capacities, avoiding 128-bit overflow.
        double v = (double)bytes;
        var unit = v >= 1e15 ? (1e15, "PB") : v >= 1e12 ? (1e12, "TB") : v >= 1e9 ? (1e9, "GB") : v >= 1e6 ? (1e6, "MB") : v >= 1e3 ? (1e3, "KB") : (1d, "B");
        return Fa.Digits((v / unit.Item1).ToString("0.##", CultureInfo.InvariantCulture)) + " " + unit.Item2;
    }
}
