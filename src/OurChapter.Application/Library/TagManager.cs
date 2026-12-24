namespace OurChapter.Application.Library;

public sealed record TagChange(Guid Id, int Version, string? Name = null, Guid? MergeInto = null, int? TargetVersion = null) : ICommand;
public sealed record TagView(Guid Id, string Name, int Version, int Uses);
public sealed class TagManager(IStore db, Actor actor, TimeProvider clock) : IHandler<TagChange, Receipt>
{
    internal static async Task Sync(IStore store, Memory memory, Guid user, DateTimeOffset now, CancellationToken ct)
    {
        var space = memory.SpaceId;
        var names = memory.Tags.Select(SearchText.Key).ToArray();
        var known = await store.Tags.Where(t => t.SpaceId == space && names.Contains(t.Normalized)).ToDictionaryAsync(t => t.Normalized, ct);
        var links = await store.MemoryTags.Where(t => t.SpaceId == space && t.MemoryId == memory.Id).ToListAsync(ct);
        var keep = new HashSet<Guid>();
        foreach (var name in memory.Tags)
        {
            if (!known.TryGetValue(SearchText.Key(name), out var tag))
            {
                tag = Tag.Create(space, name, user, now);
                store.Tags.Add(tag);
            }
            keep.Add(tag.Id);
            if (!links.Any(x => x.TagId == tag.Id)) store.MemoryTags.Add(new(space, memory.Id, tag.Id));
        }
        store.MemoryTags.RemoveRange(links.Where(x => !keep.Contains(x.TagId)));
    }
    public Task<List<TagView>> List(string? prefix, Guid? id, int offset, CancellationToken ct)
    {
        var key = SearchText.Key(prefix ?? "");
        return db.Tags.AsNoTracking().Where(t => t.SpaceId == actor.Space && (id == null || t.Id == id) && t.Normalized.StartsWith(key))
            .Select(t => new
            {
                t.Id,
                t.Name,
                t.Version,
                Uses = db.MemoryTags.Count(l => l.SpaceId == actor.Space && l.TagId == t.Id &&
                db.Memories.Any(m => m.SpaceId == actor.Space && m.Id == l.MemoryId && m.Deleted == null))
            })
            .Where(t => t.Uses > 0).OrderBy(t => t.Name).ThenBy(t => t.Id).Skip(Math.Max(offset, 0)).Take(50)
            .Select(t => new TagView(t.Id, t.Name, t.Version, t.Uses)).ToListAsync(ct);
    }
    public async Task<Receipt> Handle(TagChange change, CancellationToken ct)
    {
        var tags = db.Tags.Where(t => t.SpaceId == actor.Space);
        var source = Found(await tags.SingleOrDefaultAsync(t => t.Id == change.Id, ct));
        source.Expect(change.Version);
        var old = source.Normalized;
        Tag? target = null;
        if (change.MergeInto.HasValue)
        {
            Require(change.MergeInto != source.Id && change.Name == null);
            target = Found(await tags.SingleOrDefaultAsync(t => t.Id == change.MergeInto, ct));
            target.Expect(change.TargetVersion ?? 0);
        }
        else if (change.Name != null)
        {
            source.Rename(change.Version, change.Name);
            Require(!await tags.AnyAsync(t => t.Id != source.Id && t.Normalized == source.Normalized, ct), "conflict", 409);
            target = source;
        }
        var all = db.MemoryTags.Where(l => l.SpaceId == actor.Space);
        var now = clock.GetUtcNow();
        Guid? after = null;
        while (true)
        {
            var links = await all.Where(l => l.TagId == source.Id && (after == null || l.MemoryId.CompareTo(after.Value) > 0))
                .OrderBy(l => l.MemoryId).Take(100).ToListAsync(ct);
            if (links.Count == 0) break;
            var ids = links.Select(l => l.MemoryId).ToArray();
            HashSet<Guid> existing = change.MergeInto == null ? [] :
                await all.Where(l => l.TagId == change.MergeInto && ids.Contains(l.MemoryId)).Select(l => l.MemoryId).ToHashSetAsync(ct);
            foreach (var memory in await db.Memories.Where(m => m.SpaceId == actor.Space && ids.Contains(m.Id)).ToListAsync(ct))
            {
                var values = memory.Tags.Where(t => SearchText.Key(t) != old);
                if (target != null) values = values.Append(target.Name);
                memory.ChangeTags(values.DistinctBy(SearchText.Key).ToArray(), actor.User, now);
                if (change.MergeInto.HasValue && !existing.Contains(memory.Id)) db.MemoryTags.Add(new(actor.Space, memory.Id, target!.Id));
            }
            if (target != source) db.MemoryTags.RemoveRange(links);
            after = links[^1].MemoryId;
            await db.FlushTagBatch(ct);
            if (links.Count < 100) break;
        }
        if (target != source) db.Tags.Remove(source);
        return new(target?.Id ?? source.Id, target?.Version ?? source.Version);
    }
}
