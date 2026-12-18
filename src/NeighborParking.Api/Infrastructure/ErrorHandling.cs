using System.Diagnostics;
using System.Text.Json;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NeighborParking.Api.Common;
using Npgsql;

namespace NeighborParking.Api.Infrastructure;

public static class ProblemWriter
{
    public static ProblemDetails Create(HttpContext http, AppException error)
    {
        var problem = new ProblemDetails
        {
            Status = error.Status,
            Title = TitleFor(error.Status),
            Detail = error.Message,
            Type = $"https://httpstatuses.io/{error.Status}",
            Instance = http.Request.Path,
        };
        problem.Extensions["code"] = error.Code;
        problem.Extensions["traceId"] = http.TraceIdentifier;
        if (error.Errors is { Count: > 0 })
        {
            problem.Extensions["errors"] = error.Errors;
        }
        return problem;
    }

    public static async Task WriteAsync(HttpContext http, AppException error)
    {
        if (http.Response.HasStarted) return;
        http.Response.StatusCode = error.Status;
        http.Response.ContentType = "application/problem+json; charset=utf-8";
        try
        {
            await JsonSerializer.SerializeAsync(http.Response.Body, Create(http, error), JsonDefaults.Options, http.RequestAborted);
        }
        catch (OperationCanceledException) when (http.RequestAborted.IsCancellationRequested)
        {
            // Client disconnected while the error was being written.
        }
    }

    private static string TitleFor(int status) => status switch
    {
        400 => "Bad request",
        401 => "Authentication required",
        403 => "Forbidden",
        404 => "Not found",
        409 => "Conflict",
        413 => "Payload too large",
        422 => "Validation failed",
        429 => "Too many requests",
        503 => "Service unavailable",
        _ => "Server error",
    };
}

/// <summary>Maps every exception to a client-safe problem response. Raw database errors and stack traces never leave the server.</summary>
public sealed class GlobalExceptionHandler(ILogger<GlobalExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext http, Exception exception, CancellationToken ct)
    {
        // The client went away (navigated, closed the tab): nobody is listening for a response.
        if (http.RequestAborted.IsCancellationRequested) return true;
        var error = Translate(exception);
        if (error.Status >= 500)
        {
            logger.LogError(exception, "Unhandled error on {Method} {Path}", http.Request.Method, http.Request.Path);
        }
        else if (exception is not AppException)
        {
            logger.LogInformation("Request rejected on {Method} {Path}: {Code}", http.Request.Method, http.Request.Path, error.Code);
        }
        await ProblemWriter.WriteAsync(http, error);
        return true;
    }

    public static AppException Translate(Exception exception) => exception switch
    {
        AppException app => app,
        BadHttpRequestException { StatusCode: 413 } => new AppException(413, "PAYLOAD_TOO_LARGE", "The request is too large."),
        BadHttpRequestException bad when bad.InnerException is JsonException || bad.Message.Contains("JSON", StringComparison.OrdinalIgnoreCase)
            => AppException.BadRequest(ErrorCodes.InvalidJson, "The request body is not valid JSON for this endpoint."),
        BadHttpRequestException bad => new AppException(bad.StatusCode, "BAD_REQUEST", "The request is invalid."),
        JsonException => AppException.BadRequest(ErrorCodes.InvalidJson, "The request body is not valid JSON for this endpoint."),
        DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } }
            => AppException.Conflict(ErrorCodes.Conflict, "This change conflicts with a recent update. Refresh and try again."),
        PostgresException { SqlState: PostgresErrorCodes.UniqueViolation }
            => AppException.Conflict(ErrorCodes.Conflict, "This change conflicts with a recent update. Refresh and try again."),
        DbUpdateConcurrencyException
            => AppException.Conflict(ErrorCodes.Conflict, "This item changed while you were editing it. Refresh and try again."),
        OperationCanceledException => new AppException(499, "REQUEST_CANCELLED", "The request was cancelled."),
        _ => new AppException(500, ErrorCodes.InternalError, "Something went wrong on our side. Please try again."),
    };
}

/// <summary>Adds an X-Request-Id to every response and to every log line written during the request.</summary>
public sealed class RequestCorrelation(RequestDelegate next, ILogger<RequestCorrelation> logger)
{
    public async Task InvokeAsync(HttpContext http)
    {
        var incoming = http.Request.Headers["X-Request-Id"].ToString();
        var id = !string.IsNullOrWhiteSpace(incoming) && incoming.Length <= 64 && incoming.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')
            ? incoming
            : Guid.CreateVersion7().ToString("N");
        http.TraceIdentifier = id;
        http.Response.Headers["X-Request-Id"] = id;

        using var scope = logger.BeginScope(new Dictionary<string, object> { ["RequestId"] = id });
        var started = Stopwatch.GetTimestamp();
        try
        {
            await next(http);
        }
        finally
        {
            if (!http.Request.Path.StartsWithSegments("/health"))
            {
                logger.LogInformation("{Method} {Path} responded {StatusCode} in {ElapsedMs:0.0} ms",
                    http.Request.Method, http.Request.Path, http.Response.StatusCode, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            }
        }
    }
}
