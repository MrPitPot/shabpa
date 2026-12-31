using Shabpa.Core;

namespace Shabpa.Tour;

/// <summary>One stop of the guided tour. <see cref="Target"/> names what gets the spotlight (see <see cref="TourTargets"/>);
/// <see cref="Page"/> is the page that must be open for it ("" = leave as it is). When <see cref="ClickPage"/> is set the
/// person is asked to click the target (a sidebar item) and the tour goes on by itself once that page is open.</summary>
public sealed record TourStep(string Id, string Target, string Page, string TitleFa, string TitleEn, string TextFa, string TextEn,
    string ClickPage = "", string ClickFa = "", string ClickEn = "")
{
    public string Title => L.T(TitleFa, TitleEn);
    public string Text => L.T(TextFa, TextEn);
    public string Click => L.T(ClickFa, ClickEn);
    public bool NeedsClick => ClickPage.Length > 0;
}

/// <summary>The kinds of spotlight target a step can name. The window resolves them against its real controls
/// (<c>MainWindow.Tour.cs</c>); the tests check every name against MainWindow.xaml so a renamed menu item cannot silently break the tour.</summary>
public static class TourTargets
{
    public const string None = "";                // centred, no spotlight
    public const string Sidebar = "sidebar";      // the whole menu column
    public const string Theme = "theme";          // the dark / light button in the title bar
    public const string Language = "lang";        // the language chip under the menu
    public const string NavPrefix = "nav:";       // nav:system = the menu item that opens the page "system"
    public const string PagePrefix = "page:";     // page:1 = the second block of the open page
    public const string TabPrefix = "tab:";     // tab key, resolved from the actual tab controls
    public const string IdPrefix = "id:";         // id:tour.replay = the element of the open page with that AutomationId

    public static bool IsValidShape(string target) =>
        target is None or Sidebar or Theme or Language
        || target.StartsWith(NavPrefix, StringComparison.Ordinal) && target.Length > NavPrefix.Length
        || target.StartsWith(PagePrefix, StringComparison.Ordinal) && int.TryParse(target.AsSpan(PagePrefix.Length), out var n) && n >= 0
        || target.StartsWith(TabPrefix, StringComparison.Ordinal) && target.Length > TabPrefix.Length
        || target.StartsWith(IdPrefix, StringComparison.Ordinal) && target.Length > IdPrefix.Length;
}

/// <summary>The tour itself, in order. The pages and menu items are the real ones of MainWindow (names in MainWindow.xaml, page keys in
/// MainWindow.xaml.cs); nothing here touches any UI, so the order and the texts are unit-tested.</summary>
public static class TourSteps
{
    /// <summary>The automation id of the "see the tour again" button on the settings page.</summary>
    public const string ReplayId = "tour.replay";

    public static readonly IReadOnlyList<TourStep> All =
    [
        new("welcome","","home","به شب‌پا خوش اومدی!","Welcome to Shabpa",
            "چند قدم کوتاه برای پیدا کردن ابزار دلخواهت. لازم نیست همه امکانات را استفاده کنی؛ هر زمان خواستی با Esc تور را ببند.",
            "A few steps to find the right tools. You do not need every feature; press Esc to exit anytime."),
        new("sidebar","sidebar","home","انتخاب بر اساس نیاز","Find tools by goal",
            "روی عنوان هر دسته بزن تا ابزارهای همان بخش باز شوند. هر دسته تا وقتی خودت آن را نبندی باز می‌ماند.",
            "Click a category to reveal its tools. Each category stays open until you close it."),
        new("start","id:features.start","home","راهنمای شروع","Getting started guide",
            "این دکمه مسیرهای پیشنهادی را نشان می‌دهد. یک هدف انتخاب کن تا مستقیم ابزار مربوط را باز کنی.",
            "This button shows suggested paths. Pick a goal to jump straight to its tools."),
        new("system-power","tab:power","system:power","برنامه‌ریزی خاموشی","Schedule power actions",
            "خاموشی یا خواب را زمان‌بندی کن؛ برای پایان دانلود هم می‌توانی شرط بگذاری.",
            "Schedule shutdown or sleep, or use a condition like the end of a download."),
        new("download","nav:download","download","دانلود زمان‌بندی‌شده","Scheduled downloads",
            "زمان اجرای لانچر و دانلود را تعیین کن. تا وقتی تنظیم نکردی، چیزی اجرا نمی‌شود.",
            "Schedule launcher downloads. Nothing runs until you set it up."),
        new("gaming","nav:gaming","home","اورلی بازی","Game overlay",
            "برای دیدن FPS و دما در بازی، این بخش را باز کن.","Open this tool to see FPS and temperatures in games.",
            ClickPage:"gaming",ClickFa:"روی اورلی بازی کلیک کن",ClickEn:"Click Game overlay"),
        new("gaming-page","page:0","gaming","اورلی دلخواه","Choose your overlay",
            "اطلاعات و جای نمایش را خودت انتخاب کن.","Choose what to display and where it appears."),
        new("health","tab:diagnostics","health:diagnostics:game","سلامت و عیب‌یابی","Health & diagnostics",
            "اگر مشکلی در بازی یا سیستم داری، اینجا بررسی و گزارش تهیه کن.","Investigate game or system issues and prepare a report."),
        new("ping-live","tab:live","ping:live","اینترنت و اتصال","Internet & connection",
            "پینگ، مصرف لحظه‌ای و تاریخچه اینترنت را بررسی کن؛ DNS و عیب‌یابی کنار این بخش هستند.",
            "Review ping, live traffic and usage history; DNS and connection diagnostics are nearby."),
        new("rewards","nav:rewards","rewards","شخصی‌سازی و بوفی","Personalize & Boofi",
            "لباس، تم، مدال و مأموریت‌های بوفی از اینجا قابل دسترسی‌اند.","Find Boofi outfits, themes, medals and quests here."),
        new("files-backup","tab:backup","files:backup","فایل و پشتیبان","Files & backup",
            "فضای دیسک و نسخه‌های پشتیبان را مدیریت کن.","Manage disk space and compressed backups."),
        new("modules","id:features.manage","settings","فقط امکانات مورد نیازت","Choose your features",
            "همهٔ امکانات بیشتر همراه برنامه نصب شده‌اند. هر بخش را که لازم نداری غیرفعال کن؛ داده‌ها پاک نمی‌شوند.",
            "All more features are bundled. Disable modules you do not need; your data is not deleted."),
        new("update","nav:update","update","به‌روزرسانی","Updates",
            "از این بخش نسخه جدید و وضعیت دریافت را بررسی کن.","Check new versions and download progress here."),
        new("replay","id:tour.replay","settings","راهنما همیشه در دسترس است","Help is always here",
            "هر زمان خواستی با همین دکمه دوباره تور را ببین؛ یا از خانه مسیر شروع سریع را باز کن.",
            "Replay this tour here whenever you want, or open Getting started from Home.")
    ];

    /// <summary>The step wants a page that is not the open one. A step may name a tab too («system:tune»); the window's active key is the page
    /// only («system»), so only the page part is compared (comparing the whole key made the tour re-open the page on every tick, and the lit
    /// area flickered). Picking the tab is done once, when the step starts: <see cref="WantsTab"/>.</summary>
    public static bool NeedsPage(TourStep step, string activeKey) =>
        step.Page.Length > 0 && !string.Equals(activeKey, step.Page.Split(':')[0], StringComparison.Ordinal);

    /// <summary>The step points at a tab inside a page.</summary>
    public static bool WantsTab(TourStep step) => step.Page.Contains(':');

    /// <summary>Never navigate to or spotlight a feature the user disabled (or its click step).</summary>
    public static IReadOnlyList<TourStep> Available(Func<string, bool> isAvailable) =>
        All.Where(s => (s.Page.Length == 0 || isAvailable(s.Page.Split(':')[0]))
            && (!s.NeedsClick || isAvailable(s.ClickPage))
            && (!s.Target.StartsWith(TourTargets.NavPrefix, StringComparison.Ordinal)
                || isAvailable(s.Target[TourTargets.NavPrefix.Length..]))).ToArray();

    /// <summary>The page keys of MainWindow the steps may open or ask to be clicked.</summary>
    public static IEnumerable<string> PagesUsed => All.SelectMany(s => new[] { s.Page, s.ClickPage }).Where(p => p.Length > 0).Distinct();
}
