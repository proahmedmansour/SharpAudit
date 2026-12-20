using System.Diagnostics;
using System.Security.Claims;
using SharpAudit.Abstractions.Attributes;
using SharpAudit.Abstractions.Contracts;
using SharpAudit.Abstractions.Options;
using SharpAudit.AspNetCore.Providers;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace SharpAudit.AspNetCore.Middleware;

/// <summary>
/// ASP.NET Core middleware that creates an audit log scope per HTTP request and captures request,
/// response, user, correlation, and exception metadata.
/// </summary>
public sealed class AuditLoggingMiddleware
{
    private const string CorrelationIdHeaderName = "X-Correlation-Id";
    private const string RedactedValue = "***";
    private const string TruncationSuffix = "...[truncated]";

    private readonly RequestDelegate _next;
    private readonly IAuditingManager _auditingManager;
    private readonly IAuditSerializer _serializer;
    private readonly AuditingOptions _options;

    /// <summary>
    /// Initializes a new instance of the <see cref="AuditLoggingMiddleware"/> class.
    /// </summary>
    /// <param name="next">The next middleware delegate in the pipeline.</param>
    /// <param name="auditingManager">The auditing manager used to create and save request scopes.</param>
    /// <param name="serializer">The serializer used to detect sensitive query parameter names.</param>
    /// <param name="options">The audit logging options.</param>
    /// <exception cref="ArgumentNullException">Thrown when any required dependency is <see langword="null"/>.</exception>
    public AuditLoggingMiddleware(
        RequestDelegate next,
        IAuditingManager auditingManager,
        IAuditSerializer serializer,
        IOptions<AuditingOptions> options)
    {
        _next = next ?? throw new ArgumentNullException(nameof(next));
        _auditingManager = auditingManager ?? throw new ArgumentNullException(nameof(auditingManager));
        _serializer = serializer ?? throw new ArgumentNullException(nameof(serializer));
        ArgumentNullException.ThrowIfNull(options);
        _options = options.Value;
    }

    /// <summary>
    /// Processes an HTTP request within an audit logging scope.
    /// </summary>
    /// <param name="context">The HTTP context for the current request.</param>
    /// <returns>A task representing the asynchronous middleware execution.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="context"/> is <see langword="null"/>.</exception>
    public async Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (!_options.IsEnabled)
        {
            await _next(context);
            return;
        }

        var (isDisabled, isForced) = ResolveEndpointAuditingFlags(context);

        await using var handle = _auditingManager.BeginScope();
        var scope = handle.Scope;
        scope.IsHttpRequest = true;
        scope.IsAuditingDisabled = isDisabled;
        scope.IsAuditingForced = isForced;

        var log = scope.Log;
        log.HttpMethod = context.Request.Method;
        log.Url = BuildUrl(context.Request);
        log.ClientIpAddress = context.Connection.RemoteIpAddress?.ToString();
        log.BrowserInfo = GetBrowserInfo(context.Request);
        log.CorrelationId = ResolveCorrelationId(context);

        PopulateUserClaims(context.User, log);

        var stopwatch = Stopwatch.StartNew();

        try
        {
            await _next(context);
        }
        catch (Exception ex)
        {
            scope.AddException(ex);
            throw;
        }
        finally
        {
            var exceptionFeature = context.Features.Get<IExceptionHandlerFeature>();
            if (exceptionFeature?.Error is { } handlerError)
            {
                scope.AddException(handlerError);
            }

            log.HttpStatusCode = (!context.Response.HasStarted &&
                                  log.Exceptions.Count > 0 &&
                                  context.Response.StatusCode == StatusCodes.Status200OK)
                ? StatusCodes.Status500InternalServerError
                : context.Response.StatusCode;

            stopwatch.Stop();
            log.ExecutionDuration = stopwatch.ElapsedMilliseconds;

            await handle.SaveAsync(CancellationToken.None);
        }
    }

    private static (bool IsDisabled, bool IsForced) ResolveEndpointAuditingFlags(HttpContext context)
    {
        var isDisabled = false;
        var isForced = false;

        var endpoint = context.GetEndpoint();
        if (endpoint is null)
        {
            return (false, false);
        }

        foreach (var metadata in endpoint.Metadata)
        {
            if (metadata is DisableAuditingAttribute)
            {
                isDisabled = true;
                isForced = false;
            }
            else if (metadata is AuditedAttribute)
            {
                isForced = true;
                isDisabled = false;
            }
        }

        return (isDisabled, isForced);
    }

    private string BuildUrl(HttpRequest request)
    {
        var path = request.Path.HasValue ? request.Path.Value! : "/";

        if (!_options.IncludeQueryString || !request.QueryString.HasValue)
        {
            return Truncate(path, _options.MaxUrlLength);
        }

        var queryParts = new List<string>();
        foreach (var kvp in request.Query)
        {
            if (_serializer.IsSensitiveName(kvp.Key))
            {
                queryParts.Add($"{kvp.Key}={RedactedValue}");
                continue;
            }

            if (kvp.Value.Count == 0)
            {
                queryParts.Add(kvp.Key);
                continue;
            }

            foreach (var value in kvp.Value)
            {
                queryParts.Add($"{kvp.Key}={value}");
            }
        }

        var fullUrl = queryParts.Count > 0
            ? $"{path}?{string.Join("&", queryParts)}"
            : path;

        return Truncate(fullUrl, _options.MaxUrlLength);
    }

    private string? GetBrowserInfo(HttpRequest request)
    {
        var userAgent = request.Headers.UserAgent.ToString();
        if (string.IsNullOrWhiteSpace(userAgent))
        {
            return null;
        }

        return Truncate(userAgent, _options.MaxBrowserInfoLength);
    }

    private static string ResolveCorrelationId(HttpContext context)
    {
        var headerValue = context.Request.Headers[CorrelationIdHeaderName].FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(headerValue))
        {
            return headerValue.Trim();
        }

        if (Activity.Current is { } activity && activity.TraceId != default)
        {
            return activity.TraceId.ToString();
        }

        return context.TraceIdentifier;
    }

    private static void PopulateUserClaims(ClaimsPrincipal? user, Abstractions.Models.SharpAuditInfo log)
    {
        if (user is null)
        {
            return;
        }

        log.UserId = user.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? log.UserId;
        log.UserName = user.FindFirst(ClaimTypes.Name)?.Value ?? log.UserName;
        log.TenantId = user.FindFirst(HttpContextAuditUserProvider.TenantIdClaimType)?.Value ?? log.TenantId;
    }

    private static string Truncate(string value, int maxLength)
    {
        if (maxLength <= 0)
        {
            return string.Empty;
        }

        if (value.Length <= maxLength)
        {
            return value;
        }

        if (maxLength <= TruncationSuffix.Length)
        {
            return value[..maxLength];
        }

        return string.Concat(value.AsSpan(0, maxLength - TruncationSuffix.Length), TruncationSuffix);
    }
}
