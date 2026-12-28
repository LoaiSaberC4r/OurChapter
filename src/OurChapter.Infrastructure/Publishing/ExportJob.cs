using System.IO.Compression;
using System.Security.Cryptography;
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
        var address = new Uri(root, "/qr/" + id);
        using var data = QRCodeGenerator.GenerateQrCode(address.AbsoluteUri, QRCodeGenerator.ECCLevel.Q);
        using var png = new PngByteQRCode(data);
        var bytes = png.GetGraphic(scale, Convert.FromHexString((color ?? "#000000")[1..]), new byte[] { 255, 255, 255 }, true);
        return new MemoryStream(bytes, 0, bytes.Length, writable: false, publiclyVisible: true);
    }
}
public sealed class ExportJob(OurChapterDbContext db, Access access, Actor actor, TimeProvider clock, IPrivateVolume files, PrintRenderer renderer) : StagedJob(files)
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
            var design = await Application.Books.RevisionHistory.Read(db, item.SpaceId!.Value, item.Target!.Value, item.Revision!.Value, json, ct);
            warning = await renderer.Render(design, options, Files.FilePath(temp, "tmp"), ct);
        }
        else await Package(job, item, temp, ct);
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
        var isPreview = item.Kind == "pdf" && !string.IsNullOrEmpty(item.Options) &&
            (JsonSerializer.Deserialize<PrintSettings>(item.Options)?.Preview == true);
        if (!isPreview)
            db.Notices.Add(new Notice { UserId = item.UserId, Kind = "export", SpaceId = item.SpaceId ?? Guid.Empty, Source = item.Id, At = clock.GetUtcNow() });
        return true;
    }

    private async Task Package(Job job, Publication item, Guid temp, CancellationToken ct)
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
            Guid? lastMemory = null;
            while (true)
            {
                var group = await memories.Where(m => lastMemory == null || m.Id.CompareTo(lastMemory.Value) > 0)
                    .OrderBy(m => m.Id).Take(128).Include(m => m.Photos).Include(m => m.Categories)
                    .AsSplitQuery().ToListAsync(ct);
                foreach (var x in group)
                {
                    if (item.Kind != "world")
                    {
                        ids.UnionWith(x.Photos.Select(p => p.AssetId)); ids.UnionWith(x.Extras);
                        categoryIds.UnionWith(x.Categories.Select(c => c.CategoryId));
                    }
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
                if (group.Count < 128) break;
                lastMemory = group[^1].Id;
            }
            if (item.Kind == "category") categoryIds.Add(item.Target!.Value);
            var categories = db.Categories.AsNoTracking().Where(x => x.SpaceId == actor.Space && x.Deleted == null);
            if (item.Kind != "world") categories = categories.Where(x => categoryIds.Contains(x.Id));
            if (item.Kind != "world")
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
                var books = db.Books.AsNoTracking().Where(x => x.SpaceId == actor.Space && x.Deleted == null);
                Guid? cursor = null;
                while (true)
                {
                    var batch = await books.Where(b => cursor == null || b.Id.CompareTo(cursor.Value) > 0)
                        .OrderBy(b => b.Id).Take(4).ToListAsync(ct);
                    if (batch.Count == 0) break;
                    var designs = new Design[batch.Count];
                    for (var i = 0; i < batch.Count; i++)
                        designs[i] = await Application.Books.Studio.LoadDesign(db, actor.Space, batch[i], ct);
                    var visible = await Application.Books.Studio.AvailableDesigns(db, actor.Space, designs, ct);
                    for (int i = 0; i < batch.Count; i++)
                    {
                        var book = batch[i];
                        await Write("books/" + book.Id, visible[i]);
                        var replay = new Application.Books.RevisionHistory.Replay();
                        var after = 0;
                        while (true)
                        {
                            var revisions = await db.Revisions.AsNoTracking().Where(r => r.SpaceId == actor.Space &&
                                r.BookId == book.Id && r.Number > after && r.Number <= book.Version)
                                .OrderBy(r => r.Number).Select(r => new { r.Number, r.Action, r.Snapshot }).Take(4).ToListAsync(ct);
                            if (revisions.Count == 0) break;
                            var snapshots = await Application.Books.Studio.AvailableDesigns(db, actor.Space,
                                revisions.Select(r => replay.Add(r.Number, r.Snapshot)).ToArray(), ct);
                            for (int j = 0; j < revisions.Count; j++)
                            {
                                var revision = revisions[j];
                                await Write($"revisions/{book.Id}/{revision.Number}", new { revision.Number, revision.Action, design = snapshots[j] });
                                after = revision.Number;
                            }
                            if (revisions.Count < 4 || after == book.Version) break;
                        }
                        cursor = book.Id;
                    }
                    if (batch.Count < 4) break;
                }
            }
        }
        var assets = db.Assets.AsNoTracking().Where(x => x.State == "ready" && x.Deleted == null);
        assets = personal ? assets.Where(x => x.UserId == actor.User && x.Scope == "personal") :
            assets.Where(x => x.SpaceId == item.SpaceId && x.Scope == "shared");
        if (item.Kind is "memory" or "category") assets = assets.Where(x => ids.Contains(x.Id));
        var manifest = new List<object>();
        // Re-evaluate the requester, job, publication and this original in one
        // query per transfer boundary. Never rely on the preceding batch alone.
        async Task Check(Guid id)
        {
            var now = clock.GetUtcNow();
            Require(await Current(job).AnyAsync(p => p.Until > now && p.Session == item.Session &&
                db.Jobs.Any(j => j.Id == job.Id && j.Lease == job.Lease && j.Due > now && !j.CancelRequested && !j.Done && !j.Failed) &&
                db.Users.Any(u => u.Id == p.UserId && !u.Suspended && !u.ErasureRequested && u.EmailConfirmed) &&
                db.Sessions.Any(s => s.Id == p.Session && s.UserId == p.UserId && !s.Revoked && s.Until > now) &&
                (p.SpaceId == null || db.Members.Any(m => m.SpaceId == p.SpaceId && m.UserId == p.UserId &&
                    db.Spaces.Any(s => s.Id == m.SpaceId && !s.Restricted))) &&
                (p.Kind != "memory" || db.Memories.Any(m => m.Id == p.Target && m.SpaceId == p.SpaceId && m.Deleted == null)) &&
                (p.Kind != "category" || db.Categories.Any(c => c.Id == p.Target && c.SpaceId == p.SpaceId && c.Deleted == null)) &&
                assets.Any(a => a.Id == id), ct), "auth.denied", 403);
        }
        var buffer = new byte[128 * 1024];
        Guid? last = null;
        while (true)
        {
            var batch = await assets.Where(a => last == null || a.Id.CompareTo(last.Value) > 0).OrderBy(a => a.Id)
                .Select(a => new { a.Id, a.Mime, a.Size, a.Digest, a.Captured, a.Seconds, a.Voice }).Take(64).ToListAsync(ct);
            if (batch.Count == 0) break;
            foreach (var asset in batch)
            {
                await Check(asset.Id);
                var path = "originals/" + asset.Id;
                await using var src = Files.Read(asset.Id, "original");
                await using var dst = await zip.CreateEntry(path, CompressionLevel.NoCompression).OpenAsync(ct);
                using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                Require(src.Length == asset.Size, "media.corrupt");
                int n;
                long transferred = 0;
                while ((n = await src.ReadAsync(buffer, ct)) > 0)
                {
                    if (transferred >= 8 * 1024 * 1024)
                    {
                        await Check(asset.Id);
                        transferred = 0;
                    }
                    digest.AppendData(buffer, 0, n);
                    await dst.WriteAsync(buffer.AsMemory(0, n), ct);
                    transferred += n;
                }
                Require(asset.Digest == null || Convert.ToHexString(digest.GetHashAndReset()) == asset.Digest, "media.corrupt");
                manifest.Add(new { asset.Id, path, asset.Mime, asset.Size, asset.Digest, asset.Captured, asset.Seconds, asset.Voice });
                last = asset.Id;
            }
            if (batch.Count < 64) break;
        }
        await Write("manifest", new { schema = 1, item.Kind, item.Target, originals = manifest, created = clock.GetUtcNow() });
    }
}
