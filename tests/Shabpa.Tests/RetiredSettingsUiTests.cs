using System.IO;
using System.Windows;
using System.Windows.Controls;
using Shabpa.Pages;

namespace Shabpa.Tests;

[Collection("Wpf")]
public sealed class RetiredSettingsUiTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Only_retired_controls_are_removed_from_both_languages(bool english)
    {
        StaRunner.Run(() =>
        {
            StaRunner.EnsureApp();
            var previous = L.En;
            try
            {
                L.En = english;
                _ = new Hub(new Store(Path.Combine(Path.GetTempPath(), "shabpa-retired-ui-" + Guid.NewGuid().ToString("N"))) { ReadOnly = true },
                    dryRun: true, demo: true);
                var settings = new SettingsPage();
                var labels = Labels(settings).ToArray();
                var text = string.Join("\n", labels);
                Assert.DoesNotContain(english ? "Power estimate" : "تخمین مصرف برق", labels);
                Assert.DoesNotContain(english ? "Halloween 🎃" : "هالووین 🎃", labels);
                Assert.DoesNotContain(english ? "Halloween look and jump scare" : "تم و جامپ‌اسکر هالووین", labels);
                Assert.DoesNotContain(english ? "Donate" : "حمایت مالی", labels);
                // The ordinary selectable Halloween palette is unrelated and remains in the theme selector.
                Assert.Contains(english ? "Halloween" : "هالووین", labels);
                Assert.Contains(english ? "Parts of the app" : "بخش‌های برنامه", text);
                Assert.Contains(english ? "System power row beside the menu" : "ردیف توان کل سیستم کنار منو", text);
                Assert.Contains(english ? "Screen recorders" : "برنامه‌های ضبط صفحه", text);
                Assert.Contains(english ? "Support" : "پشتیبانی", text);

                var update = new UpdatePage();
                text = string.Join("\n", Labels(update));
                Assert.DoesNotContain(english ? "Extra mirror (advanced)" : "آینه‌ی اضافه (پیشرفته)", text);
                Assert.Contains(english ? "Update settings" : "تنظیمات به‌روزرسانی", text);
                Assert.Contains(english ? "Releases on GitHub" : "صفحه‌ی نسخه‌ها در گیت‌هاب", text);
                Assert.Contains(english ? "Install from file" : "نصب از فایل", text);
            }
            finally { L.En = previous; }
        });
    }

    private static IEnumerable<string> Labels(DependencyObject item)
    {
        if (item is TextBlock text) yield return text.Text;
        foreach (var child in LogicalTreeHelper.GetChildren(item))
        {
            if (child is string label) yield return label;
            else if (child is DependencyObject nested)
                foreach (var value in Labels(nested)) yield return value;
        }
    }
}
