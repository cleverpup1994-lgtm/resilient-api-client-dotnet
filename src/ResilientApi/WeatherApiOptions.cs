namespace ResilientApi;

/// <summary>
/// Settings for the API client. Defaults suit a typical third-party API;
/// tighten them for latency-sensitive calls or loosen them for slow partners.
/// </summary>
public sealed class WeatherApiOptions
{
    /// <summary>Base URL of the third-party API.</summary>
    public Uri BaseAddress { get; set; } = new("https://api.example.com/");

    /// <summary>Retries after the first attempt (so 3 means up to 4 calls).</summary>
    public int MaxRetryAttempts { get; set; } = 3;

    /// <summary>First retry delay; later retries back off exponentially with jitter.</summary>
    public TimeSpan RetryBaseDelay { get; set; } = TimeSpan.FromMilliseconds(500);

    /// <summary>Longest a single attempt may take before it is abandoned and retried.</summary>
    public TimeSpan AttemptTimeout { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>Hard cap on the whole call, retries included.</summary>
    public TimeSpan TotalTimeout { get; set; } = TimeSpan.FromSeconds(30);
}
