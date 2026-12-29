using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Shabpa.Core;
using Shabpa.Kit;

namespace Shabpa.Pages;

/// <summary>Explicit, one-time download with real byte progress; never starts on application launch.</summary>
internal static class ThemeMediaDownloadWindow
{
    internal static string Size(ThemeMediaAsset asset) => L.T($"{Fa.N(asset.Bytes / 1048576.0, 1)} مگابایت", $"{asset.Bytes / 1048576.0:0.0} MB");

    internal static bool Ensure(Hub hub, PremiumTheme theme, Window owner)
    {
        if (ThemeMediaAssets.Find(theme.Key) is not { } asset) return true;
        if (ThemeMediaAssets.Local(hub.Store.Folder, asset, AppContext.BaseDirectory) is not null) return true;
        if (hub.Demo || hub.DryRun || hub.Store.ReadOnly) return false;
        using var cancellation = new CancellationTokenSource();
        bool pending = false, completed = false;
        var window = new Window
        {
            Title = L.T("دانلود تم", "Download theme"), Owner = owner,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, SizeToContent = SizeToContent.Height,
            Width = Math.Clamp(owner.ActualWidth - 40, 340, 490), ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false, FontFamily = owner.FontFamily, FlowDirection = Ui.Flow,
            Background = Ui.Live("Panel"), Foreground = Ui.Live("Text")
        };
        var body = new StackPanel { Margin = new Thickness(22) };
        body.Children.Add(new TextBlock { Text = theme.Name, FontSize = 21, FontWeight = FontWeights.Bold, Margin = new Thickness(0,0,0,10) });
        body.Children.Add(new TextBlock
        {
            Text = L.T($"برای اجرای متحرک این تم به اینترنت نیاز داری. حجم دانلود: {Size(asset)}. فقط یک‌بار دانلود می‌شه.",
                $"Internet is needed to download the animated theme. Download size: {Size(asset)}. It is saved locally for future use."),
            TextWrapping = TextWrapping.Wrap, Foreground = Ui.Live("Muted"), Margin = new Thickness(0,0,0,14)
        });
        var status = new TextBlock { Text = L.T($"۰ از {Size(asset)}", $"0 of {Size(asset)}"), Foreground = Ui.Live("Muted"), Margin = new Thickness(0,8,0,12), TextWrapping = TextWrapping.Wrap };
        var bar = new ProgressBar { Height = 8, Minimum = 0, Maximum = asset.Bytes, Value = 0, Foreground = Ui.Live("Accent") };
        body.Children.Add(bar); body.Children.Add(status);
        var buttons = new UniformGrid { Rows = 1, Columns = 2 };
        var download = new Button { Content = L.T("دانلود", "Download"), Style = K.Style("BtnPrimary"), MinHeight = 42, Margin = new Thickness(3) };
        var cancel = new Button { Content = L.T("انصراف", "Cancel"), Style = K.Style("Btn"), MinHeight = 42, Margin = new Thickness(3), IsCancel = true };
        buttons.Children.Add(download); buttons.Children.Add(cancel); body.Children.Add(buttons);
        window.Content = body;
        window.Closing += (_, _) => { if (!completed) cancellation.Cancel(); };
        download.Click += async (_, _) =>
        {
            if (pending) return;
            pending = true; download.IsEnabled = false;
            var progress = new Progress<long>(n =>
            {
                if (!window.IsVisible) return;
                bar.Value = n;
                status.Text = L.T($"{Fa.N(n * 100.0 / asset.Bytes, 0)}٪ · {Fa.N(n / 1048576.0, 1)} از {Size(asset)}",
                    $"{n * 100.0 / asset.Bytes:0}% · {n / 1048576.0:0.0} of {Size(asset)}");
            });
            try
            {
                await ThemeMediaAssets.DownloadAsync(hub.Store.Folder, asset, progress, cancellation.Token);
                if (!window.IsVisible) return;
                completed = true; window.DialogResult = true;
            }
            catch (OperationCanceledException) { if (window.IsVisible) status.Text = L.T("دانلود متوقف شد. دوباره تلاش کن.", "Download stopped. Try again."); }
            catch (Exception)
            {
                if (window.IsVisible)
                    status.Text = L.T("دانلود انجام نشد. اتصال اینترنت را بررسی کن و دوباره تلاش کن.", "Download unavailable. Check your internet connection and try again.");
            }
            finally { pending = false; if (window.IsVisible) download.IsEnabled = true; }
        };
        return window.ShowDialog() == true;
    }
}
