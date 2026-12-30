using System.Windows;
using System.Windows.Input;
using Shabpa.Core;
using Shabpa.Pages;

namespace Shabpa;

public partial class MainWindow
{
    private readonly RouteHistory _backHistory = new();
    private int _routeNavigationDepth;

    private bool BackBlocked => !Shown || !IsActive || !IsEnabled || !Frame.IsEnabled || _startupVisuals.Pending ||
        _popupOpen || _tour is not null || _potioOverlay is not null || _birthday is not null || _halloween is not null ||
        _reveal is not null || OwnedWindows.OfType<Window>().Any(w => w.IsVisible) ||
        Application.Current.Windows.OfType<ConfirmWindow>().Any(w => w.IsVisible) || Mouse.Captured is not null;

    internal void RecordActualRoute(PageBase? source = null)
    {
        if (_tour is not null || Host.Content is not PageBase page || !ReferenceEquals(page, _current)) return;
        if (source is not null && (_routeNavigationDepth > 0 || !source.IsVisible)) return;
        _backHistory.Record(DisplayedRoute());
    }

    private bool TryNavigateBack()
    {
        if (BackBlocked || !ReferenceEquals(Host.Content, _current)) return false;
        var route = _backHistory.Back(r => _pages.ContainsKey(r.Split(':')[0]) && !Hub.I.TabOff(r.Split(':')[0]));
        if (route is null) return false;
        Navigate(route);
        // A disabled/stale route must not leave the history permanently waiting. Actual transitions commit in SwapNow.
        if (ReferenceEquals(Host.Content, _current) && DisplayedRoute() != route) _backHistory.CancelBack();
        return true;
    }

    private void OnBackMouse(object sender, MouseButtonEventArgs e)
    {
        if (!e.Handled && e.ChangedButton == MouseButton.XButton1 && TryNavigateBack()) e.Handled = true;
    }

    private bool TryBackKey(KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (!IsBackGesture(key, Keyboard.Modifiers) || e.IsRepeat) return false;
        if (!TryNavigateBack()) return false;
        e.Handled = true;
        return true;
    }

    internal static bool IsBackGesture(Key key, ModifierKeys modifiers) =>
        (key == Key.BrowserBack && modifiers == ModifierKeys.None) ||
        (key == Key.Left && modifiers == ModifierKeys.Alt);
}
