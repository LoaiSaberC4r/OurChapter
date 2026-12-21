using System.Diagnostics;
using System.Globalization;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using OurChapter.Domain;
namespace OurChapter.Api;

public sealed class ProblemMiddleware(RequestDelegate next, ILogger<ProblemMiddleware> log)
{
    public async Task InvokeAsync(HttpContext ctx)
    {
        ctx.TraceIdentifier = Activity.Current?.TraceId.ToString() ?? Guid.NewGuid().ToString("N");
        ctx.Response.Headers["X-Correlation-ID"] = ctx.TraceIdentifier;
        ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
        ctx.Response.Headers.CacheControl = "private,no-store";
        try { await next(ctx); }
        catch (OperationCanceledException) when (ctx.RequestAborted.IsCancellationRequested) { ctx.Abort(); }
        catch (Exception ex) when (!ctx.Response.HasStarted)
        {
            var (status, code) = ex switch
            {
                Rule rule => (rule.Status, rule.Code),
                InvalidOperationException { InnerException: Rule error } => (error.Status, error.Code),
                BadHttpRequestException bad => (bad.StatusCode, "invalid"),
                FluentValidation.ValidationException or System.Text.Json.JsonException => (400, "invalid"),
                DbUpdateConcurrencyException => (409, "conflict"),
                DbUpdateException { InnerException: SqlException { Number: 2601 or 2627 or 547 or 1205 } } => (409, "conflict"),
                Exception e when e.GetBaseException() is SqlException { Number: 1205 } => (409, "conflict"),
                _ => (500, "internal")
            };
            if (status == 500) log.LogError("Failure {ExceptionType} {Correlation}", ex.GetType().Name, ctx.TraceIdentifier);
            await Write(ctx, status, code, ex as FluentValidation.ValidationException);
        }
        log.LogInformation("{Method} {Endpoint} {Status} {Correlation}", ctx.Request.Method, ctx.GetEndpoint()?.DisplayName, ctx.Response.StatusCode, ctx.TraceIdentifier);
    }
    public static Task Write(HttpContext ctx, int status, string code, FluentValidation.ValidationException? validation = null)
    {
        var ar = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar";
        var title = status switch
        {
            401 => ar ? "يلزم تسجيل الدخول" : "Authentication required",
            403 => ar ? "الوصول مرفوض" : "Access denied",
            404 => ar ? "العنصر غير موجود" : "Resource unavailable",
            409 => ar ? "تعارض في التحديث" : "Update conflict",
            429 => ar ? "طلبات كثيرة" : "Too many requests",
            >= 500 => ar ? "الخدمة غير متاحة" : "Service unavailable",
            _ => ar ? "طلب غير صالح" : "Invalid request"
        };
        var fields = validation?.Errors.Select(e => e.PropertyName).Distinct().ToDictionary(field => field, field => new[] { Errors.Field(field, ar) });
        return Results.Problem(statusCode: status, title: Errors.Message(code, ar, title), extensions: new Dictionary<string, object?>
        {
            ["code"] = code,
            ["errors"] = fields,
            ["traceId"] = ctx.TraceIdentifier
        }).ExecuteAsync(ctx);
    }
}
