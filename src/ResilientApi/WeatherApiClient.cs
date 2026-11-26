using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Polly.CircuitBreaker;
using Polly.Timeout;

namespace ResilientApi;

/// <summary>
/// Typed client for a third-party weather API. Retries, timeouts and the circuit
/// breaker live in the HttpClient pipeline (see <see cref="ServiceCollectionExtensions"/>);
/// this class turns whatever comes back into a clear <see cref="ApiResult{T}"/>.
/// </summary>
public sealed class WeatherApiClient
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _http;
    private readonly ILogger<WeatherApiClient> _log;

    public WeatherApiClient(HttpClient http, ILogger<WeatherApiClient> log)
    {
        _http = http;
        _log = log;
    }

    public async Task<ApiResult<Forecast>> GetForecastAsync(string city, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(city))
        {
            return ApiResult<Forecast>.Fail(ApiErrorKind.BadRequest, "City is required.");
        }

        var path = $"forecast/{Uri.EscapeDataString(city.Trim())}";
        var timer = Stopwatch.StartNew();

        try
        {
            using var response = await _http.GetAsync(path, cancellationToken);
            _log.LogInformation(
                "GET {Path} -> {Status} in {ElapsedMs} ms",
                path, (int)response.StatusCode, timer.ElapsedMilliseconds);

            if (response.IsSuccessStatusCode)
            {
                return await ReadForecastAsync(response, path, cancellationToken);
            }

            return response.StatusCode switch
            {
                HttpStatusCode.NotFound =>
                    ApiResult<Forecast>.Fail(ApiErrorKind.NotFound, $"No forecast found for '{city}'."),
                HttpStatusCode.BadRequest =>
                    ApiResult<Forecast>.Fail(ApiErrorKind.BadRequest, "The weather service rejected the request."),
                _ =>
                    ApiResult<Forecast>.Fail(
                        ApiErrorKind.Unavailable,
                        $"Weather service returned {(int)response.StatusCode} after retries."),
            };
        }
        catch (TimeoutRejectedException)
        {
            _log.LogWarning("GET {Path} timed out after {ElapsedMs} ms", path, timer.ElapsedMilliseconds);
            return ApiResult<Forecast>.Fail(ApiErrorKind.Timeout, "The weather service took too long to answer.");
        }
        catch (BrokenCircuitException)
        {
            _log.LogWarning("GET {Path} skipped: circuit is open", path);
            return ApiResult<Forecast>.Fail(
                ApiErrorKind.Unavailable,
                "The weather service is failing repeatedly; calls are paused briefly.");
        }
        catch (HttpRequestException ex)
        {
            _log.LogWarning(ex, "GET {Path} failed: network error", path);
            return ApiResult<Forecast>.Fail(ApiErrorKind.Unavailable, "Could not reach the weather service.");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // A timeout surfaced as a cancellation, not a caller cancel.
            return ApiResult<Forecast>.Fail(ApiErrorKind.Timeout, "The weather service took too long to answer.");
        }
    }

    private async Task<ApiResult<Forecast>> ReadForecastAsync(
        HttpResponseMessage response, string path, CancellationToken cancellationToken)
    {
        try
        {
            var forecast = await response.Content.ReadFromJsonAsync<Forecast>(JsonOptions, cancellationToken);
            return forecast is null
                ? ApiResult<Forecast>.Fail(ApiErrorKind.InvalidResponse, "The weather service sent an empty response.")
                : ApiResult<Forecast>.Ok(forecast);
        }
        catch (JsonException ex)
        {
            _log.LogWarning(ex, "GET {Path} returned JSON we could not read", path);
            return ApiResult<Forecast>.Fail(ApiErrorKind.InvalidResponse, "The weather service sent data in an unexpected format.");
        }
    }
}
