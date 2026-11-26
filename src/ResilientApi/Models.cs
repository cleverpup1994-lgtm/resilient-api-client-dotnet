namespace ResilientApi;

/// <summary>A forecast as returned by the weather API.</summary>
public sealed record Forecast(string City, double TemperatureC, string Summary);

/// <summary>Why a call failed. Callers switch on this instead of catching exceptions.</summary>
public enum ApiErrorKind
{
    None,
    BadRequest,
    NotFound,
    Unavailable,
    Timeout,
    InvalidResponse,
}

/// <summary>
/// Success or a typed failure. The client never throws for expected problems
/// (bad input, 404, outages, timeouts), so calling code stays simple.
/// </summary>
public sealed record ApiResult<T>(T? Value, ApiErrorKind Error, string? Message)
{
    public bool IsSuccess => Error == ApiErrorKind.None;

    public static ApiResult<T> Ok(T value) => new(value, ApiErrorKind.None, null);

    public static ApiResult<T> Fail(ApiErrorKind error, string message) => new(default, error, message);
}
