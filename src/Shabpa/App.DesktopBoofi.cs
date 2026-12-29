using System.Windows;
using System.Windows.Controls;
using Shabpa.Core;
using Shabpa.Kit;
using Shabpa.Pages;

namespace Shabpa;

public partial class App
{
    private DesktopBoofi? _desktopBoofi;
    internal bool DesktopBoofiVisible => _desktopBoofi?.IsVisible == true;
    internal void OpenDesktopBoofiChat() => _desktopBoofi?.OpenChat();

    internal void SetDesktopBoofi(bool on)
    {
        if (Hub.I.Demo || Hub.I.Store.ReadOnly) return;
        _window?.DismissBoofi();
        if (on && _desktopBoofi == null)
        {
            var pet = new DesktopBoofi(OpenBoofiPage, () => SetDesktopBoofi(false));
            _desktopBoofi = pet;
            pet.IsVisibleChanged += (_, _) => _window?.RefreshAssistantDock();
            pet.Closed += (_, _) =>
            {
                if (_desktopBoofi == pet) _desktopBoofi = null;
                _window?.RefreshAssistantDock();
            };
            pet.Start();
        }
        else if (!on)
        {
            _desktopBoofi?.Close();
            _desktopBoofi = null;
        }
        _window?.RefreshAssistantDock();
        Hub.I.Settings.DesktopBoofiEnabled = on;
        Hub.I.Settings.DesktopBoofiOffered = true;
        Hub.I.Store.Save();
        Hub.I.RaiseChanged();
    }

    private void OpenBoofiPage(string key)
    {
        ShowWindow();
        if (_window == null) return;
        if (Hub.I.TabOff(key))
        {
            _window.ShowToast(L.T("این صفحه غیرفعاله", "This page is disabled"),
                L.T("از تنظیمات، نمایش صفحه رو فعال کن.", "Enable the page in Settings."));
            return;
        }
        _window.Navigate(key);
        if (key == "settings")
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle,
                () => (_window.CurrentPageObject as SettingsPage)?.RevealBoofi());
    }
}

public partial class MainWindow
{
    private GlassCard? _deskOffer;
    private bool _offering;

    internal void DismissBoofi()
    {
        if (_deskOffer != null) Root.Children.Remove(_deskOffer);
        _deskOffer = null;
    }

    internal async void OfferDesktopBoofi()
    {
        var hub = Hub.I;
        if (_offering || hub.Demo || hub.Store.ReadOnly || hub.Settings.DesktopBoofiOffered) return;
        _offering = true;
        try
        {
            await Task.Delay(2100);
            while (IsVisible && (_offer != null || _tour != null)) await Task.Delay(700);
            if (!IsVisible || WindowState == WindowState.Minimized || hub.Settings.DesktopBoofiOffered) return;
            var (card, body) = K.Card();
            card.Margin = new Thickness(18, 12, 18, 48);
            card.Padding = new Thickness(18);
            card.MaxWidth = 350;
            card.HorizontalAlignment = HorizontalAlignment.Right;
            card.VerticalAlignment = VerticalAlignment.Bottom;
            card.Background = Tour.TourOverlay.OpaqueCard();
            Panel.SetZIndex(card, 790);
            body.Children.Add(new TextBlock { Text = L.T("بوفی دوست داره بیاد روی دسکتاپت!", "Boofi wants to join you on your desktop!"),
                Style = K.Style("H2"), TextWrapping = TextWrapping.Wrap });
            var yes = new Button { Style = K.Style("BtnPrimary"), Content = L.T("فعال کردن", "Enable") };
            var no = new Button { Style = K.Style("Btn"), Content = L.T("نه، ممنون", "No thanks"), Margin = new Thickness(8,0,8,0) };
            yes.Click += (_, _) => (Application.Current as App)?.SetDesktopBoofi(true);
            no.Click += (_, _) => DismissBoofi();
            body.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0,12,0,0), Children = { yes, no } });
            _deskOffer = card;
            Root.Children.Add(card);
            hub.Settings.DesktopBoofiOffered = true;
            hub.Store.Save();
        }
        finally { _offering = false; }
    }
}
