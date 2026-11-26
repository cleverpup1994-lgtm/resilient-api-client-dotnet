using System.Net;
using System.Text;
using Microsoft.Extensions.DependencyInjection;

namespace ResilientApi.Tests;

/// <summary>
/// Stands in for the real API. Each test decides how call number N should
/// respond, so retries and timeouts can be tested exactly, with no network.
/// </summary>
internal sealed class FakeApi : HttpMessageHandler
{
    private readonly Func<int, CancellationToken, Task<HttpResponseMessage>> _respond;
    private int _calls;

    public FakeApi(Func<int, CancellationToken, Task<HttpResponseMessage>> respond) => _respond = respond;

    public int Calls => Volatile.Read(ref _calls);

    /// <summary>URL of the most recent request, for checking what was sent.</summary>
    public Uri? LastRequestUri { get; private set; }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        LastRequestUri = request.RequestUri;
        return _respond(Interlocked.Increment(ref _calls), cancellationToken);
    }

    public static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    public static HttpResponseMessage Status(HttpStatusCode status) => new(status);

    public const string AustinJson = """{"city":"Austin","temperatureC":21.5,"summary":"Clear"}""";

    /// <summary>
    /// Builds the client exactly as production does, but with fast test timings
    /// and the fake API underneath the resilience pipeline.
    /// </summary>
    public static WeatherApiClient CreateClient(FakeApi api)
    {
        var services = new ServiceCollection();
        services
            .AddWeatherApiClient(o =>
            {
                o.BaseAddress = new Uri("https://weather.test/");
                o.MaxRetryAttempts = 3;
                o.RetryBaseDelay = TimeSpan.Zero;
                o.AttemptTimeout = TimeSpan.FromMilliseconds(200);
                o.TotalTimeout = TimeSpan.FromSeconds(5);
            })
            .ConfigurePrimaryHttpMessageHandler(() => api);

        return services.BuildServiceProvider().GetRequiredService<WeatherApiClient>();
    }
}
