namespace CodeVerseTrade.Domain.Common;

public enum ResultErrorType
{
    None = 0,
    Validation = 1,
    NotFound = 2,
    Forbidden = 3,
    Conflict = 4,
    Unauthorized = 5,
    Failure = 6
}

public class Result
{
    public bool IsSuccess { get; init; }
    public ResultErrorType ErrorType { get; init; }
    public string? ErrorCode { get; init; }
    public string? ErrorMessage { get; init; }
    public IReadOnlyDictionary<string, string[]>? ValidationErrors { get; init; }

    public static Result Success() => new() { IsSuccess = true };

    public static Result ValidationFailure(string message, IReadOnlyDictionary<string, string[]>? errors = null) =>
        new() { IsSuccess = false, ErrorType = ResultErrorType.Validation, ErrorCode = "ValidationFailure", ErrorMessage = message, ValidationErrors = errors };

    public static Result NotFound(string message) =>
        new() { IsSuccess = false, ErrorType = ResultErrorType.NotFound, ErrorCode = "NotFound", ErrorMessage = message };

    public static Result Forbidden(string message = "Forbidden") =>
        new() { IsSuccess = false, ErrorType = ResultErrorType.Forbidden, ErrorCode = "Forbidden", ErrorMessage = message };

    public static Result Unauthorized(string message = "Unauthorized") =>
        new() { IsSuccess = false, ErrorType = ResultErrorType.Unauthorized, ErrorCode = "Unauthorized", ErrorMessage = message };

    public static Result Conflict(string message) =>
        new() { IsSuccess = false, ErrorType = ResultErrorType.Conflict, ErrorCode = "Conflict", ErrorMessage = message };

    public static Result Failure(string message) =>
        new() { IsSuccess = false, ErrorType = ResultErrorType.Failure, ErrorCode = "Failure", ErrorMessage = message };
}

public sealed class Result<T> : Result
{
    public T? Value { get; init; }
    public bool IsIdempotentReplay { get; init; }

    public static Result<T> Success(T value, bool isIdempotentReplay = false) =>
        new() { IsSuccess = true, Value = value, IsIdempotentReplay = isIdempotentReplay };

    public new static Result<T> ValidationFailure(string message, IReadOnlyDictionary<string, string[]>? errors = null) =>
        new() { IsSuccess = false, ErrorType = ResultErrorType.Validation, ErrorCode = "ValidationFailure", ErrorMessage = message, ValidationErrors = errors };

    public new static Result<T> NotFound(string message) =>
        new() { IsSuccess = false, ErrorType = ResultErrorType.NotFound, ErrorCode = "NotFound", ErrorMessage = message };

    public new static Result<T> Forbidden(string message = "Forbidden") =>
        new() { IsSuccess = false, ErrorType = ResultErrorType.Forbidden, ErrorCode = "Forbidden", ErrorMessage = message };

    public new static Result<T> Unauthorized(string message = "Unauthorized") =>
        new() { IsSuccess = false, ErrorType = ResultErrorType.Unauthorized, ErrorCode = "Unauthorized", ErrorMessage = message };

    public new static Result<T> Conflict(string message) =>
        new() { IsSuccess = false, ErrorType = ResultErrorType.Conflict, ErrorCode = "Conflict", ErrorMessage = message };

    public new static Result<T> Failure(string message) =>
        new() { IsSuccess = false, ErrorType = ResultErrorType.Failure, ErrorCode = "Failure", ErrorMessage = message };
}

public sealed record PagedResult<T>(
    IReadOnlyList<T> Items,
    int Page,
    int PageSize,
    int TotalCount,
    int TotalPages);
