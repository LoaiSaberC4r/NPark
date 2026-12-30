using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using NPark.Application.Abstraction;
using NPark.Infrastructure.Options;

namespace NPark.Api.Middlewares;

public sealed class SystemReadinessMiddleware(RequestDelegate next, ISystemReadiness readiness,
    DatabaseStartupRetryOptions retry)
{
    public Task InvokeAsync(HttpContext context)
    {
        var request = context.Request;
        var response = context.Response;
        if (HttpMethods.IsGet(request.Method) && request.Path == "/health/live")
        {
            response.Headers.CacheControl = "no-store";
            return response.WriteAsJsonAsync(new { status = "Healthy" });
        }

        var health = HttpMethods.IsGet(request.Method) && request.Path == "/health/ready";
        var status = readiness.Status;
        if (!health && status == SystemReadinessStatus.Ready)
            return next(context);

        response.Headers.CacheControl = "no-store";
        if (status == SystemReadinessStatus.Ready)
            return response.WriteAsJsonAsync(new { status = "Ready" });

        response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        var failed = status == SystemReadinessStatus.Failed;
        var reasonCode = failed ? "DatabaseInitializationFailed" : "DatabaseNotReady";
        var retryAfterSeconds = retry.IntervalSeconds;
        if (!failed)
            response.Headers.RetryAfter = retryAfterSeconds.ToString(CultureInfo.InvariantCulture);

        if (health)
            return failed
                ? response.WriteAsJsonAsync(new { status = "Failed", reasonCode })
                : response.WriteAsJsonAsync(new { status = "NotReady", reasonCode, retryAfterSeconds });

        var problem = new ProblemDetails
        {
            Type = "about:blank",
            Title = failed ? "System initialization failed" : "System is initializing",
            Status = response.StatusCode,
            Extensions = { ["reasonCode"] = reasonCode }
        };
        if (!failed)
            problem.Extensions["retryAfterSeconds"] = retryAfterSeconds;

        return response.WriteAsJsonAsync(problem, options: null, contentType: "application/problem+json");
    }
}
