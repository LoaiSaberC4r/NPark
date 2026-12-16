namespace BuildingBlock.Domain.Results
{
    public enum ErrorType
    {
        Validation,
        Domain,
        NotFound,
        Conflict,
        Infrastructure,
        Security,
        RateLimit,
        Unknown
    }

    public sealed record Error(
        string Code,
        string Message,
        ErrorType Type,
        string? Details = null,
        string? Source = null,
        string? CorrelationId = null,
        TimeSpan? RetryAfter = null)
    {
        // Only explicitly public metadata is serialized by the ProblemDetails mappers.
        public IReadOnlyDictionary<string, object?>? PublicExtensions { get; init; }

        public static Error Validation(string code, string message, string? details = null, string? source = null)
            => new(code, message, ErrorType.Validation, details, source);

        public static Error NotFound(string code, string message, string? details = null, string? source = null)
            => new(code, message, ErrorType.NotFound, details, source);
        public static Error Domain(string code, string message, string? details = null, string? source = null)
    => new(code, message, ErrorType.Domain, details, source);

        public static Error Conflict(string code, string message, string? details = null, string? source = null)
            => new(code, message, ErrorType.Conflict, details, source);

        public static Error Security(string code, string message, string? details = null, string? source = null)
            => new(code, message, ErrorType.Security, details, source);

        public static Error Infra(string code, string message, string? details = null, string? source = null, TimeSpan? retryAfter = null)
            => new(code, message, ErrorType.Infrastructure, details, source, null, retryAfter);

        public static Error RateLimit(string code, string message, TimeSpan retryAfter, string? details = null, string? source = null)
            => new(code, message, ErrorType.RateLimit, details, source, null, retryAfter);

        public static Error Unknown(string code, string message, string? details = null, string? source = null)
            => new(code, message, ErrorType.Unknown, details, source);
    }
}