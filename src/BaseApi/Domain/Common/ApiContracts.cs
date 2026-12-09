using System.Collections.Generic;

namespace BaseApi.Domain.Common;

public sealed record FieldError(string Field, string Code, string Message);

public sealed record ApiError(
    string Code,
    string Category,
    string Message,
    bool Retryable,
    IReadOnlyList<FieldError>? FieldErrors = null,
    IReadOnlyDictionary<string, object?>? Details = null,
    long? RetryAfterSeconds = null,
    string? DocsUrl = null);

public sealed record ApiMeta(
    string RequestId,
    string? TraceId,
    string? SpanId,
    DateTime ServerTime,
    string ApiVersion = "1");
