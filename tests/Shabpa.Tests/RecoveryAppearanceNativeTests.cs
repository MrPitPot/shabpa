using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Shabpa.Tests;

/// <summary>Native Windows visual contract; safe recovery never loads the primary app's theme dictionary.</summary>
[Collection("Wpf")]
public class RecoveryAppearanceNativeTests
{
    [Theory]
    [InlineData("rainglass", false)]
    [InlineData("white", true)]
    [InlineData("not-a-known-theme", false)]
    public void RecoveryUsesStaticPaletteAndRoundedControlsWithoutNormalTheme(string key, bool english)
    {
        Exception? failure = null;
        var worker = new Thread(() =>
        {
            bool previous = L.En;
            try
            {
                L.En = english;
                var palette = Palette.Find(key);
                using var cleanup = new WindowCleanup(new RecoveryWindow(".", palette));
                var window = cleanup.Window;
                Assert.Equal(english ? FlowDirection.LeftToRight : FlowDirection.RightToLeft, window.FlowDirection);
                Assert.Contains("Vazirmatn", window.FontFamily.Source);
                Assert.Single(window.Resources.MergedDictionaries);
                Assert.EndsWith("/RecoveryTheme.xaml", window.Resources.MergedDictionaries[0].Source.OriginalString);
                Assert.Equal("#FF" + palette.Colors["Accent"], ((SolidColorBrush)window.Resources["RecoveryAccent"]).Color.ToString());

                var root = (FrameworkElement)window.Content;
                root.Measure(new Size(740, 600));
                root.Arrange(new Rect(0, 0, 740, 600));
                root.UpdateLayout();
                var buttons = Descendants<Button>(root).ToArray();
                // Three explicit action buttons (no implicit RepeatButtons inherit Button).
                Assert.Equal(3, buttons.Length);
                foreach (var button in buttons)
                {
                    button.ApplyTemplate();
                    var face = Assert.IsType<Border>(button.Template.FindName("Face", button));
                    Assert.Equal(12, face.CornerRadius.TopLeft);
                    Assert.Contains("Vazirmatn", button.FontFamily.Source);
                }
                Assert.Single(buttons, b => !b.IsEnabled); // Copy remains disabled before evidence is read.
                var report = Assert.Single(Descendants<TextBox>(root));
                Assert.True(report.IsReadOnly);
                Assert.Equal(FlowDirection.LeftToRight, report.FlowDirection);
                report.ApplyTemplate();
                var rim = Assert.IsType<Border>(report.Template.FindName("ReportFace", report));
                Assert.Equal(14, rim.CornerRadius.TopLeft);
                Assert.Contains("Vazirmatn", report.FontFamily.Source);
            }
            catch (Exception ex) { failure = ex; }
            finally { L.En = previous; }
        });
        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();
        Assert.True(worker.Join(TimeSpan.FromSeconds(15)));
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is T result) yield return result;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }

    private sealed class WindowCleanup(RecoveryWindow window) : IDisposable
    {
        internal RecoveryWindow Window => window;
        public void Dispose() => window.Close();
    }
}
