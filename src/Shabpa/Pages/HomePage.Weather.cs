using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Shabpa.Core;
using Shabpa.Kit;

namespace Shabpa.Pages;

public sealed partial class HomePage
{
    private GlassCard _weatherCard = null!;
    private readonly TextBlock _weatherCity = K.Text("", "H2");
    private readonly TextBlock _weatherNow = K.Text("", "H2", 18);
    private readonly ContentControl _weatherIcon = new() { VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
    private readonly TextBlock _weatherStatus = K.Text("", "Label");
    private readonly UniformGrid _weatherHours = new() { Columns = 4, Visibility = Visibility.Collapsed, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _weatherPick = new()
    {
        Style = St("Btn"), Content = L.T("انتخاب شهر", "Choose city"), HorizontalAlignment = HorizontalAlignment.Left,
        Margin = new Thickness(12, 0, 0, 0), Padding = new Thickness(12, 5, 12, 5),
    };
    private WeatherReport? _homeForecast;
    private string? _weatherKey;
    private DateTime _nextWeatherFetch;
    private (WeatherReport Report, DateTime? FirstHour)? _drawnWeather;
    private int _weatherRequest, _weatherPending;

    private GlassCard BuildWeather()
    {
        var (card, body) = NetParts.Card("homeForecast", "HueA", L.T("آب‌وهوا", "Weather"));
        _weatherCard = card;
        card.Margin = new Thickness(8);
        card.Padding = new Thickness(18, 13, 18, 13);
        _weatherCity.TextTrimming = TextTrimming.CharacterEllipsis;
        _weatherCity.VerticalAlignment = VerticalAlignment.Center;
        _weatherNow.TextWrapping = TextWrapping.Wrap;
        _weatherStatus.TextWrapping = TextWrapping.Wrap;
        var heading = body.Children[0];
        body.Children.RemoveAt(0);
        var toolbar = new DockPanel();
        DockPanel.SetDock(_weatherPick, Dock.Right);
        toolbar.Children.Add(_weatherPick);
        toolbar.Children.Add(heading);
        body.Children.Add(toolbar);
        var current = new DockPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 6, 0, 4) };
        var reading = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        _weatherIcon.Margin = new Thickness(12, 0, 6, 0);
        reading.Children.Add(_weatherIcon);
        reading.Children.Add(_weatherNow);
        DockPanel.SetDock(reading, Dock.Right);
        current.Children.Add(reading);
        current.Children.Add(_weatherCity);
        body.Children.Add(current);
        _weatherHours.Margin = new Thickness(-3, 0, -3, 0);
        body.Children.Add(_weatherHours);
        body.Children.Add(_weatherStatus);
        _weatherPick.Click += (_, _) => Hub.RequestPage("weather");
        DashboardArt.Apply(card, "home", "weather", Ui.Theme.Light ? .10 : .42);
        return card;
    }

    private int _weatherGeneration = -1;
    private void UpdateWeather(DateTime now)
    {
        var enabled = !Hub.TabOff("weather");
        var city = enabled ? Hub.Settings.WeatherCity : null;
        var key = city is null ? null : WeatherCities.Key(city);
        _weatherCard.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
        Grid.SetRowSpan(_planCard, _wide == true && !enabled ? 2 : 1);
        if (key != _weatherKey || _weatherGeneration != Hub.WeatherModule.Generation)
        {
            _weatherGeneration = Hub.WeatherModule.Generation;
            _weatherKey = key;
            _homeForecast = null;
            _drawnWeather = null;
            _weatherRequest++;
            _nextWeatherFetch = DateTime.MinValue;
            _weatherNow.Text = "";
            _weatherIcon.Content = null;
            _weatherHours.Children.Clear();
            _weatherHours.Visibility = Visibility.Collapsed;
        }
        _weatherPick.Content = city is null ? L.T("انتخاب شهر", "Choose city") : L.T("جزئیات هوا", "Full forecast");
        _weatherCity.Text = city?.Title ?? "";
        _weatherCity.ToolTip = city?.Title;
        _weatherCity.Visibility = city is null ? Visibility.Collapsed : Visibility.Visible;
        _weatherNow.Visibility = _homeForecast is null ? Visibility.Collapsed : Visibility.Visible;
        if (city is null)
        {
            SetWeatherStatus("");
            return;
        }

        if (_homeForecast is { } report) DrawWeather(report, now);
        if (!Hub.WindowShown || !IsVisible || now < _nextWeatherFetch) return;
        _nextWeatherFetch = DateTime.MaxValue;
        if (_homeForecast is null) SetWeatherStatus(L.T("در حال دریافت آب‌وهوا…", "Loading weather…"));
        _ = FetchWeather(city, ++_weatherRequest);
    }

    private async Task FetchWeather(WeatherCity city, int request)
    {
        if (Hub.WeatherModule.Acquire() is not { } client) return;
        _weatherPending++;
        try
        {
            var report = Hub.Demo ? WeatherPage.DemoReport(city) : await client.SharedForecastAsync(city);
            if (request != _weatherRequest || client.Lifetime.IsCancellationRequested || Hub.TabOff("weather")) return;
            _homeForecast = report;
            _nextWeatherFetch = report.Fetched + WeatherClient.ForecastFreshFor;
            DrawWeather(report, DateTime.Now);
            SetWeatherStatus("");
        }
        catch (Exception ex)
        {
            if (request != _weatherRequest || client.Lifetime.IsCancellationRequested || Hub.TabOff("weather")) return;
            _nextWeatherFetch = DateTime.Now.AddMinutes(3);
            Log.Write($"home weather: {ex.Message}");
            SetWeatherStatus(_homeForecast is { } cached
                ? L.T($"به‌روز نشد · آخرین داده {Fa.Clock(cached.Fetched)}", $"Could not refresh · last updated {Fa.Clock(cached.Fetched)}")
                : L.T("دریافت آب‌وهوا ممکن نشد. کمی بعد دوباره امتحان می‌شود.", "Weather could not be loaded. It will retry shortly."));
        }
        finally { _weatherPending--; }
    }

    private void SetWeatherStatus(string text)
    {
        _weatherStatus.Text = text;
        _weatherStatus.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void DrawWeather(WeatherReport report, DateTime now)
    {
        var hours = report.UpcomingHours(now).Take(4).ToArray();
        var key = (report, hours.FirstOrDefault()?.Time);
        if (_drawnWeather == key) return;
        _drawnWeather = key;
        _weatherNow.Visibility = Visibility.Visible;
        var current = report.Now;
        _weatherIcon.Content = WeatherArt.Condition(current.Code, current.IsDay, 20);
        _weatherNow.Text = $"\u200E{WeatherPage.Temp(current.Temp)}\u200E  ·  {WeatherCodes.Text(current.Code)}";
        _weatherHours.Children.Clear();
        foreach (var hour in hours)
        {
            var tile = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            tile.Children.Add(K.Text(Fa.Clock(hour.Time), "Label"));
            var conditions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 0, 0) };
            var glyph = WeatherArt.Condition(hour.Code, hour.IsDay, 15);
            glyph.Margin = new Thickness(0, 0, 5, 0);
            conditions.Children.Add(glyph);
            conditions.Children.Add(K.Text(WeatherPage.Temp(hour.Temp), "Body"));
            tile.Children.Add(conditions);
            _weatherHours.Children.Add(new Border
            {
                Background = Res("Card2Fill"), CornerRadius = new CornerRadius(9), Margin = new Thickness(3),
                Padding = new Thickness(4, 5, 4, 5), Child = tile,
                ToolTip = L.T($"{WeatherCodes.Text(hour.Code)} · احتمال بارش {Fa.N(hour.RainChance)}٪",
                    $"{WeatherCodes.Text(hour.Code)} · {Fa.N(hour.RainChance)}% chance of precipitation"),
            });
        }
        _weatherHours.Visibility = hours.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }
}
