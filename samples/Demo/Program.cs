// Runs the real client against a simulated, unreliable weather API so you can
// watch retries, timeouts and error handling in the console. No internet needed.
//
//   dotnet run --project samples/Demo

using System.Net;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ResilientApi;

var services = new ServiceCollection();
services.AddLogging(b => b
    .AddSimpleConsole(o =>
    {
        o.SingleLine = true;
        o.TimestampFormat = "HH:mm:ss.fff ";
    })
    .SetMinimumLevel(LogLevel.Information)
    // Polly logs full stack traces for every retry; the fake API below prints
    // a one-line note per attempt instead, which is easier to follow.
    .AddFilter("Polly", LogLevel.Error));

services
    .AddWeatherApiClient(o =>
    {
        o.BaseAddress = new Uri("https://weather.demo/");
        o.RetryBaseDelay = TimeSpan.FromMilliseconds(200);
        o.AttemptTimeout = TimeSpan.FromSeconds(1);
        o.TotalTimeout = TimeSpan.FromSeconds(10);
    })
    .ConfigurePrimaryHttpMessageHandler(() => new UnreliableWeatherApi());

await using var provider = services.BuildServiceProvider();
var client = provider.GetRequiredService<WeatherApiClient>();

var scenarios = new (string City, string WhatHappens)[]
{
    ("Austin", "fails twice with 503, then answers"),
    ("Dallas", "first attempt hangs, retry answers fast"),
    ("Houston", "always hangs: every attempt times out"),
    ("Atlantis", "returns 404, which is not worth retrying"),
};

foreach (var (city, whatHappens) in scenarios)
{
    Console.WriteLine();
    Console.WriteLine($"=== {city}: API {whatHappens} ===");
    var result = await client.GetForecastAsync(city);
    Console.WriteLine(result.IsSuccess
        ? $"RESULT: {result.Value!.City} {result.Value.TemperatureC} °C, {result.Value.Summary}"
        : $"RESULT: {result.Error} ({result.Message})");
}

/// <summary>A pretend third-party API with a different problem per city.</summary>
internal sealed class UnreliableWeatherApi : HttpMessageHandler
{
    private readonly Dictionary<string, int> _calls = new();

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var city = Uri.UnescapeDataString(request.RequestUri!.Segments[^1]);
        int call;
        lock (_calls)
        {
            call = _calls[city] = _calls.GetValueOrDefault(city) + 1;
        }

        Console.WriteLine($"  -> attempt {call} for {city}");

        switch (city)
        {
            case "Austin" when call <= 2:
                Console.WriteLine("     503 Service Unavailable (will retry)");
                return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            case "Dallas" when call == 1:
            case "Houston":
                Console.WriteLine("     hanging... (attempt timeout will cut it off)");
                await Task.Delay(TimeSpan.FromSeconds(30), ct);
                break;
            case "Atlantis":
                return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        var json = $$"""{"city":"{{city}}","temperatureC":{{18 + city.Length}},"summary":"Sunny"}""";
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
    }
}
