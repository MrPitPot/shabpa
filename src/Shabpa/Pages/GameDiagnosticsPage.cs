using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Shabpa.Core;
using Shabpa.Kit;

namespace Shabpa.Pages;

public sealed class GameDiagnosticsPage : PageBase
{
    private readonly Button _start = ListUi.Btn(null, L.T("ثبت ۶۰ ثانیه‌ای بازی", "Capture 60 seconds"), "BtnPrimary");
    private readonly Button _cancel = ListUi.Btn(null, L.T("لغو", "Cancel"));
    private readonly TextBlock _status = DiagnosticUi.Text("", "Label");
    private readonly StackPanel _results = new();
    private CancellationTokenSource? _job;
    public override string PageTitle => L.T("عیب‌یاب بازی", "Game diagnostics");
    public override string PageSubtitle => L.T("نوسان فریم و شواهد هم‌زمان را بررسی کن.", "Investigate frame pacing and nearby evidence.");

    public GameDiagnosticsPage()
    {
        var root = new StackPanel();
        var hero = DiagnosticUi.Section(root, L.T("ثبت نوسان فریم", "Capture frame pacing"),
            L.T("بازی را باز کن، ثبت را شروع کن و با Alt+Tab به بازی برگرد. پس از یک دقیقه گزارش را ببین. شب‌پا از داده‌های موجود ETW استفاده می‌کند و چیزی به بازی تزریق نمی‌کند.",
                "Open the game, start capture, then Alt+Tab back. Return after one minute. Shabpa uses existing ETW evidence and injects nothing into the game."));
        _start.IsEnabled = Elevation.IsElevated;
        _cancel.IsEnabled = false;
        var actions = DiagnosticUi.Actions(_start, _cancel);
        if (!Elevation.IsElevated)
            actions.Children.Add(ListUi.Btn(null, L.T("باز کردن با دسترسی مدیر", "Open as administrator"), "Btn", () =>
            {
                if (Ask(L.T("اجرای مجدد؟", "Restart?"), L.T("شب‌پا بسته و با دسترسی مدیر باز می‌شود.", "Shabpa closes and restarts as administrator.")))
                    (Application.Current as App)?.Restart(elevated: true, "health:diagnostics");
            }));
        hero.Children.Add(actions);
        hero.Children.Add(_status);
        DiagnosticUi.SetState(_status, Elevation.IsElevated ? L.T("آماده ثبت", "Ready to capture") : L.T("برای خواندن FPS دسترسی مدیر لازم است.", "FPS capture requires administrator rights."),
            Elevation.IsElevated ? "HueB" : "HueC");
        root.Children.Add(_results);
        _start.Click += async (_, _) => await Capture();
        _cancel.Click += (_, _) => _job?.Cancel();
        Unloaded += (_, _) => _job?.Cancel();
        Reset();
        Content = root;
    }

    private void Reset()
    {
        _results.Children.Clear();
        _results.Children.Add(DiagnosticUi.Metrics(
            (L.T("میانه زمان فریم", "Median frame time"), "—", L.T("پنجره‌های معتبر", "Valid windows"), "Muted"),
            (L.T("پنجره کند", "Slow windows"), "—", L.T("نه تعداد لگ مستقل", "Not individual stutters"), "Muted"),
            (L.T("پنجره معتبر", "Valid windows"), "—", L.T("حداقل ۸ نمونه", "At least 8 samples"), "Muted")));
        var blank = DiagnosticUi.Section(_results, L.T("نمودار و شواهد", "Timeline and evidence"));
        DiagnosticUi.Note(blank, L.T("با پایان ثبت، نمودار زمان میانگین فریم و شواهد نزدیک هر پنجره کند نمایش داده می‌شود. هیچ تشخیصی علت قطعی لگ را تعیین نمی‌کند.",
            "After capture, view average frame time windows and nearby evidence for slow windows. No result determines a definitive cause of stutter."), "Body");
    }

    private async Task Capture()
    {
        if (_job is not null) return;
        using var job = new CancellationTokenSource();
        _job = job; _start.IsEnabled = false; _cancel.IsEnabled = true; Reset();
        DiagnosticUi.SetState(_status, L.T("در حال ثبت؛ ۶۰ ثانیه در بازی بمان.", "Recording; stay in the game for 60 seconds."), "Accent");
        try
        {
            var r = await Task.Run(() => GameDiagnostics.Capture(Hub.Telemetry, job.Token), job.Token);
            job.Token.ThrowIfCancellationRequested();
            Show(r);
            DiagnosticUi.SetState(_status, r.MedianFrameMs.HasValue ? L.T("ثبت تمام شد.", "Capture complete.") :
                L.T("داده معتبر کافی نبود.", "Not enough valid data."), r.MedianFrameMs.HasValue ? "HueB" : "HueC");
            if (r.MedianFrameMs.HasValue) Hub.Rewards.CompleteBeginnerAction("frameCaptureCompleted");
        }
        catch (OperationCanceledException) { DiagnosticUi.SetState(_status, L.T("ثبت لغو شد.", "Capture cancelled.")); }
        catch { DiagnosticUi.SetState(_status, L.T("ثبت در دسترس نبود. دوباره امتحان کن.", "Capture unavailable. Try again."), "HueC"); Reset(); }
        finally { _job = null; _start.IsEnabled = Elevation.IsElevated; _cancel.IsEnabled = false; }
    }

    private void Show(GameDiagnosticResult r)
    {
        _results.Children.Clear();
        _results.Children.Add(DiagnosticUi.Metrics(
            (L.T("میانه زمان فریم", "Median frame time"), r.MedianFrameMs is double median ? $"{median:0.0} ms" : "—", L.T("میانگین در پنجره", "Window averages"), "Accent"),
            (L.T("پنجره کند", "Slow windows"), r.MedianFrameMs.HasValue ? Fa.Digits(r.Slow.Count.ToString()) : "—", L.T("از آستانه تشخیص", "Above threshold"), r.Slow.Count > 0 ? "HueC" : "Muted"),
            (L.T("پنجره معتبر", "Valid windows"), Fa.Digits(r.Windows.Count.ToString()), L.T("از ", "Of ") + Fa.Digits(r.CapturedSamples.ToString()), "Accent")));
        if (!r.MedianFrameMs.HasValue)
        {
            var blank = DiagnosticUi.Section(_results, L.T("ثبت ناکافی", "Insufficient capture"));
            DiagnosticUi.Note(blank, L.T("بازی باید شناسایی شود، FPS خوانده شود و دست‌کم ۸ پنجره معتبر ثبت شود. با بازی در پیش‌زمینه دوباره امتحان کن.",
                "Shabpa must recognise the game, read FPS and capture at least 8 valid windows. Repeat with the game in front."), "Body");
            return;
        }
        var chart = DiagnosticUi.Section(_results, L.T("نمودار پنجره‌های فریم", "Frame-window timeline"), r.Game ?? L.T("بازی", "Game"));
        chart.Children.Add(DiagnosticUi.Flat(new FramePlot(r) { Height = 146 }, new Thickness(0, 12, 0, 0)));
        var min = r.Windows.Min(w => w.FrameMs); var max = r.Windows.Max(w => w.FrameMs);
        DiagnosticUi.Note(chart, L.T($"بازه {min:0.0} تا {max:0.0} ms · {r.OtherSamples} نمونه نامعتبر یا متعلق به بازی دیگر حذف شد.",
            $"Range {min:0.0}–{max:0.0} ms · {r.OtherSamples} invalid or other-game windows excluded."));
        DiagnosticUi.Note(chart, L.T("آبی: میانگین زمان فریم؛ کهربایی: پنجره کند. فاصله بر اساس زمان ثبت واقعی است؛ هر نقطه یک پنجره هم‌پوشان است، نه یک فریم.",
            "Accent: average frame time; amber: slow window. Spacing follows actual capture time; each point is an overlapping window, not one frame."));
        var evidence = DiagnosticUi.Section(_results, L.T("شواهد نزدیک پنجره کند", "Nearby evidence for slow windows"));
        if (r.Slow.Count == 0)
            DiagnosticUi.Note(evidence, L.T("در این نمونه پنجره‌ای از آستانه عبور نکرد؛ این تضمین روانی بازی نیست.", "No window crossed the threshold; this does not guarantee smooth play."), "Body");
        else
        {
            var rows = r.Slow.OrderByDescending(w => Math.Max(w.Frame.FrameMs, w.Frame.SlowFrameMs.GetValueOrDefault())).Take(5).ToArray();
            foreach (var row in rows)
            {
                var f = row.Frame; var a = row.Resources;
                var text = new StackPanel();
                var detail = DiagnosticUi.Text($"{f.Time:HH:mm:ss} · {f.FrameMs:0.0} ms", "H2", "HueC");
                detail.FlowDirection = FlowDirection.LeftToRight;
                detail.HorizontalAlignment = HorizontalAlignment.Left;
                text.Children.Add(detail);
                text.Children.Add(DiagnosticUi.Metrics(
                    ("CPU", DiagnosticUi.Percent(f.Cpu), "", "Accent"), ("GPU", DiagnosticUi.Percent(f.Gpu), "", "Accent"),
                    ("RAM", DiagnosticUi.Percent(f.Ram), "", "Accent"), ("VRAM", DiagnosticUi.Percent(f.Vram), "", "Accent")));
                var disk = a?.DiskMbPerSecond is double d ? $"{d:0.#} MiB/s" : "—";
                DiagnosticUi.Note(text, L.T("دیسک نزدیک نمونه: ", "Nearby disk: ") + disk + ListUi.Sep +
                    L.T("بیشترین CPU مشاهده‌شده: ", "Top observed CPU: ") + (a?.TopProcess ?? "—") + " " + DiagnosticUi.Percent(a?.TopProcessCpu));
                var flags = new List<string>();
                if (f.Cpu >= 90) flags.Add("CPU");
                if (f.Gpu >= 95) flags.Add("GPU");
                if (f.Ram >= 90) flags.Add("RAM");
                if (f.Vram >= 90) flags.Add("VRAM");
                DiagnosticUi.Note(text, flags.Count > 0 ? L.T("مصرف بالا در ", "High use on ") + string.Join(", ", flags) :
                    (f.Cpu.HasValue || f.Gpu.HasValue || f.Ram.HasValue || f.Vram.HasValue ? L.T("در حسگرهای موجود فشار مشخصی دیده نشد.", "No obvious pressure in available sensors.") : L.T("داده حسگرها در دسترس نبود.", "Sensor evidence unavailable.")), "Tip", "HueC");
                evidence.Children.Add(DiagnosticUi.Flat(text, new Thickness(0, 10, 0, 0)));
            }
            if (r.Slow.Count > rows.Length) DiagnosticUi.Note(evidence, L.T("۵ مورد کندتر نمایش داده شد.", "Showing the 5 slowest windows."));
        }
        DiagnosticUi.Note(evidence, L.T("هم‌زمانی به معنی علت قطعی نیست. مصرف زیاد GPU می‌تواند طبیعی باشد و پنجره‌های هم‌پوشان، تعداد لگ مستقل نیستند.",
            "Coincidence is not proof; high GPU utilisation can be normal; overlapping windows are not individual stutter counts."));
    }

    /// <summary>Draws a bounded static plot from actual timestamps; no invented samples or interpolated gaps.</summary>
    private sealed class FramePlot : FrameworkElement
    {
        private readonly GameDiagnosticResult _result;
        private readonly Brush _grid = K.Brush("Line"), _accent = K.Brush("Accent"), _slow = K.Brush("HueC");
        public FramePlot(GameDiagnosticResult result) { _result = result; FlowDirection = FlowDirection.LeftToRight; }
        protected override void OnRender(DrawingContext dc)
        {
            base.OnRender(dc);
            var width = ActualWidth - 16; var height = ActualHeight - 16;
            if (width <= 0 || height <= 0 || _result.Windows.Count == 0) return;
            var windows = _result.Windows; var maximum = Math.Max(1, windows.Max(w => w.FrameMs));
            var duration = Math.Max(1, (windows.Last().Time - windows.First().Time).TotalSeconds);
            for (int i = 0; i <= 4; i++) dc.DrawLine(new Pen(_grid, 1), new Point(8, 8 + height * i / 4), new Point(8 + width, 8 + height * i / 4));
            var slowTimes = _result.Slow.Select(s => s.Frame.Time).ToHashSet();
            foreach (var w in windows)
            {
                var x = 8 + width * Math.Clamp((w.Time - windows.First().Time).TotalSeconds / duration, 0, 1);
                var y = 8 + height * (1 - Math.Clamp(w.FrameMs / maximum, 0, 1));
                var brush = slowTimes.Contains(w.Time) ? _slow : _accent;
                dc.DrawLine(new Pen(brush, 2), new Point(x, 8 + height), new Point(x, y));
                dc.DrawEllipse(brush, null, new Point(x, y), 2.5, 2.5);
            }
        }
    }
}
