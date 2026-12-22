using OurChapter.Application;
using OurChapter.Infrastructure;

namespace OurChapter.Api;

internal sealed class ProtectedDownload(Download file) : IResult
{
    public async Task ExecuteAsync(HttpContext context)
    {
        var actor = context.RequestServices.GetRequiredService<Actor>();
        var access = context.RequestServices.GetRequiredService<Access>();
        var tenant = actor.Tenant;
        async Task<bool> Eligible(CancellationToken ct) =>
            await access.Bind(actor.User, actor.Session, ct) && actor.Tenant == tenant &&
            (file.Eligible == null || await file.Eligible(ct));
        await using var stream = new CheckedReadStream(file.Stream, Eligible);
        try
        {
            await Results.Stream(stream, file.ContentType, file.FileName, enableRangeProcessing: true).ExecuteAsync(context);
        }
        catch (UnauthorizedAccessException) { context.Abort(); }
    }
}

public sealed class CheckedReadStream(Stream inner, Func<CancellationToken, Task<bool>> eligible) : Stream
{
    private int remaining;
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
    {
        if (remaining == 0)
        {
            if (!await eligible(ct)) throw new UnauthorizedAccessException();
            remaining = 256 * 1024;
        }
        var count = await inner.ReadAsync(buffer[..Math.Min(remaining, buffer.Length)], ct);
        remaining -= count;
        return count;
    }
    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) =>
        ReadAsync(buffer.AsMemory(offset, count), ct).AsTask();
    public override bool CanRead => true;
    public override bool CanSeek => inner.CanSeek;
    public override bool CanWrite => false;
    public override long Length => inner.Length;
    public override long Position { get => inner.Position; set { inner.Position = value; remaining = 0; } }
    public override long Seek(long offset, SeekOrigin origin) { remaining = 0; return inner.Seek(offset, origin); }
    public override void Flush() { }
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    protected override void Dispose(bool disposing)
    {
        if (disposing) inner.Dispose();
        base.Dispose(disposing);
    }
}
