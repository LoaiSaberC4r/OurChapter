using System.Text.Json;
using OurChapter.Application.Governance;
namespace OurChapter.Application.Library;

public sealed record ImportEntry(Guid Id, MemoryContent Content);
public sealed record ImportFile(Guid Key, string Mime, long Size, string Digest, Chunk[] Chunks, bool Voice = false);
public sealed record ImportCategory(Guid Id, string Name, string? Arabic);
public sealed record ImportManifest(int Schema, ImportEntry[] Memories, ImportFile[] Files, ImportCategory[]? Categories = null);
public sealed record SuggestedGroup(DateOnly Date, Guid[] Memories);
public sealed record PreviewFile(Guid Key, string Mime, long Size, Guid? Duplicate);
public sealed record ImportPreview(Guid Id, int Version, ImportEntry[] Memories, PreviewFile[] Media, Dictionary<Guid, Guid> Mappings,
    Dictionary<Guid, Guid> SuggestedMappings, SuggestedGroup[] Groups, Dictionary<Guid, string> Issues);
public sealed record ImportDecision(Guid Source, string? Title = null, DateOnly? Date = null, Guid? Primary = null);
public sealed record ConfirmImport(Guid Preview, Guid Operation, int Version, Dictionary<Guid, Guid> Mappings,
    ImportDecision[] Items, bool ReuseDuplicates) : ICommand;
public sealed record ImportMapping(int Version, Dictionary<Guid, Guid> Mappings);
public sealed record ReverseImport(Guid Id, Guid Operation) : ICommand;
public interface IImportReader
{
    Task<Receipt> Preview(Guid operation, string format, Stream input, CancellationToken ct);
}
public sealed class Imports(IStore db, Actor actor, Operations operations, TimeProvider clock, Memories memories,
    Recovery recovery, StorageLimits limits) : IHandler<ConfirmImport, Receipt>, IHandler<ReverseImport, Receipt>
{
    private async Task<Operation> PreviewRow(Guid id, CancellationToken ct)
    {
        var row = await operations.Get(id, "preview", ct);
        Require(row.Expires > clock.GetUtcNow(), "import.expired", 409);
        return row;
    }
    private static ImportManifest Parse(Operation row) => JsonSerializer.Deserialize<ImportManifest>(row.Output!)!;
    public async Task<ImportPreview> Preview(Guid previewId, CancellationToken ct)
    {
        var row = await PreviewRow(previewId, ct);
        var data = Parse(row);
        var hashes = data.Files.Select(f => f.Digest).ToArray();
        var media = await db.Assets.Where(a => a.SpaceId == actor.Space && a.Scope == "shared" && a.Deleted == null &&
            a.State == "ready" && hashes.Contains(a.Digest!)).OrderBy(a => a.Id).Select(a => new { a.Id, a.Digest, a.Mime, a.Voice }).ToListAsync(ct);
        var files = data.Files.Select(f => new PreviewFile(f.Key, f.Mime, f.Size,
            media.FirstOrDefault(a => a.Digest == f.Digest && a.Mime == f.Mime && a.Voice == f.Voice)?.Id)).ToArray();
        var categories = await db.Categories.AsNoTracking().Where(c => c.SpaceId == actor.Space && c.Deleted == null && !c.Hidden)
            .Select(c => new ImportCategory(c.Id, c.Name, c.Arabic)).ToArrayAsync(ct);
        var suggestions = new Dictionary<Guid, Guid>();
        var source = (data.Categories ?? []).ToDictionary(c => c.Id);
        foreach (var id in data.Memories.SelectMany(e => e.Content.Categories).Distinct())
        {
            if (categories.Any(c => c.Id == id)) suggestions[id] = id;
            else if (source.TryGetValue(id, out var label))
            {
                var matches = categories.Where(c => SearchText.Key(c.Name) == SearchText.Key(label.Name) ||
                    c.Arabic != null && label.Arabic != null && SearchText.Key(c.Arabic) == SearchText.Key(label.Arabic)).Take(2).ToArray();
                if (matches.Length == 1) suggestions[id] = matches[0].Id;
            }
        }
        var issues = new Dictionary<Guid, string>();
        foreach (var entry in data.Memories)
            try { entry.Content.Validate(); }
            catch (Rule rule) { issues.Add(entry.Id, rule.Code); }
        var groups = data.Memories.Where(e => e.Content.Date != default).GroupBy(e => e.Content.Date).OrderBy(g => g.Key)
            .Select(g => new SuggestedGroup(g.Key, g.Select(e => e.Id).ToArray())).ToArray();
        return new(row.Id, row.Version, data.Memories, files,
            row.Parameters == null ? [] : JsonSerializer.Deserialize<Dictionary<Guid, Guid>>(row.Parameters)!, suggestions, groups, issues);
    }
    private async Task CheckMappings(Dictionary<Guid, Guid> mappings, CancellationToken ct)
    {
        Require(mappings is { Count: <= 500 });
        var categories = mappings.Values.Distinct().ToArray();
        Require(await db.Categories.CountAsync(c => c.SpaceId == actor.Space && c.Deleted == null && categories.Contains(c.Id), ct) ==
            categories.Length, "categories.invalid");
    }
    public async Task<Receipt> Map(Guid id, ImportMapping input, CancellationToken ct)
    {
        var row = await PreviewRow(id, ct);
        await CheckMappings(input.Mappings, ct);
        row.Map(input.Version, JsonSerializer.Serialize(input.Mappings));
        return new(id, row.Version);
    }
    public async Task<Receipt> Handle(ConfirmImport request, CancellationToken ct)
    {
        var (run, replay) = await operations.Start(request.Operation, "import", request, ct, true);
        if (replay) return new(run.Id);
        var preview = await PreviewRow(request.Preview, ct);
        preview.Expect(request.Version);
        Require(preview.Result == null && request.Items is { Length: > 0 and <= 500 } &&
            request.Items.All(x => x != null) && request.Items.DistinctBy(x => x.Source).Count() == request.Items.Length, "import.selection", 409);
        await CheckMappings(request.Mappings, ct);
        var source = Parse(preview);
        var entries = source.Memories.ToDictionary(e => e.Id);
        var chosen = request.Items.Select(i => Found(entries.GetValueOrDefault(i.Source))).ToArray();
        var needed = chosen.SelectMany(e => e.Content.Photos.Concat(e.Content.Extras ?? [])).Distinct().ToHashSet();
        var remap = new Dictionary<Guid, Guid>();
        var media = new List<Guid>();
        var hashes = source.Files.Where(f => needed.Contains(f.Key)).Select(f => f.Digest).Distinct().ToArray();
        var matches = await db.Assets.AsNoTracking().Where(a => a.SpaceId == actor.Space && a.Scope == "shared" &&
            a.State == "ready" && a.Deleted == null && hashes.Contains(a.Digest!)).OrderBy(a => a.Id)
            .Select(a => new { a.Id, a.Mime, a.Digest, a.Voice }).ToListAsync(ct);
        var byHash = matches.GroupBy(a => (a.Mime, a.Digest!, a.Voice)).ToDictionary(g => g.Key, g => g.First().Id);
        foreach (var f in source.Files.Where(f => needed.Contains(f.Key)))
        {
            if (byHash.TryGetValue((f.Mime, f.Digest, f.Voice), out var existing))
            {
                Require(request.ReuseDuplicates, "import.duplicate", 409);
                remap.Add(f.Key, existing);
                continue;
            }
            var a = Asset.Start(actor.User, actor.Space, "shared", f.Mime, f.Size, clock.GetUtcNow(), f.Voice);
            Require(a.Size <= limits.Limit(a.Kind), "media.limit", 413);
            foreach (var part in f.Chunks)
            {
                a.Append(part.Offset, part.Size, clock.GetUtcNow());
                db.Chunks.Add(new Chunk { AssetId = a.Id, Offset = part.Offset, Size = part.Size, Key = part.Key, Hash = part.Hash });
            }
            Require(a.State == "processing");
            db.Assets.Add(a);
            db.Jobs.Add(new Job
            {
                Kind = "media",
                UserId = actor.User,
                SpaceId = actor.Space,
                SessionId = actor.Session,
                Target = a.Id,
                Due = clock.GetUtcNow()
            });
            remap.Add(f.Key, a.Id);
            media.Add(a.Id);
            byHash[(f.Mime, f.Digest, f.Voice)] = a.Id;
        }
        var local = needed.Except(remap.Keys).ToArray();
        await Assets.RequireReady(db, actor.Space, local, null, ct);
        Guid Resolve(Guid id) => remap.GetValueOrDefault(id, id);
        foreach (var decision in request.Items)
        {
            var sourceContent = entries[decision.Source].Content;
            var primary = decision.Primary ?? sourceContent.Primary;
            var content = sourceContent with
            {
                Title = decision.Title ?? sourceContent.Title,
                Date = decision.Date ?? sourceContent.Date,
                Photos = sourceContent.Photos.Select(Resolve).Distinct().ToArray(),
                Primary = primary.HasValue ? Resolve(primary.Value) : null,
                Extras = sourceContent.Extras?.Select(Resolve).Distinct().ToArray(),
                Categories = sourceContent.Categories.Select(c => request.Mappings.GetValueOrDefault(c)).Distinct().ToArray()
            };
            content.Validate();
            db.OperationItems.Add(new OperationItem
            {
                Source = decision.Source,
                SpaceId = actor.Space,
                OperationId = run.Id,
                Input = JsonSerializer.Serialize(content)
            });
        }
        foreach (var id in entries.Keys.Except(request.Items.Select(item => item.Source)))
        {
            var skipped = new OperationItem { Source = id, SpaceId = actor.Space, OperationId = run.Id };
            skipped.Record("skipped");
            db.OperationItems.Add(skipped);
        }
        run.Publish(JsonSerializer.Serialize(media));
        preview.Finish(run.Id, 1);
        operations.Enqueue(run);
        return new(run.Id);
    }
    public async Task<Receipt> Handle(ReverseImport request, CancellationToken ct)
    {
        var (reverse, replay) = await operations.Start(request.Operation, "reverse", request, ct, true);
        if (!replay)
        {
            await operations.Get(request.Id, "import", ct);
            Require(await db.Jobs.AnyAsync(j => j.Target == request.Id && j.Kind == "import" && j.SpaceId == actor.Space &&
                (j.Done || j.Failed), ct), "conflict", 409);
            var imported = await db.OperationItems.Where(i => i.SpaceId == actor.Space && i.OperationId == request.Id &&
                i.Outcome == "succeeded").ToListAsync(ct);
            foreach (var item in imported) db.OperationItems.Add(new OperationItem
            {
                SpaceId = actor.Space,
                OperationId = reverse.Id,
                Source = item.Result!.Value,
                Expected = item.ResultVersion!.Value
            });
            operations.Enqueue(reverse);
        }
        return new(reverse.Id);
    }
    public async Task<Receipt> Apply(OperationItem item, CancellationToken ct)
    {
        if (item.Input == null)
        {
            var key = item.Source.ToString();
            Require(!await db.Capsules.AnyAsync(c => c.SpaceId == actor.Space && c.Contents.Contains(key), ct) &&
                !await db.Revisions.AnyAsync(r => r.SpaceId == actor.Space && r.Snapshot.Contains(key), ct) &&
                !await db.Interactions.AnyAsync(i => i.SpaceId == actor.Space && i.Target == item.Source, ct), "dependency", 409);
            return await recovery.DeleteCore(new("memory", item.Source, item.Expected), ct);
        }
        var data = JsonSerializer.Deserialize<MemoryContent>(item.Input)!;
        var ids = data.Photos.Concat(data.Extras ?? []).ToArray();
        var duplicates = await db.Assets.Where(a => a.SpaceId == actor.Space && a.Scope == "shared" && ids.Contains(a.Id) &&
            a.State == "duplicate" && a.DuplicateOf.HasValue).ToDictionaryAsync(x => x.Id, x => x.DuplicateOf!.Value, ct);
        Guid Resolve(Guid id) => duplicates.GetValueOrDefault(id, id);
        return await memories.Handle(new SaveMemory(null, 0, data with
        {
            Photos = data.Photos.Select(Resolve).Distinct().ToArray(),
            Primary = data.Primary.HasValue ? Resolve(data.Primary.Value) : null,
            Extras = data.Extras?.Select(Resolve).Distinct().ToArray()
        }), ct);
    }
}
