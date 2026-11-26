# Resilient API Client (C# / .NET 8)

A small, production-style C# client for calling a flaky third-party API without the app falling over: **timeouts, retries with exponential backoff and jitter, a circuit breaker, and clear error results**. It's built on Microsoft's own resilience stack (`Microsoft.Extensions.Http.Resilience`, which uses Polly underneath).

The example API is a weather service, but the pattern is the same for any vendor API (payments, shipping, CRM, maps).

## The problem it solves

Third-party APIs time out, return 503s, and rate-limit you. Common symptoms:

- Requests hang for 100 seconds (HttpClient's default timeout) and then fail.
- One bad minute at the vendor turns into a flood of errors in your app.
- Retries hammer a vendor that's already down.
- Exceptions leak everywhere, so every caller needs its own try/catch.

## What this client does

| Situation | Behavior |
|---|---|
| 503 / 500 / 408 / 429 | Retried up to 3 times with exponential backoff and jitter |
| A single attempt hangs | Abandoned after the attempt timeout (10 s by default) and retried |
| Whole call too slow | Hard total timeout (30 s by default), retries included |
| Vendor failing repeatedly | Circuit breaker pauses calls briefly instead of piling on |
| 404 / 400 | **Not** retried, because retrying won't fix them |
| Network down | Retried, then reported as `Unavailable` |
| Bad JSON from vendor | Reported as `InvalidResponse`, never a crash |
| Caller cancels | Cancellation is respected immediately |

Callers get an `ApiResult<T>` with a typed `ApiErrorKind` and a readable message, so there's no try/catch at every call site:

```csharp
var result = await weather.GetForecastAsync("Austin");
if (result.IsSuccess)
    Console.WriteLine($"{result.Value!.TemperatureC} °C");
else if (result.Error == ApiErrorKind.Timeout)
    ShowRetryLater();
```

Setup is one line in your DI container:

```csharp
services.AddWeatherApiClient(o =>
{
    o.BaseAddress = new Uri("https://api.vendor.com/");
    o.AttemptTimeout = TimeSpan.FromSeconds(5);
});
```

Every call is logged with status code and duration (`GET forecast/Austin -> 200 in 143 ms`), and the resilience pipeline logs each retry, so timeouts are easy to trace.

## Tests

`tests/` covers every row in the table above using a fake API, so the tests are fast and need no network:

- retry until success after 503s, and after a 429
- give up after all retries on a server that keeps failing
- no retry on 404 or 400
- slow attempts time out and retry; a slow first attempt followed by a fast one succeeds
- network errors, malformed JSON, blank input, URL encoding, caller cancellation

## Run it

```bash
dotnet test tests/ResilientApi.Tests          # run the tests
dotnet run --project samples/Demo             # watch retries and timeouts live
```

Or open `ResilientApi.slnx` in Visual Studio. The demo runs the real client against a simulated unreliable API: one city fails twice then recovers, one hangs once, one always hangs, and one doesn't exist. You can see each behavior in the console log.

**CI:** every push builds, runs the tests and runs the demo (`.github/workflows/ci.yml`). Open the latest Actions run to see the demo output.

## Project layout

```
src/ResilientApi/
  WeatherApiClient.cs              Typed client: turns responses and failures into ApiResult
  ServiceCollectionExtensions.cs   DI setup: timeouts, retries, circuit breaker
  WeatherApiOptions.cs             Tunable settings with sensible defaults
  Models.cs                        Forecast, ApiResult<T>, ApiErrorKind
tests/ResilientApi.Tests/          xUnit tests with a fake API
samples/Demo/                      Console demo against a simulated flaky API
```

---

Personal sample project by Abel Rios / Habex Studios. © 2026, all rights reserved. Shared so people can review my work; not licensed for reuse.
