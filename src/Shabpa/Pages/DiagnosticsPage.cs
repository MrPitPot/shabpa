using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Shabpa.Core;
using Shabpa.Kit;

namespace Shabpa.Pages;

/// <summary>Diagnostics remains in Health; its two subviews use the native segmented control.</summary>
public sealed class DiagnosticsPage : TabsPage
{
    public static readonly string[] TabKeys = ["game", "recovery"];
    public override string PageTitle => L.T("عیب‌یاب", "Diagnostics");
    public DiagnosticsPage()
    {
        Add("game", L.T("عیب‌یابی بازی", "Game diagnostics"), () => new GameDiagnosticsPage(), "ecg");
        Add("recovery", L.T("حالت امن", "Safe recovery"), () => new RecoveryEntryPage(), "shield");
    }

    private sealed class RecoveryEntryPage : PageBase
    {
        public override string PageSubtitle => L.T("شواهد هنگ شب‌پا را بدون اجرای ماژول‌ها بررسی کن.", "Review Shabpa freeze evidence without starting modules.");
        public RecoveryEntryPage()
        {
            var root = new StackPanel();
            var hero = DiagnosticUi.Section(root, L.T("بازیابی مستقل از شب‌پا", "Independent recovery"),
                L.T("اگر برنامه کند یا بی‌پاسخ شد، حالت امن را جداگانه باز کن. هیچ تنظیمی تغییر نمی‌کند و گزارش فقط محلی خوانده می‌شود.",
                    "If Shabpa becomes slow or unresponsive, open recovery separately. No setting changes; evidence is read locally."));
            var open = ListUi.Btn(null, L.T("باز کردن حالت امن", "Open safe recovery"), "BtnPrimary", () =>
            {
                if (!Ask(L.T("باز کردن پنجره مستقل؟", "Open separate recovery window?"),
                    L.T("نسخه اصلی باز می‌ماند و باید در صورت نیاز خودت آن را ببندی. هیچ اطلاعاتی ارسال نمی‌شود.",
                        "The original instance stays running. Close it yourself if needed. No information is sent."))) return;
                try { RecoveryWindow.OpenProcess(L.En); }
                catch { Hub.Notify(L.T("حالت امن", "Safe recovery"), L.T("باز کردن ممکن نبود.", "Could not open recovery.")); }
            });
            hero.Children.Add(DiagnosticUi.Actions(open));
            root.Children.Add(DiagnosticUi.Metrics(
                (L.T("اجرای ماژول‌ها", "Modules"), L.T("خاموش", "Off"), L.T("فقط در پنجره مستقل", "In recovery only"), "HueB"),
                (L.T("تنظیمات سیستم", "System settings"), L.T("بدون تغییر", "Unchanged"), L.T("خواندن گزارش", "Read-only report"), "Accent"),
                (L.T("ارسال اطلاعات", "Data sharing"), L.T("هیچ", "None"), L.T("کپی با انتخاب تو", "Copy only by choice"), "HueB")));
            var how = DiagnosticUi.Section(root, L.T("اگر شب‌پا پاسخ نمی‌دهد", "If Shabpa is unresponsive"));
            how.Children.Add(ListUi.Item("ecg", "Accent", L.T("۱. حالت امن را باز کن", "1. Open safe recovery"),
                L.T("در منوی Start ویندوز، Shabpa - Safe mode را پیدا کن.", "Find Shabpa - Safe mode in Windows Start."), first: true));
            how.Children.Add(ListUi.Item("folder", "Accent", L.T("۲. گزارش محلی را مرور کن", "2. Review local evidence"),
                L.T("فقط گزارش هنگ اخیر و آخرین نشانگر ثبت‌شده، در صورت وجود.", "Recent freeze evidence and last recorded marker, if available.")));
            how.Children.Add(ListUi.Item("ecg", "HueC", L.T("۳. نسخه اصلی را خودت ببند", "3. Close the original yourself"),
                L.T("حالت امن، نمونه اصلی را متوقف نمی‌کند.", "Recovery does not pause the original instance.")));
            Content = root;
        }
    }
}

/// <summary>Shared native, theme-aware diagnostic layout, with no background polling or animation.</summary>
internal static class DiagnosticUi
{
    internal static TextBlock Text(string text, string style = "Body", string? tint = null)
    {
        var t = K.Text(text, style, brush: tint);
        t.TextWrapping = TextWrapping.Wrap;
        return t;
    }

    internal static StackPanel Section(Panel root, string title, string? subtitle = null)
    {
        var body = new StackPanel();
        body.Children.Add(Text(title, "H2"));
        if (subtitle is not null)
        {
            var label = Text(subtitle, "Body");
            label.Margin = new Thickness(0, 5, 0, 0);
            body.Children.Add(label);
        }
        root.Children.Add(new GlassCard
        {
            Padding = new Thickness(18), Margin = new Thickness(0, root.Children.Count == 0 ? 0 : 12, 0, 0), Child = body
        });
        return body;
    }

    internal static Border Flat(UIElement child, Thickness? margin = null)
    {
        return new Border
        {
            Background = K.Brush("Card2Fill"), BorderBrush = K.Brush("CardRim"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12), Padding = new Thickness(12), Margin = margin ?? new Thickness(0, 6, 0, 0), Child = child
        };
    }

    internal static UniformGrid Metrics(params (string Label, string Value, string Detail, string Tint)[] values)
    {
        var grid = new UniformGrid { Columns = values.Length, Margin = new Thickness(0, 10, 0, 0) };
        foreach (var m in values)
        {
            var content = new StackPanel();
            content.Children.Add(Text(m.Label, "Label"));
            var value = K.Text(m.Value, "H2", 23, FontWeights.Bold, m.Tint);
            value.TextWrapping = TextWrapping.Wrap;
            value.Margin = new Thickness(0, 4, 0, 3);
            content.Children.Add(value);
            content.Children.Add(Text(m.Detail, "Tip"));
            grid.Children.Add(Flat(content, new Thickness(3)));
        }
        return grid;
    }

    internal static WrapPanel Actions(params Button[] buttons)
    {
        var row = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
        foreach (var b in buttons) { b.Margin = new Thickness(0, 0, 8, 8); row.Children.Add(b); }
        return row;
    }

    internal static void Note(Panel panel, string text, string style = "Tip", string? tint = null)
    {
        var item = Text(text, style, tint);
        item.Margin = new Thickness(0, 8, 0, 0);
        panel.Children.Add(item);
    }

    internal static string Percent(double? value) => value.HasValue && double.IsFinite(value.Value) ? $"{value.Value:0.#}%" : "—";

    internal static void SetState(TextBlock element, string text, string tint = "Muted")
    {
        element.Text = text;
        element.Foreground = K.Brush(tint);
    }
}
