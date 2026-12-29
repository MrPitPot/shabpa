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
        new("welcome", "", "home", "به شب‌پا خوش اومدی!", "Welcome to Shabpa", "با چند قدم کوتاه، جای ابزارهای اصلی رو یاد بگیر. هر وقت خواستی با Esc خارج شو یا از تنظیمات دوباره شروع کن.", "Take a short tour of the main tools. Press Esc to leave at any time, or replay it in Settings."),

        new("sidebar", "sidebar", "home", "منوی اصلی", "The main menu", "ابزارهای بازی، اینترنت، سیستم و کارهای روزمره به ترتیب موضوع دسته‌بندی شدن.", "Gaming, networking, system and everyday tools are grouped by purpose."),

        new("home", "page:0", "home", "خانه و بوفی", "Home and Boofi", "اینجا وضعیت سیستم، زمان‌بندی‌ها و دسترسی سریع به ابزارها رو می‌بینی. بوفی هم می‌تونه راهنماییت کنه.", "See system status, schedules and quick actions here. Boofi can help you find tools."),

        new("gaming", "nav:gaming", "home", "اورلی بازی", "Game overlay", "FPS، دما، مصرف سخت‌افزار و سنسورهای موجود رو موقع بازی ببین.", "See FPS, temperatures, hardware load and supported sensors while gaming.", ClickPage: "gaming", ClickFa: "روی نمایش بازی کلیک کن", ClickEn: "Click Game overlay"),

        new("gaming-page", "page:0", "gaming", "تنظیمات اورلی", "Overlay settings", "انتخاب کن چه اطلاعاتی، با چه اندازه، رنگ و موقعیتی روی بازی دیده بشه.", "Choose the information, size, colour and placement of your overlay."),

        new("playtime", "nav:playtime", "playtime", "زمان بازی", "Playtime", "زمان و خلاصه وضعیت هر جلسه بازی رو ببین؛ خروج موقت از بازی با Alt+Tab نباید جلسه جدید بسازه.", "Review playtime and each session’s summary. Alt+Tab does not end a running game session."),

        new("mic", "nav:mic", "mic", "میکروفون", "Microphone", "صدای اضافی محیط رو کمتر کن و سطح ورودی میکروفون رو بررسی کن.", "Reduce background noise and check your microphone level."),

        new("rewards", "nav:rewards", "rewards", "مدال و مأموریت", "Medals & quests", "با استفاده از ابزارها مأموریت انجام بده و پاداش و مدال بگیر.", "Complete quests using Shabpa’s tools and earn rewards and medals."),

        new("ping-live", "tab:live", "ping:live", "وضعیت اینترنت", "Network status", "پینگ و مصرف لحظه‌ای اینترنت رو بررسی کن؛ تاریخچه مصرف هم در همین بخشه.", "See live ping and traffic, or switch to Usage history."),

        new("ping-diagnostics", "tab:diagnostics", "ping:diagnostics", "عیب‌یابی اتصال", "Connection diagnostics", "پایداری اتصال، نوسان پینگ و خطاهای شبکه رو بررسی کن.", "Investigate connection stability, ping fluctuations and network errors."),

        new("dns", "nav:dns", "dns", "دی‌ان‌اس", "DNS", "سرورهای DNS رو مقایسه کن و در صورت نیاز یکی رو انتخاب کن.", "Compare DNS servers and choose one if needed."),

        new("download", "nav:download", "download", "دانلود زمان‌بندی‌شده", "Scheduled download", "زمان اجرای لانچرها مثل استیم رو تعیین کن و مراحل دانلود رو آموزش بده یا امتحان کن.", "Schedule launchers such as Steam, teach download actions or test the learned routine."),

        new("system-power", "tab:power", "system:power", "خاموشی و زمان‌بندی", "Shutdown and schedules", "خاموشی، خواب یا راه‌اندازی مجدد رو زمان‌بندی کن؛ یا شرطی مثل پایان دانلود بذار.", "Schedule shutdown, sleep or restart, or use a condition such as the end of a download."),

        new("system-optimize", "tab:optimize", "system:optimize", "بهینه‌سازی سیستم", "System optimisation", "مدیریت حافظه و تنظیمات بازی اینجاست. تنظیمات مربوط به خواب، مصرف برق و تلگرام هم در کنترل سیستم هستن.", "Memory and game tuning live here. Sleep, energy and Telegram have their own system tabs."),

        new("profiles", "tab:profiles", "profiles:profiles", "پروفایل و خودکارسازی", "Profiles & automation", "پروفایل تنظیمات بساز؛ کارهای خودکار و سابقه اجرا هم در همین بخش قرار دارن.", "Create profiles, automate tasks and inspect run history in this section."),

        new("health", "tab:overview", "health:overview", "سلامت سیستم", "System health", "وضعیت سیستم، امنیت، برنامه‌ها، درایورها و گزارش‌ها رو بررسی کن.", "Review system health, security, apps, drivers and reports."),

        new("health-diagnostics", "tab:diagnostics", "health:diagnostics:game", "عیب‌یاب و حالت امن", "Diagnostics & safe recovery", "برای مشکل بازی یا برنامه از عیب‌یاب استفاده کن؛ حالت امن در همین زیرمجموعه است.", "Investigate game and app issues. Safe recovery is in the same diagnostics section."),

        new("files-activity", "tab:activity", "files:activity", "پایش دیسک", "Disk activity", "خواندن و نوشتن لحظه‌ای و اطلاعات سلامت دیسک‌های پشتیبانی‌شده رو ببین.", "See live disk reads and writes and available health information for supported drives."),

        new("files-backup", "tab:backup", "files:backup", "پشتیبان‌گیری", "Backup", "از فایل‌ها نسخه پشتیبان فشرده بگیر. فضای دیسک، پاک‌سازی و فایل‌های تکراری هم در همین بخش هستن.", "Create compressed backups. Disk space, clean-up and duplicate files are nearby."),

        new("comfort", "nav:comfort", "comfort", "نور شب و استراحت", "Night light & rest", "نور صفحه رو در شب تنظیم کن و یادآوری استراحت داشته باش.", "Adjust the screen for nighttime use and set break reminders."),

        new("rgb", "nav:rgb", "rgb", "نورپردازی", "Lighting", "رنگ و جلوه تجهیزات RGB پشتیبانی‌شده رو انتخاب کن.", "Choose colours and effects for supported RGB devices."),

        new("tasks", "tab:focus", "tasks:focus", "کار و تمرکز", "Tasks & focus", "برای تمرکز زمان بگیر و یادآورها و فعالیت هفتگی رو از تب‌های کناری ببین.", "Use focus sessions, reminders and weekly activity from the neighbouring tabs."),

        new("weather", "nav:weather", "weather", "آب‌وهوا", "Weather", "شهرت رو انتخاب کن تا وضعیت و پیش‌بینی روزهای آینده رو ببینی.", "Choose your city to see current weather and upcoming forecasts."),

        new("support", "nav:support", "support", "پشتیبانی", "Support", "اگر مشکلی یا پیشنهادی داری از اینجا با پشتیبانی در ارتباط باش.", "Contact support if you have a problem or an idea."),

        new("update", "nav:update", "update", "به‌روزرسانی‌ها", "Updates", "نسخه جدید رو بررسی کن و پیشرفت دانلود رو ببین.", "Check for new versions and see download progress."),

        new("replay", "id:tour.replay", "settings", "تنظیمات و پایان تور", "Settings and replay", "زبان، تم و قابلیت‌ها رو از تنظیمات تغییر بده. هر وقت خواستی با همین دکمه دوباره تور رو ببین.", "Change the language, theme and features in Settings. Replay this tour from this button whenever you like."),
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
