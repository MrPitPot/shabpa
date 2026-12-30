using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Shabpa.Core;
using Shabpa.Kit;

namespace Shabpa.Pages;

public sealed class ConnectionDiagnosticsPage : PageBase
{
    private readonly TextBox _host = new() { Style = St("Input"), Text = "example.com", FlowDirection = FlowDirection.LeftToRight, MinWidth = 160, MaxLength = 253 };
    private readonly Button _start = ListUi.Btn(null, L.T("شروع بررسی", "Check connection"), "BtnPrimary");
    private readonly Button _cancel = ListUi.Btn(null, L.T("لغو", "Cancel"));
    private readonly TextBlock _status = DiagnosticUi.Text("", "Label");
    private readonly StackPanel _results = new();
    private CancellationTokenSource? _job;
    public override string PageTitle => L.T("عیب‌یابی اینترنت", "Connection diagnostics");
    public override string PageSubtitle => L.T("پینگ، DNS، پاسخ UDP و اتصال TCP را جداگانه بررسی کن.", "Check ping, DNS, a UDP reply and TCP separately.");

    public ConnectionDiagnosticsPage()
    {
        var root = new StackPanel();
        var hero = DiagnosticUi.Section(root, L.T("بررسی مسیر اتصال", "Check connection path"),
            L.T("نام دامنه یک سایت را وارد کن. فقط چند بسته کوچک و یک اتصال آزمایشی مستقیم فرستاده می‌شود. هیچ تنظیمی تغییر نمی‌کند.",
                "Enter a site hostname. Only a few small packets and one direct TCP test are sent. No settings change."));
        _host.Margin = new Thickness(0, 12, 0, 0);
        hero.Children.Add(_host); hero.Children.Add(DiagnosticUi.Actions(_start, _cancel)); hero.Children.Add(_status);
        DiagnosticUi.SetState(_status, L.T("آماده بررسی", "Ready to check"), "HueB");
        System.Windows.Automation.AutomationProperties.SetName(_host, L.T("دامنه مقصد", "Destination hostname"));
        _cancel.IsEnabled = false;
        _start.Click += async (_, _) => await Run();
        TextCommit.Bind(_host, _start);
        _cancel.Click += (_, _) => _job?.Cancel();
        Unloaded += (_, _) => _job?.Cancel();
        root.Children.Add(_results); Reset();
        Content = root;
    }

    private void Reset()
    {
        _results.Children.Clear();
        _results.Children.Add(DiagnosticUi.Metrics(
            ("DNS", "—", L.T("نام‌گشایی سیستم", "System DNS"), "Muted"),
            ("UDP 53", "—", L.T("پاسخ DNS", "DNS response"), "Muted"),
            ("TCP 443", "—", L.T("اتصال مستقیم", "TCP connect"), "Muted"),
            ("ICMP", "—", L.T("پینگ", "Ping"), "Muted")));
        var body = DiagnosticUi.Section(_results, L.T("نتیجه آزمون‌ها", "Test results"));
        DiagnosticUi.Note(body, L.T("پس از بررسی، نتیجه هر مرحله جداگانه نمایش داده می‌شود. هیچ نتیجه‌ای به معنی مسدود بودن قطعی اینترنت یا همه UDP/TCP نیست.",
            "After the check, each stage is reported separately. No result proves blocked internet or all UDP/TCP traffic."), "Body");
    }

    private async Task Run()
    {
        if (_job is not null) return;
        var host = ConnectionDiagnostics.Host(Latin(_host.Text));
        if (host is null)
        {
            DiagnosticUi.SetState(_status, L.T("فقط نام دامنه، مثل example.com را وارد کن.", "Enter a hostname only, such as example.com."), "HueC");
            return;
        }
        using var job = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        _job = job; _start.IsEnabled = false; _cancel.IsEnabled = true; _host.IsEnabled = false;
        Reset();
        DiagnosticUi.SetState(_status, L.T("در حال بررسی… حدود ۱۰ ثانیه.", "Checking… about 10 seconds."), "Accent");
        try
        {
            var r = await Task.Run(() => ConnectionDiagnostics.Run(host, job.Token), job.Token);
            job.Token.ThrowIfCancellationRequested();
            Show(r);
            DiagnosticUi.SetState(_status, L.T("بررسی تمام شد.", "Check complete."), "HueB");
            Hub.Rewards.CompleteBeginnerAction("connectionCheckCompleted");
        }
        catch (OperationCanceledException) { DiagnosticUi.SetState(_status, L.T("بررسی متوقف شد یا مهلت آن پایان یافت.", "Check stopped or timed out."), "HueC"); }
        catch { DiagnosticUi.SetState(_status, L.T("بررسی در دسترس نبود. دوباره امتحان کن.", "Check unavailable. Try again."), "HueC"); Reset(); }
        finally { _job = null; _start.IsEnabled = true; _cancel.IsEnabled = false; _host.IsEnabled = true; }
    }

    private static string ProbeValue(ConnectionProbe p) => p.Outcome == ProbeOutcome.Success
        ? (p.Ms is double ms && double.IsFinite(ms) && ms >= 0 ? $"{ms:0.#} ms" : L.T("پاسخ", "Reply")) : "—";
    private static string ProbeLabel(ConnectionProbe p) => p.Outcome switch
    {
        ProbeOutcome.Success => L.T("پاسخ دریافت شد", "Response received"),
        ProbeOutcome.NoResponse => L.T("بدون پاسخ یا ناموفق", "No response or unsuccessful"),
        _ => L.T("در دسترس نیست", "Unavailable")
    };
    private static string ProbeTint(ConnectionProbe p) => p.Outcome switch
    {
        ProbeOutcome.Success => "HueB", ProbeOutcome.NoResponse => "HueC", _ => "Muted"
    };

    private void Show(ConnectionResult r)
    {
        _results.Children.Clear();
        var p = r.Icmp;
        var pingValue = p is not null && r.IcmpReplies > 0 ? $"{p.Average:0.#} ms" : "—";
        _results.Children.Add(DiagnosticUi.Metrics(
            ("DNS", ProbeValue(r.SystemDns), ProbeLabel(r.SystemDns), ProbeTint(r.SystemDns)),
            ("UDP 53", ProbeValue(r.UdpDns), ProbeLabel(r.UdpDns), ProbeTint(r.UdpDns)),
            ("TCP 443", ProbeValue(r.Tcp443), ProbeLabel(r.Tcp443), ProbeTint(r.Tcp443)),
            ("ICMP", pingValue, p is null ? L.T("بدون آدرس", "No address") : $"{r.IcmpReplies}/4 " + L.T("پاسخ", "replies"),
                p is null ? "Muted" : r.IcmpReplies == 4 ? "HueB" : "HueC")));
        var detail = DiagnosticUi.Section(_results, L.T("نتیجه آزمون‌ها", "Test results"), r.Host);
        AddProbe(detail, "DNS", r.SystemDns, L.T("نام‌گشایی سیستمی (ممکن است از کش باشد)", "System name resolution (may be cached)"), r.Address ?? "—", true);
        AddProbe(detail, "UDP 53", r.UdpDns, L.T("پاسخ DNS روی UDP؛ نه آزمون همه UDP", "DNS response over UDP; not all UDP traffic"),
            (r.Resolver ?? "—") + (r.UdpDns.Outcome == ProbeOutcome.Success ? $" · RCODE {r.UdpDns.Detail}" : ""));
        AddProbe(detail, "TCP 443", r.Tcp443, L.T("اتصال TCP به مقصد؛ نه HTTPS یا محتوای سایت", "TCP to one address; not HTTPS or web content"), r.Address ?? "—");
        var pingDesc = p is null ? L.T("بدون آدرس مقصد", "No destination address") :
            $"{r.IcmpReplies}/4 · " + (r.IcmpReplies == 0 ? L.T("بدون پاسخ", "No replies") : $"{p.Average:0.#} ms · {L.T("اتلاف", "loss")} {p.LossPercent:0}% · {L.T("نوسان", "jitter")} {(r.IcmpReplies > 1 ? $"{p.Jitter:0.#} ms" : "—")}");
        detail.Children.Add(ListUi.Item("ecg", p is null ? "Accent" : r.IcmpReplies == 4 ? "HueB" : "HueC", "ICMP", pingDesc,
            p is null ? ListUi.PillMuted(L.T("در دسترس نیست", "Unavailable")) : null, neutral: p is null));
        DiagnosticUi.Note(detail, L.T("ممکن است ICMP مسدود باشد اما سایت باز شود. پاسخ UDP فقط برای همان DNS است؛ خطای TCP نیز می‌تواند از سرور، مسیر، فایروال یا محدودیت محلی باشد.",
            "ICMP may be blocked while a site works. UDP results apply only to that DNS resolver; TCP failure could be server, route, firewall or local restrictions."));
    }

    private static void AddProbe(Panel panel, string name, ConnectionProbe p, string what, string endpoint, bool first = false)
    {
        var tint = ProbeTint(p);
        var pill = p.Outcome == ProbeOutcome.Unavailable ? ListUi.PillMuted(ProbeLabel(p)) : ListUi.Pill(ProbeLabel(p), tint);
        panel.Children.Add(ListUi.Item("ecg", p.Outcome == ProbeOutcome.Unavailable ? "Accent" : tint, name, what + "\n" + endpoint, pill,
            first: first, neutral: p.Outcome == ProbeOutcome.Unavailable));
    }
}
