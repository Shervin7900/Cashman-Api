using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace BaseApi.Domain.Common;

public class Result
{
    public bool IsSuccess { get; protected set; }
    public string Message { get; protected set; } = string.Empty;
    public List<string> Errors { get; protected set; } = new();

    // Always present in JSON (null on success) to keep a deterministic shape.
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public ApiError? Error { get; protected set; }

    public ApiMeta? Meta { get; set; }

    public static Result Success(string message = "") => new() { IsSuccess = true, Message = message, Error = null };

    public static Result Failure(string error) => new()
    {
        IsSuccess = false,
        Message = error,
        Errors = new List<string> { error },
        Error = new ApiError("legacy.error", "server", error, false, FieldErrors: Array.Empty<FieldError>())
    };

    public static Result Failure(List<string> errors) => new()
    {
        IsSuccess = false,
        Message = errors.FirstOrDefault() ?? string.Empty,
        Errors = errors,
        Error = new ApiError("legacy.error", "server", errors.FirstOrDefault() ?? "Request failed.", false,
            FieldErrors: Array.Empty<FieldError>())
    };

    public static Result Failure(ApiError error, ApiMeta? meta = null) => new()
    {
        IsSuccess = false,
        Message = error.Message,
        Errors = error.FieldErrors is { Count: > 0 }
            ? error.FieldErrors.Select(f => f.Message).Distinct().ToList()
            : new List<string> { error.Message },
        Error = error,
        Meta = meta
    };
}

public class Result<T> : Result
{
    public T? Data { get; protected set; }

    public static Result<T> Success(T data, string message = "") => new()
    {
        IsSuccess = true,
        Data = data,
        Message = message,
        Error = null
    };

    public new static Result<T> Failure(string error) => new()
    {
        IsSuccess = false,
        Message = error,
        Errors = new List<string> { error },
        Error = new ApiError("legacy.error", "server", error, false, FieldErrors: Array.Empty<FieldError>()),
        Data = default
    };

    public new static Result<T> Failure(List<string> errors) => new()
    {
        IsSuccess = false,
        Message = errors.FirstOrDefault() ?? string.Empty,
        Errors = errors,
        Error = new ApiError("legacy.error", "server", errors.FirstOrDefault() ?? "Request failed.", false,
            FieldErrors: Array.Empty<FieldError>()),
        Data = default
    };

    public new static Result<T> Failure(ApiError error, ApiMeta? meta = null) => new()
    {
        IsSuccess = false,
        Message = error.Message,
        Errors = error.FieldErrors is { Count: > 0 }
            ? error.FieldErrors.Select(f => f.Message).Distinct().ToList()
            : new List<string> { error.Message },
        Error = error,
        Meta = meta,
        Data = default
    };
}
