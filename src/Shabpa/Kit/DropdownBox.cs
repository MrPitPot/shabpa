using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Shabpa.Kit;

/// <summary>A small drop-down in the app's own look: a box showing the current choice that opens a list under itself.</summary>
public sealed class DropdownBox : Border
{
    private readonly TextBlock _text = new() { VerticalAlignment = VerticalAlignment.Center, FontSize = 13, FontWeight = FontWeights.Medium };
    private readonly Popup _popup = new() { StaysOpen = false, AllowsTransparency = true, Placement = PlacementMode.Bottom, PopupAnimation = PopupAnimation.None };
    private readonly StackPanel _list = new();
    private readonly List<(string key, string title)> _options;
    private string _value;

    /// <summary>Raised with the key of the option the user picked.</summary>
    public event Action<string>? Picked;

    public DropdownBox(IEnumerable<(string key, string title)> options, string value, double width = 260)
    {
        _options = [.. options];
        _value = value;
        Width = width;
        Height = 38;
        Cursor = Cursors.Hand;
        Padding = new Thickness(12, 0, 12, 0);
        CornerRadius = new CornerRadius(14);
        Focusable = true;
        KeyboardNavigation.SetIsTabStop(this, true);
        BorderThickness = new Thickness(1.5);
        BorderBrush = Ui.Live("Line");
        Background = Ui.Live("Panel3");
        _text.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(_text);
        var chevron = new TextBlock { Text = "▾", FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        chevron.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        Grid.SetColumn(chevron, 1);
        row.Children.Add(chevron);
        Child = row;

        _popup.PlacementTarget = this;
        _popup.Child = new Border
        {
            Child = _list, Padding = new Thickness(6), CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1.5), Margin = new Thickness(8), MinWidth = width,
            BorderBrush = Ui.Live("Line"), Background = Ui.Live("Panel3"),
        };
        MouseLeftButtonUp += (_, e) => { Focus(); Open(); e.Handled = true; };
        KeyDown += (_, e) =>
        {
            if (e.Key is Key.Space or Key.Enter or Key.Down or Key.F4)
            {
                Open(); e.Handled = true;
            }
        };
        GotKeyboardFocus += (_, _) => SetResourceReference(BorderBrushProperty, "Accent");
        LostKeyboardFocus += (_, _) => SetResourceReference(BorderBrushProperty, "Line");
        _list.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { _popup.IsOpen = false; Focus(); e.Handled = true; return; }
            if (e.Key is not (Key.Down or Key.Up)) return;
            var items = _list.Children.OfType<Button>().ToArray();
            var current = Array.FindIndex(items, button => button.IsKeyboardFocused);
            if (items.Length > 0) items[Math.Clamp(current + (e.Key == Key.Down ? 1 : -1), 0, items.Length - 1)].Focus();
            e.Handled = true;
        };
        Unloaded += (_, _) => _popup.IsOpen = false;
        Show();
    }

    internal bool PopupOpen => _popup.IsOpen;

    public string Value
    {
        get => _value;
        set { _value = value; Show(); }
    }

    private void Show()
    {
        _text.Text = _options.FirstOrDefault(o => o.key == _value).title ?? "";
        AutomationProperties.SetName(this, _text.Text);
    }

    private void Open()
    {
        if (_popup.IsOpen) return;
        _list.Children.Clear();
        foreach (var (key, title) in _options)
        {
            var chosen = key == _value;
            var item = new Button
            {
                Style = (Style)FindResource("BtnIcon"),
                Padding = new Thickness(10, 8, 10, 8),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Background = Brushes.Transparent,
                Content = (chosen ? "✓  " : "     ") + title,
                FontSize = 13,
                FontWeight = chosen ? FontWeights.Bold : FontWeights.Medium,
                Tag = key,
            };
            item.SetResourceReference(Control.ForegroundProperty, chosen ? "Accent" : "Text");
            AutomationProperties.SetName(item, title);
            var captured = key;
            item.Click += (_, _) =>
            {
                _popup.IsOpen = false;
                Focus();
                if (captured == _value) return;
                _value = captured;
                Show();
                Picked?.Invoke(captured);
            };
            _list.Children.Add(item);
        }
        _popup.IsOpen = true;
        var selected = _list.Children.OfType<Button>().FirstOrDefault(b => Equals(b.Tag, _value))
                       ?? _list.Children.OfType<Button>().FirstOrDefault();
        selected?.Focus();
    }
}
