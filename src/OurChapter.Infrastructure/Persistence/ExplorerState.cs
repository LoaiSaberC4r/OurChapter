using Microsoft.Extensions.Caching.Memory;
using OurChapter.Application.Library;

namespace OurChapter.Infrastructure.Persistence;

internal sealed class ExplorerCache : IDisposable
{
    internal sealed record Entry(Guid Session, Explore Filter, DateTimeOffset Until);
    internal MemoryCache Entries { get; } = new(new MemoryCacheOptions { SizeLimit = 1024 });
    // A reload can span several login sessions. Invalidate this account's
    // transient handles on explicit logout even if a prior session issued them.
    public void Forget(Guid user)
    {
        foreach (var key in Entries.Keys.OfType<(Guid User, Guid Space, Guid Id)>())
            if (key.User == user) Entries.Remove(key);
    }
    public void Dispose() => Entries.Dispose();
}

internal sealed class ExplorerState(ExplorerCache cache, Actor actor, OurChapterDbContext db, TimeProvider clock) : IExplorerState
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(30);

    public Receipt Remember(Explore filter)
    {
        Require(filter.Search?.Length is null or <= 2048 && filter.Location?.Length is null or <= 1024 &&
            filter.Tag?.Length is null or <= 256 && filter.Categories?.Length is null or <= 100 &&
            filter.Tags?.Length is null or <= 100 && filter.View is "gallery" or "book" or "timeline" or "category" &&
            filter.Sort is null or "newest" or "oldest" or "title" or "created" &&
            filter.Favorite is null or "personal" or "shared" &&
            filter.MediaType is null or "photo" or "video" or "voice" or "audio" or "attachment" &&
            filter.Offset >= 0 && filter.Limit is >= 1 and <= 100 &&
            !(filter.From > filter.Until || filter.ModifiedFrom > filter.ModifiedUntil));
        var id = Guid.NewGuid();
        var key = (actor.User, actor.Space, id);
        cache.Entries.Set(key, new ExplorerCache.Entry(actor.Session, filter, clock.GetUtcNow() + Lifetime),
            new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = Lifetime, Size = 1 });
        Require(cache.Entries.TryGetValue(key, out _), "unavailable", 503);
        return new(id);
    }

    public async Task<Explore> Restore(Guid id, CancellationToken ct)
    {
        var key = (actor.User, actor.Space, id);
        var entry = Found(cache.Entries.Get<ExplorerCache.Entry>(key));
        var now = clock.GetUtcNow();
        // A refresh may require a fresh login. Both leases must still be valid.
        if (entry.Until <= now || !await db.Sessions.AnyAsync(s => s.Id == entry.Session &&
            s.UserId == actor.User && !s.Revoked && s.Until > now, ct))
        {
            cache.Entries.Remove(key);
            throw new Rule("missing", 404);
        }
        Require(ReferenceEquals(entry, cache.Entries.Get<ExplorerCache.Entry>(key)), "missing", 404);
        return entry.Filter;
    }
}
