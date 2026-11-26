using System.Diagnostics;
using System.Net;
using Xunit;

namespace ResilientApi.Tests;

public class WeatherApiClientTests
{
    [Fact]
    public async Task Success_on_first_try_parses_the_forecast()
    {
        var api = new FakeApi((_, _) => Task.FromResult(FakeApi.Json(FakeApi.AustinJson)));
        var client = FakeApi.CreateClient(api);

        var result = await client.GetForecastAsync("Austin");

        Assert.True(result.IsSuccess);
        Assert.Equal("Austin", result.Value!.City);
        Assert.Equal(21.5, result.Value.TemperatureC);
        Assert.Equal(1, api.Calls);
    }

    [Fact]
    public async Task Temporary_outage_is_retried_until_it_succeeds()
    {
        // 503, 503, then OK: the caller never sees the outage.
        var api = new FakeApi((call, _) => Task.FromResult(call <= 2
            ? FakeApi.Status(HttpStatusCode.ServiceUnavailable)
            : FakeApi.Json(FakeApi.AustinJson)));
        var client = FakeApi.CreateClient(api);

        var result = await client.GetForecastAsync("Austin");

        Assert.True(result.IsSuccess);
        Assert.Equal(3, api.Calls);
    }

    [Fact]
    public async Task Rate_limit_429_is_retried()
    {
        var api = new FakeApi((call, _) => Task.FromResult(call == 1
            ? FakeApi.Status(HttpStatusCode.TooManyRequests)
            : FakeApi.Json(FakeApi.AustinJson)));
        var client = FakeApi.CreateClient(api);

        var result = await client.GetForecastAsync("Austin");

        Assert.True(result.IsSuccess);
        Assert.Equal(2, api.Calls);
    }

    [Fact]
    public async Task Server_that_keeps_failing_gives_up_after_all_retries()
    {
        var api = new FakeApi((_, _) => Task.FromResult(FakeApi.Status(HttpStatusCode.InternalServerError)));
        var client = FakeApi.CreateClient(api);

        var result = await client.GetForecastAsync("Austin");

        Assert.Equal(ApiErrorKind.Unavailable, result.Error);
        Assert.Equal(4, api.Calls); // first try + 3 retries
    }

    [Fact]
    public async Task Not_found_is_not_retried()
    {
        var api = new FakeApi((_, _) => Task.FromResult(FakeApi.Status(HttpStatusCode.NotFound)));
        var client = FakeApi.CreateClient(api);

        var result = await client.GetForecastAsync("Atlantis");

        Assert.Equal(ApiErrorKind.NotFound, result.Error);
        Assert.Equal(1, api.Calls);
    }

    [Fact]
    public async Task Bad_request_is_not_retried()
    {
        var api = new FakeApi((_, _) => Task.FromResult(FakeApi.Status(HttpStatusCode.BadRequest)));
        var client = FakeApi.CreateClient(api);

        var result = await client.GetForecastAsync("Austin");

        Assert.Equal(ApiErrorKind.BadRequest, result.Error);
        Assert.Equal(1, api.Calls);
    }

    [Fact]
    public async Task Slow_attempts_time_out_and_are_retried_then_report_a_timeout()
    {
        // Every attempt hangs far longer than the 200 ms attempt timeout.
        var api = new FakeApi(async (_, ct) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(10), ct);
            return FakeApi.Json(FakeApi.AustinJson);
        });
        var client = FakeApi.CreateClient(api);
        var timer = Stopwatch.StartNew();

        var result = await client.GetForecastAsync("Austin");

        Assert.Equal(ApiErrorKind.Timeout, result.Error);
        Assert.Equal(4, api.Calls);
        Assert.True(timer.Elapsed < TimeSpan.FromSeconds(4), $"took {timer.Elapsed}");
    }

    [Fact]
    public async Task One_slow_attempt_then_fast_answer_succeeds()
    {
        var api = new FakeApi(async (call, ct) =>
        {
            if (call == 1)
            {
                await Task.Delay(TimeSpan.FromSeconds(10), ct);
            }
            return FakeApi.Json(FakeApi.AustinJson);
        });
        var client = FakeApi.CreateClient(api);

        var result = await client.GetForecastAsync("Austin");

        Assert.True(result.IsSuccess);
        Assert.Equal(2, api.Calls);
    }

    [Fact]
    public async Task Network_errors_are_retried_then_reported()
    {
        var api = new FakeApi((_, _) => throw new HttpRequestException("connection refused"));
        var client = FakeApi.CreateClient(api);

        var result = await client.GetForecastAsync("Austin");

        Assert.Equal(ApiErrorKind.Unavailable, result.Error);
        Assert.Equal(4, api.Calls);
    }

    [Fact]
    public async Task Malformed_json_is_reported_not_thrown()
    {
        var api = new FakeApi((_, _) => Task.FromResult(FakeApi.Json("{ not json")));
        var client = FakeApi.CreateClient(api);

        var result = await client.GetForecastAsync("Austin");

        Assert.Equal(ApiErrorKind.InvalidResponse, result.Error);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Blank_city_is_rejected_without_calling_the_api(string city)
    {
        var api = new FakeApi((_, _) => Task.FromResult(FakeApi.Json(FakeApi.AustinJson)));
        var client = FakeApi.CreateClient(api);

        var result = await client.GetForecastAsync(city);

        Assert.Equal(ApiErrorKind.BadRequest, result.Error);
        Assert.Equal(0, api.Calls);
    }

    [Fact]
    public async Task City_is_url_encoded()
    {
        var api = new FakeApi((_, _) => Task.FromResult(FakeApi.Json(FakeApi.AustinJson)));
        var client = FakeApi.CreateClient(api);

        await client.GetForecastAsync("San Antonio");

        Assert.Equal("/forecast/San%20Antonio", api.LastRequestUri!.AbsolutePath);
    }

    [Fact]
    public async Task Caller_cancellation_is_respected()
    {
        var api = new FakeApi(async (_, ct) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(10), ct);
            return FakeApi.Json(FakeApi.AustinJson);
        });
        var client = FakeApi.CreateClient(api);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => client.GetForecastAsync("Austin", cts.Token));
    }
}
