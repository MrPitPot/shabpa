namespace Shabpa.Core;

/// <summary>Stable route IDs and user-goal contexts. All modules are bundled; no dynamic code loading.
/// The registry controls discovery and optional visibility, not persisted data or service activation.</summary>
public enum FeatureStop { None, Overlay, Lighting, Comfort, Tasks, Microphone, Traffic, Gated }
public sealed record FeatureShortcut(string Route,string Fa,string En);
public sealed record FeatureModule(string Key,string Route,string Fa,string En,string DescriptionFa,string DescriptionEn,bool Optional=true,FeatureStop Stop=FeatureStop.None,IReadOnlyList<FeatureShortcut>? Shortcuts=null);
public sealed record FeatureContext(string Key,string Fa,string En,string GoalFa,string GoalEn,IReadOnlyList<FeatureModule> Modules);

public static class FeatureCatalog
{
    public static readonly IReadOnlyList<FeatureContext> All =
    [
        new("start","شروع","Start here","وضعیت امروز و مسیرهای پیشنهادی","Today's status and a quick starting point",
            [new("home","home","خانه","Home","وضعیت سیستم و اقدام‌های سریع","View system status and quick actions",false)]),
        new("planning","برنامه‌ریزی و خودکارسازی","Plan & automate","زمان‌بندی کن و کارهای تکراری را به شب‌پا بسپار","Schedule tasks and automate repetitive work",
            [new("system","system:power","کنترل سیستم","System control","خاموشی شرطی، مصرف برق، بهینه‌سازی و کنترل تلگرام","Conditional shutdown, energy, tuning and Telegram control",Shortcuts:
                 [new("system:energy","مصرف برق","Energy"),new("system:remote","کنترل تلگرام","Telegram control"),new("system:optimize","بهینه‌سازی","Tuning")]),
             new("download","download","دانلود زمان‌بندی‌شده","Scheduled downloads","زمان اجرای لانچرها و دانلود را تعیین کن","Schedule launcher downloads",Stop:FeatureStop.Gated),
             new("profiles","profiles:automation","پروفایل و خودکارسازی","Profiles & automation","قواعد خودکار بر اساس برنامه و شرایط","Create rules triggered by apps and conditions",Stop:FeatureStop.Gated),
             new("tasks","tasks:focus","کارها و تمرکز","Tasks & focus","فهرست کارها، یادآور و زمان تمرکز","Tasks, reminders and focus sessions",Stop:FeatureStop.Tasks)]),
        new("gaming","بازی و پایش","Gaming & monitoring","عملکرد بازی و تجربهٔ صوتی را بررسی کن","Monitor game performance and improve audio",
            [new("gaming","gaming","اورلی بازی","Game overlay","نمایش FPS، دما و مصرف سخت‌افزار در بازی","Show FPS, temperature and hardware load in games",Stop:FeatureStop.Overlay),
             new("playtime","playtime","زمان بازی","Playtime","تاریخچه و خلاصه جلسه‌های بازی","Game session history and summaries"),
             new("mic","mic","میکروفون","Microphone","کاهش نویز و بررسی ورودی صدا","Reduce noise and inspect microphone input",Stop:FeatureStop.Microphone),
             new("health","health:overview","سلامت و عیب‌یابی","Health & diagnostics","بررسی سلامت، سنسورها و عیب‌یابی بازی و سیستم","System health, sensors and game troubleshooting",Shortcuts:[new("health:diagnostics:game","عیب‌یاب بازی","Game diagnostics")])]),
        new("internet","اینترنت و اتصال","Internet & connection","پینگ، مصرف اینترنت و DNS را بررسی کن","Understand ping, traffic and DNS",
            [new("ping","ping:live","شبکه و پینگ","Network & ping","پینگ، مصرف لحظه‌ای، تاریخچه و عیب‌یابی اتصال","Live ping, traffic, usage history and connection diagnostics",Stop:FeatureStop.Traffic),
             new("dns","dns","دی‌ان‌اس","DNS","مقایسه و انتخاب سرور DNS","Compare and select DNS servers")]),
        new("personal","شخصی‌سازی و بوفی","Personalize & Boofi","ظاهر دلخواه و پاداش‌های بوفی","Make Shabpa yours and explore Boofi rewards",
            [new("rewards","rewards","مدال‌ها و مأموریت‌ها","Medals & quests","مأموریت، مدال، لباس بوفی و تم‌های اختصاصی","Quests, medals, Boofi outfits and premium themes"),
             new("rgb","rgb","نورپردازی","Lighting","رنگ و جلوه تجهیزات RGB پشتیبانی‌شده","Control colours and effects of supported RGB devices",Stop:FeatureStop.Lighting),
             new("comfort","comfort","نور شب و استراحت","Night light & rest","تنظیم نور شب و یادآوری استراحت","Night light and break reminders",Stop:FeatureStop.Comfort)]),
        new("maintenance","ابزارهای روزمره","Everyday & maintenance","فایل‌ها، فضای دیسک و آب‌وهوا","Manage files, disk space and weather",
            [new("files","files:backup","فایل و پشتیبان","Files & backup","پشتیبان فشرده، فضای دیسک، فایل‌های تکراری و پاک‌سازی","Compressed backups, disk space, duplicate files and cleanup",Stop:FeatureStop.Gated),
             new("weather","weather","آب‌وهوا","Weather","وضعیت و پیش‌بینی شهر انتخابی","Weather and forecast for your chosen city")]),
        new("app","برنامه و راهنما","App & help","تنظیمات، به‌روزرسانی و ارتباط با ما","Preferences, updates and help",
            [new("settings","settings","تنظیمات","Settings","زبان، ظاهر، حریم خصوصی و امکانات بیشتر","Language, appearance, privacy and more features",false),
             new("update","update","به‌روزرسانی شب‌پا","Shabpa updates","بررسی نسخه جدید و وضعیت دریافت","Check versions and download progress",false),
             new("support","support","پشتیبانی","Support","ارسال درخواست و پیشنهاد در صورت نیاز","Send support requests and suggestions")])
    ];
    // Donate is a permanent shell action, design kit remains an internal hidden route.
    public static IEnumerable<FeatureModule> Modules => All.SelectMany(c=>c.Modules);
    // A suggested first-run choice only; never applied automatically.
    public static readonly IReadOnlySet<string> EssentialOptional = new HashSet<string>(StringComparer.Ordinal)
        {"system","download","gaming","playtime","ping","health","support"};
    public static IEnumerable<FeatureModule> Optional => Modules.Where(m=>m.Optional);
    public static FeatureModule? Find(string key)=>Modules.FirstOrDefault(m=>m.Key==key);
    public static string Root(string route)=>route.Split(':')[0];
    public static bool Available(string route,Func<string,bool> disabled)=>Find(Root(route)) is { } module&&(!module.Optional||!disabled(module.Key));
    public static IEnumerable<FeatureContext> VisibleContexts(Func<string,bool> disabled)=>
        All.Where(c=>c.Modules.Any(m=>!m.Optional||!disabled(m.Key)));
}
