namespace Shabpa.Core;

/// <summary>The tabs the person may switch off in Settings. Off means the tab is gone from the list and what it ran in the background is stopped. Home, Settings, Updates and Donate always stay.
/// The donation link must remain available even when an older settings file lists it as hidden.</summary>
public static class OptionalTabs
{
    public static readonly IReadOnlyList<(string Key, string Fa, string En)> All =
    [
        ("gaming", "اورلی بازی", "Game overlay"), ("playtime", "زمان بازی", "Playtime"), ("mic", "میکروفون", "Microphone"), ("rewards", "مدال‌ها و مأموریت‌ها", "Medals & quests"),
        ("ping", "شبکه و پینگ", "Network & ping"), ("dns", "دی‌ان‌اس", "DNS"), ("download", "دانلود زمان‌بندی‌شده", "Scheduled download"),
        ("system", "کنترل سیستم", "System control"), ("profiles", "پروفایل و خودکارسازی", "Profiles & automation"), ("health", "سلامت و امنیت", "Health & security"), ("files", "فایل و پشتیبان", "Files & backup"),
        ("comfort", "نور شب و استراحت", "Night light & rest"), ("rgb", "نورپردازی", "Lighting"), ("tasks", "کارها و تمرکز", "Tasks & focus"), ("weather", "آب و هوا", "Weather"),
        ("support", "پشتیبانی", "Support"),
    ];

    public static bool Contains(string key) => All.Any(t => t.Key == key);

    /// <summary>Keeps only real, switchable keys, each once (a hand-edited or old settings file cannot hide Home, Settings or Donate).</summary>
    public static List<string> Clean(IEnumerable<string>? keys) => [.. (keys ?? []).Where(Contains).Distinct()];
}
