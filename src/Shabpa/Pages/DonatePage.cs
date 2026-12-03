using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using Shabpa.Core;

namespace Shabpa.Pages;

public sealed partial class DonatePage : PageBase
{
    private const string ReymitUrl = "https://reymit.ir/pitpotstudio";

    public override string PageTitle => L.T("حمایت مالی", "Support Shabpa");

    public DonatePage()
    {
        InitializeComponent();
        ReymitButton.ToolTip = ReymitUrl;
    }

    internal void FitViewport(double height)
    {
        var compact = height < 510;
        Stage.MinHeight = height;
        Story.Margin = new Thickness(18, compact ? 16 : 34, 18, 0);
        Headline.FontSize = compact ? 29 : 44;
        HeroArt.MaxHeight = Math.Clamp(height - (compact ? 228 : 276), 100, 440);
        Payment.Margin = new Thickness(18, 0, 18, compact ? 16 : 36);
    }

    private void OpenReymit(object sender, RoutedEventArgs e)
    {
        try
        {
            using var browser = Process.Start(new ProcessStartInfo(ReymitUrl) { UseShellExecute = true });
            BrowserError.Visibility = Visibility.Collapsed;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            BrowserError.Visibility = Visibility.Visible;
        }
    }
}
