using Microsoft.Extensions.DependencyInjection;
using Polly;

namespace ResilientApi;

public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers <see cref="WeatherApiClient"/> as a typed HttpClient with Microsoft's
    /// standard resilience pipeline: total timeout, retries with exponential backoff
    /// and jitter, a circuit breaker, and a per-attempt timeout.
    /// </summary>
    /// <returns>The builder, so callers can add handlers (tests swap in a fake server).</returns>
    public static IHttpClientBuilder AddWeatherApiClient(
        this IServiceCollection services,
        Action<WeatherApiOptions>? configure = null)
    {
        var options = new WeatherApiOptions();
        configure?.Invoke(options);
        services.AddSingleton(options);

        var builder = services.AddHttpClient<WeatherApiClient>(client =>
        {
            client.BaseAddress = options.BaseAddress;
            // Timeouts are owned by the resilience pipeline, not HttpClient,
            // so a slow attempt is retried instead of failing the whole call.
            client.Timeout = System.Threading.Timeout.InfiniteTimeSpan;
        });

        builder.AddStandardResilienceHandler(r =>
        {
            r.Retry.MaxRetryAttempts = options.MaxRetryAttempts;
            r.Retry.Delay = options.RetryBaseDelay;
            r.Retry.BackoffType = DelayBackoffType.Exponential;
            r.Retry.UseJitter = true;

            r.AttemptTimeout.Timeout = options.AttemptTimeout;
            r.TotalRequestTimeout.Timeout = options.TotalTimeout;

            // The pipeline requires the breaker's sampling window to be at
            // least twice the attempt timeout.
            var minSampling = TimeSpan.FromTicks(options.AttemptTimeout.Ticks * 2);
            if (r.CircuitBreaker.SamplingDuration < minSampling)
            {
                r.CircuitBreaker.SamplingDuration = minSampling;
            }
        });

        return builder;
    }
}
