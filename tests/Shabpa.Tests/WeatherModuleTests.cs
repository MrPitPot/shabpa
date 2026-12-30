using Shabpa.Core;
using Xunit;

namespace Shabpa.Tests;

public class WeatherModuleTests
{
    [Fact]
    public async Task DisabledGenerationDoesNotStartSearchOrForecast()
    {
        using var host = new BundledModuleHost<WeatherClient>("weather", true, token => new(() => throw new InvalidOperationException("Unexpected HTTP construction"), token));
        var client = host.Acquire()!;
        host.SetEnabled(false);
        var city = new WeatherCity { Name = "Test", Latitude = 1, Longitude = 2 };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.SearchAsync("Tehran", false));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.ForecastAsync(city));
        Assert.ThrowsAny<OperationCanceledException>(() => { _ = client.SharedForecastAsync(city); });
    }
}
