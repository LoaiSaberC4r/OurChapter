using System.IO.Compression;
using System.Text.Json;
using OurChapter.Application.Publishing;
using OurChapter.Infrastructure.Media;
using QRCoder;
using Publisher = OurChapter.Application.Publishing.Publishing;
namespace OurChapter.Infrastructure.Publishing;

internal sealed class Encoder(IConfiguration config) : IQrEncoder
{
    public Stream Encode(Guid id, int scale, string? color)
    {
        var root = new Uri(config["PublicOrigin"] ?? throw new InvalidOperationException("Set PublicOrigin"));
        Require(root.Scheme == "https" && root.UserInfo.Length == 0);
        var address = new Uri(root, "/api/v1/qr/" + id);
        using var data = QRCodeGenerator.GenerateQrCode(address.AbsoluteUri, QRCodeGenerator.ECCLevel.Q);
        using var png = new PngByteQRCode(data);
        return new MemoryStream(png.GetGraphic(scale, Convert.FromHexString((color ?? "#000000")[1..]), new byte[] { 255, 255, 255 }, true), false);
    }
}
public sealed class ExportJob(OurChapterDbContext db, Access access, Actor actor, TimeProvider clock, PrivateStorage files, PrintRenderer renderer) : StagedJob(files)
{
    private string? warning;
    private bool prepared;
    public override string Kind => "export";
    private async Task<bool> Allowed(Publication item, CancellationToken ct) =>
        item.Until > clock.GetUtcNow() && await access.Bind(item.UserId, item.Session, ct) &&
        (item.SpaceId == null || actor.Tenant == item.SpaceId) && await Publisher.Available(db, item.SpaceId, item.Kind, item.Target, ct);
    private IQueryable<Publication> Current(Job job) => db.Publications.Where(x => x.Id == job.Target &&
        x.UserId == job.UserId && x.SpaceId == job.SpaceId && x.State == "queued");

    public override async Task Run(Job job, CancellationToken ct)
    {
        prepared = false;
        warning = null;
        var item = await Current(job).AsNoTracking().SingleOrDefaultAsync(ct);
        if (item == null || !await Allowed(item, ct)) return;
        var temp = Stage(item.Kind == "pdf" ? "pdf" : "zip");
        if (item.Kind == "pdf")
        {
            var json = await db.Revisions.Where(x => x.BookId == item.Target && x.Number == item.Revision && x.SpaceId == item.SpaceId)
                .Select(x => x.Snapshot).SingleAsync(ct);
            var options = JsonSerializer.Deserialize<PrintSettings>(item.Options)!;
            warning = await renderer.Render(Design.Parse(json), options, Files.FilePath(temp, "tmp"), ct);
        }
        else await Package(item, temp, ct);
        prepared = true;
    }

    public override async Task<bool> Complete(Job job, CancellationToken ct)
    {
        var item = await Current(job).SingleOrDefaultAsync(ct);
        if (item == null) return false;
        if (!prepared || !await Allowed(item, ct))
        {
            item.Revoke();
            return false;
        }
        item.Complete(warning);
        db.Notices.Add(new Notice { UserId = item.UserId, Kind = "export", SpaceId = item.SpaceId ?? Guid.Empty, Source = item.Id, At = clock.GetUtcNow() });
        return true;
    }

    private async Task Package(Publication item, Guid temp, CancellationToken ct)
    {
        await using var output = Files.Create(temp, "tmp");
        await using var zip = new ZipArchive(output, ZipArchiveMode.Create, true);
        async Task Write<T>(string name, T data)
        {
            await using var entry = await zip.CreateEntry(name + ".json").OpenAsync(ct);
            await JsonSerializer.SerializeAsync(entry, data, cancellationToken: ct);
        }
        if (item.Kind == "activity")
        {
            await Write("activities", Governance.SharedActivity.Visible(db, actor).OrderBy(a => a.At).ThenBy(a => a.Id)
                .Select(a => new { a.Id, a.Target, a.UserId, a.ResourceType, Code = a.Action.Substring(40), a.ResourceVersion, a.Fields, a.At }).AsAsyncEnumerable());
            await Write("manifest", new { schema = 1, item.Kind, created = clock.GetUtcNow() });
            return;
        }
        var ids = new HashSet<Guid>();
        var personal = item.Kind == "personal";
        if (personal)
        {
            await Write("profile", await db.Users.Where(x => x.Id == actor.User).Select(x => new { x.Id, x.Email, x.DisplayName, x.Zone, x.Language, x.NotifyEmail }).SingleAsync(ct));
            await Write("security", db.Audits.Where(x => x.UserId == actor.User && x.SpaceId == null && !x.Action.StartsWith("admin.")).Select(x => new { x.Action, x.At }).AsAsyncEnumerable());
        }
        else
        {
            var memories = db.Memories.AsNoTracking().Where(x => x.SpaceId == actor.Space && x.Deleted == null);
            if (item.Kind == "memory") memories = memories.Where(x => x.Id == item.Target);
            if (item.Kind == "category") memories = memories.Where(x => x.Categories.Any(c => c.CategoryId == item.Target));
            var categoryIds = new HashSet<Guid>();
            await foreach (var x in memories.Include(x => x.Photos).Include(x => x.Categories).AsSplitQuery().AsAsyncEnumerable().WithCancellation(ct))
            {
                ids.UnionWith(x.Photos.Select(p => p.AssetId)); ids.UnionWith(x.Extras);
                categoryIds.UnionWith(x.Categories.Select(c => c.CategoryId));
                await Write("memories/" + x.Id, new
                {
                    x.Id,
                    x.Title,
                    x.Date,
                    x.Primary,
                    x.Location,
                    x.Description,
                    x.Tags,
                    x.Links,
                    x.Extras,
                    x.Creator,
                    x.Created,
                    x.LastEditor,
                    x.Updated,
                    Photos = x.Photos.OrderBy(p => p.Position).Select(p => p.AssetId),
                    Categories = x.Categories.Select(c => c.CategoryId)
                });
            }
            if (item.Kind == "category") categoryIds.Add(item.Target!.Value);
            var categories = db.Categories.AsNoTracking().Where(x => x.SpaceId == actor.Space && x.Deleted == null);
            if (item.Kind != "world") categories = categories.Where(x => categoryIds.Contains(x.Id));
            ids.UnionWith(await categories.Where(c => c.Image != null).Select(c => c.Image!.Value).ToListAsync(ct));
            await Write("categories", categories.Select(x => new { x.Id, x.Name, x.Arabic, x.Position, x.Image, x.Icon, x.Description, x.Color, x.Hidden }).AsAsyncEnumerable());
            if (item.Kind == "world")
            {
                await Write("space", await db.Spaces.Where(s => s.Id == actor.Space).Select(s => new
                {
                    s.Id,
                    s.Name,
                    s.PhotoId,
                    s.Story,
                    s.Since,
                    s.Engagement,
                    s.Wedding,
                    s.SpecialDate,
                    s.Theme,
                    s.Color
                }).SingleAsync(ct));
                var books = db.Books.AsNoTracking().Where(x => x.SpaceId == actor.Space && x.Deleted == null).OrderBy(x => x.Id);
                for (var offset = 0; ; offset += 8)
                {
                    var batch = await books.Skip(offset).Take(8).ToListAsync(ct);
                    if (batch.Count == 0) break;
                    foreach (var book in batch)
                    {
                        await Write("books/" + book.Id, await Application.Books.Studio.AvailableDesign(db, actor.Space, Design.Parse(book.Snapshot), ct));
                        var after = 0;
                        while (true)
                        {
                            var revisions = await db.Revisions.AsNoTracking().Where(r => r.SpaceId == actor.Space &&
                                r.BookId == book.Id && r.Number > after).OrderBy(r => r.Number).Take(4).ToListAsync(ct);
                            if (revisions.Count == 0) break;
                            foreach (var revision in revisions)
                            {
                                var design = await Application.Books.Studio.AvailableDesign(db, actor.Space, Design.Parse(revision.Snapshot), ct);
                                await Write($"revisions/{book.Id}/{revision.Number}", new { revision.Number, revision.Action, design });
                                after = revision.Number;
                            }
                        }
                    }
                }
            }
        }
        var assets = db.Assets.AsNoTracking().Where(x => x.State == "ready" && x.Deleted == null);
        assets = personal ? assets.Where(x => x.UserId == actor.User && x.Scope == "personal") :
            assets.Where(x => x.SpaceId == item.SpaceId && x.Scope == "shared");
        if (item.Kind is "memory" or "category") assets = assets.Where(x => ids.Contains(x.Id));
        var manifest = new List<object>();
        // Check the originating session during long transfers without nesting readers on the EF connection.
        var assetQuery = assets.OrderBy(a => a.Id);
        for (var offset = 0; ; offset += 64)
        {
            var batch = await assetQuery.Skip(offset).Take(64).ToListAsync(ct);
            if (batch.Count == 0) break;
            foreach (var asset in batch)
            {
                Require(await Allowed(item, ct), "auth.denied", 403);
                var path = "originals/" + asset.Id;
                await using var src = Files.Read(asset.Id, "original");
                await using var dst = await zip.CreateEntry(path, CompressionLevel.NoCompression).OpenAsync(ct);
                var buffer = new byte[128 * 1024];
                int n;
                long transferred = 0;
                while ((n = await src.ReadAsync(buffer, ct)) > 0)
                {
                    if (transferred >= 8 * 1024 * 1024)
                    {
                        Require(await Allowed(item, ct), "auth.denied", 403);
                        transferred = 0;
                    }
                    await dst.WriteAsync(buffer.AsMemory(0, n), ct);
                    transferred += n;
                }
                manifest.Add(new { asset.Id, path, asset.Mime, asset.Size, asset.Digest, asset.Captured, asset.Seconds, asset.Voice });
            }
        }
        await Write("manifest", new { schema = 1, item.Kind, item.Target, originals = manifest, created = clock.GetUtcNow() });
    }
}
