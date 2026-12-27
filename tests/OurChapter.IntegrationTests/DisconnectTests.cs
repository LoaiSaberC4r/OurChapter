using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using OurChapter.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using OurChapter.Api;

namespace OurChapter.IntegrationTests;

public class DisconnectTests
{
    [Fact]
    public async Task CancelledReadCannotStartASecondResponse()
    {
        var context = new DefaultHttpContext { RequestAborted = new CancellationToken(true) };
        var pipe = new ProblemMiddleware(c => Task.FromCanceled(c.RequestAborted), NullLogger<ProblemMiddleware>.Instance);
        await pipe.InvokeAsync(context);
        Assert.False(context.Response.HasStarted);
    }

    [Fact]
    public async Task ProtectedStreamPassesCancellationIntoRevalidation()
    {
        using var abort = new CancellationTokenSource();
        await using var source = new MemoryStream(new byte[128]);
        await using var stream = new CheckedReadStream(source, async token =>
        {
            await abort.CancelAsync();
            token.ThrowIfCancellationRequested();
            return true;
        });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => stream.ReadAsync(new byte[64], abort.Token).AsTask());
        Assert.Equal(0, source.Position);
    }

    private sealed class StartedResponse : HttpResponseFeature
    {
        public override bool HasStarted => true;
    }

    [Fact]
    public async Task FailureAfterHeadersPropagatesWithoutWritingAgain()
    {
        var context = new DefaultHttpContext();
        context.Features.Set<IHttpResponseFeature>(new StartedResponse());
        var fault = new InvalidOperationException();
        var pipe = new ProblemMiddleware(_ => throw fault, NullLogger<ProblemMiddleware>.Instance);
        Assert.Same(fault, await Assert.ThrowsAsync<InvalidOperationException>(() => pipe.InvokeAsync(context)));
    }

    [Fact]
    public async Task UnexpectedFaultsStayFailures()
    {
        await using var services = new ServiceCollection().AddLogging().AddOptions().BuildServiceProvider();
        var context = new DefaultHttpContext { RequestServices = services };
        using var body = new MemoryStream();
        context.Response.Body = body;
        var pipe = new ProblemMiddleware(_ => throw new InvalidOperationException("private detail"), NullLogger<ProblemMiddleware>.Instance);
        await pipe.InvokeAsync(context);
        Assert.Equal(500, context.Response.StatusCode);
        Assert.DoesNotContain("private detail", System.Text.Encoding.UTF8.GetString(body.ToArray()));
    }
}

public sealed partial class Flows
{
    private sealed class RequestLog : ILogger<ProblemMiddleware>
    {
        public int Errors { get; private set; }
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? error, Func<TState, Exception?, string> format)
        {
            if (logLevel >= LogLevel.Error) Errors++;
        }
    }

    [Fact]
    public async Task AbortedDatabaseReadEndsWithoutSendingAProblem()
    {
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
        await db.Database.OpenConnectionAsync(Ct);
        using var abort = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var context = new DefaultHttpContext { RequestAborted = abort.Token, RequestServices = scope.ServiceProvider };
        using var body = new MemoryStream();
        context.Response.Body = body;
        var log = new RequestLog();
        context.Request.Method = HttpMethods.Get;
        var pipe = new ProblemMiddleware(async c =>
        {
            abort.CancelAfter(TimeSpan.FromMilliseconds(200));
            await db.Database.ExecuteSqlRawAsync("WAITFOR DELAY '00:00:04'", c.RequestAborted);
        }, log);
        await pipe.InvokeAsync(context);
        Assert.True(abort.IsCancellationRequested);
        Assert.Equal(0, body.Length);
        Assert.Equal(0, log.Errors);
    }
}
