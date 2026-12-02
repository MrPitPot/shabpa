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
    private readonly TextBlock _weatherNow = K.Text("", "H2", 22);
    private readonly TextBlock _weatherStatus = K.Text("", "Label");
    private readonly UniformGrid _weatherHours = new() { Columns = 4, Visibility = Visibility.Collapsed, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _weatherPick = new()
    {
        Style = St("Btn"), Content = L.T("انتخاب شهر", "Choose city"), HorizontalAlignment = HorizontalAlignment.Left,
        Margin = new Thickness(0, 8, 0, 0),
    };
    private WeatherReport? _homeForecast;
    private string? _weatherKey;
    private DateTime _nextWeatherFetch;
    private (WeatherReport Report, DateTime? FirstHour)? _drawnWeather;
    private int _weatherRequest;

    private GlassCard BuildWeather()
    {
        var (card, body) = NetParts.Card("cloud", "HueA", L.T("آب‌وهوا", "Weather"));
        _weatherCard = card;
        card.Margin = new Thickness(8);
        _weatherCity.TextWrapping = TextWrapping.Wrap;
        _weatherNow.TextWrapping = TextWrapping.Wrap;
        _weatherStatus.TextWrapping = TextWrapping.Wrap;
        var current = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        current.Children.Add(_weatherCity);
        current.Children.Add(_weatherNow);
        var forecast = new Grid { Margin = new Thickness(0, 8, 0, 0) };
        forecast.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        forecast.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2.2, GridUnitType.Star) });
        forecast.Children.Add(current);
        Grid.SetColumn(_weatherHours, 1);
        forecast.Children.Add(_weatherHours);
        body.Children.Add(forecast);
        body.Children.Add(_weatherStatus);
        body.Children.Add(_weatherPick);
        _weatherPick.Click += (_, _) => Hub.RequestPage("weather");
        return card;
    }

    private void UpdateWeather(DateTime now)
    {
        var enabled = !Hub.TabOff("weather");
        var city = enabled ? Hub.Settings.WeatherCity : null;
        var key = city is null ? null : WeatherCities.Key(city);
        _weatherCard.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
        if (key != _weatherKey)
        {
            _weatherKey = key;
            _homeForecast = null;
            _drawnWeather = null;
            _weatherRequest++;
            _nextWeatherFetch = DateTime.MinValue;
            _weatherNow.Text = "";
            _weatherHours.Children.Clear();
            _weatherHours.Visibility = Visibility.Collapsed;
        }
        _weatherPick.Visibility = city is null ? Visibility.Visible : Visibility.Collapsed;
        _weatherCity.Text = city?.Title ?? "";
        _weatherCity.Visibility = city is null ? Visibility.Collapsed : Visibility.Visible;
        _weatherNow.Visibility = _homeForecast is null ? Visibility.Collapsed : Visibility.Visible;
        if (city is null)
        {
            SetWeatherStatus("");
            return;
        }

        if (_homeForecast is { } report) DrawWeather(report, now);
        if (!IsVisible || now < _nextWeatherFetch) return;
        _nextWeatherFetch = DateTime.MaxValue;
        if (_homeForecast is null) SetWeatherStatus(L.T("در حال دریافت آب‌وهوا…", "Loading weather…"));
        _ = FetchWeather(city, ++_weatherRequest);
    }

    private async Task FetchWeather(WeatherCity city, int request)
    {
        try
        {
            var report = Hub.Demo ? WeatherPage.DemoReport(city) : await Hub.Weather.SharedForecastAsync(city);
            if (request != _weatherRequest) return;
            _homeForecast = report;
            _nextWeatherFetch = report.Fetched + WeatherClient.ForecastFreshFor;
            DrawWeather(report, DateTime.Now);
            SetWeatherStatus("");
        }
        catch (Exception ex)
        {
            if (request != _weatherRequest) return;
            _nextWeatherFetch = DateTime.Now.AddMinutes(3);
            Log.Write($"home weather: {ex.Message}");
            SetWeatherStatus(_homeForecast is { } cached
                ? L.T($"به‌روز نشد · آخرین داده {Fa.Clock(cached.Fetched)}", $"Could not refresh · last updated {Fa.Clock(cached.Fetched)}")
                : L.T("دریافت آب‌وهوا ممکن نشد. کمی بعد دوباره امتحان می‌شود.", "Weather could not be loaded. It will retry shortly."));
        }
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
        ColorEmoji.Fill(_weatherNow, $"{WeatherCodes.Emoji(current.Code, current.IsDay)}  \u200E{WeatherPage.Temp(current.Temp)}\u200E  ·  {WeatherCodes.Text(current.Code)}");
        _weatherHours.Children.Clear();
        foreach (var hour in hours)
        {
            var tile = new StackPanel();
            tile.Children.Add(K.Text(Fa.Clock(hour.Time), "Label"));
            var conditions = K.Text("", "Body");
            ColorEmoji.Fill(conditions, $"{WeatherCodes.Emoji(hour.Code, hour.IsDay)}  \u200E{WeatherPage.Temp(hour.Temp)}\u200E");
            tile.Children.Add(conditions);
            _weatherHours.Children.Add(new Border
            {
                Background = Res("Line"), CornerRadius = new CornerRadius(10), Margin = new Thickness(4),
                Padding = new Thickness(8), Child = tile,
                ToolTip = L.T($"{WeatherCodes.Text(hour.Code)} · احتمال بارش {Fa.N(hour.RainChance)}٪",
                    $"{WeatherCodes.Text(hour.Code)} · {Fa.N(hour.RainChance)}% chance of precipitation"),
            });
        }
        _weatherHours.Visibility = hours.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }
}
