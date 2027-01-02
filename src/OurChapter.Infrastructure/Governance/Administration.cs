using System.Security.Cryptography;
using System.Text.Json;
using OurChapter.Application.Governance;
namespace OurChapter.Infrastructure.Governance;

internal sealed class Administration(OurChapterDbContext db, Actor actor, TimeProvider time, Media.StorageMaintenance storage, Media.IPrivateVolume files) : IAdministration
{
    public Task<List<CoupleInfo>> Couples(int offset, CancellationToken ct) => db.Spaces.AsNoTracking().OrderBy(s => s.Id)
        .Skip(Math.Max(offset, 0)).Take(50).Select(s => new CoupleInfo(s.Id, s.Active, s.Restricted,
            db.Members.Count(m => m.SpaceId == s.Id),
            db.Memories.IgnoreQueryFilters(new[] { "ActorVisibility" }).Count(m => m.SpaceId == s.Id && m.Deleted == null),
            db.Assets.IgnoreQueryFilters(new[] { "ActorVisibility" })
            .Where(a => a.SpaceId == s.Id && a.State == "ready").Sum(a => a.Size))).ToListAsync(ct);
    public async Task<ServiceHealth> Health(int offset, CancellationToken ct) =>
        new(await db.Database.CanConnectAsync(ct), await db.Jobs.CountAsync(j => j.Failed, ct), await storage.Missing(Math.Max(0, offset), ct));
    public Task<List<TicketView>> Tickets(bool admin, int offset, CancellationToken ct) => db.Set<SupportTicket>()
        .Where(x => admin || x.UserId == actor.User).OrderByDescending(x => x.Id).Skip(Math.Max(0, offset)).Take(50)
        .Select(x => new TicketView(x.Id, x.UserId, x.Topic, x.Closed, x.Version)).ToListAsync(ct);
    public async Task<Receipt> Support(string topic, CancellationToken ct)
    {
        var row = SupportTicket.Open(actor.User, topic);
        db.Add(row);
        await db.SaveChangesAsync(ct);
        return new(row.Id);
    }
    public async Task Close(Guid id, int version, CancellationToken ct)
    {
        Found(await db.Set<SupportTicket>().SingleOrDefaultAsync(x => x.Id == id, ct)).Resolve(version);
        Log("resolve", id);
        await db.SaveChangesAsync(ct);
    }
    private void Log(string action, Guid target) => db.Audits.Add(new Audit { UserId = actor.User, Target = target, At = time.GetUtcNow(), Action = "admin." + action });
    public Task<List<AuditView>> Audit(int offset, CancellationToken ct) => db.Audits.Where(x => x.Action.StartsWith("admin."))
        .OrderByDescending(x => x.At).Skip(Math.Max(0, offset)).Take(100).Select(x => new AuditView(x.UserId, x.Target, x.Action, x.At)).ToListAsync(ct);
    public Task<List<AccountInfo>> Accounts(int offset, CancellationToken ct) => db.Users.OrderBy(x => x.Id).Skip(Math.Max(0, offset)).Take(50)
        .Select(x => new AccountInfo(x.Id, x.Email, x.EmailConfirmed, x.Suspended)).ToListAsync(ct);
    public async Task<PlatformStats> Stats(CancellationToken ct) => new(await db.Users.CountAsync(ct), await db.Spaces.CountAsync(ct),
        await db.Memories.IgnoreQueryFilters(["ActorVisibility"]).CountAsync(x => x.Deleted == null, ct), await db.Books.IgnoreQueryFilters(["ActorVisibility"]).CountAsync(x => x.Deleted == null, ct),
        await db.Assets.IgnoreQueryFilters(["ActorVisibility"]).SumAsync(x => x.Size, ct), await db.Jobs.CountAsync(x => x.Failed, ct),
        await db.Jobs.CountAsync(ct), await db.Jobs.CountAsync(j => !j.Failed && !j.Done && j.Lease == null, ct),
        await db.Jobs.CountAsync(j => j.Lease != null && j.Due > time.GetUtcNow(), ct));
    public async Task Suspend(Guid id, bool value, CancellationToken ct)
    {
        Require(actor.User != id, "denied", 403);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var user = Found(await db.Users.SingleOrDefaultAsync(x => x.Id == id && !x.ErasureRequested, ct));
        user.Suspended = value;
        user.ConcurrencyStamp = Guid.NewGuid().ToString();
        if (value) await db.Sessions.Where(x => x.UserId == id).ExecuteUpdateAsync(u => u.SetProperty(x => x.Revoked, true), ct);
        Log(value ? "suspend" : "reactivate", id);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }
    public async Task<Receipt> Publish(Guid? id, CatalogInput data, CancellationToken ct)
    {
        Require((data.Definition?.Length ?? 0) <= 65536 && data.English?.Length <= 120 && data.Arabic?.Length <= 120);
        if (data.Published)
        {
            Application.Books.Layouts.ValidateCatalog(data.Kind, data.Definition);
            if (data.Kind == "category" && CategoryStyle.Parse(data.Definition).Artwork is string artwork)
            {
                Require(data.RightsConfirmed, "catalog.rights");
                Media.CatalogArtwork.Verify(artwork);
            }
            if (data.Kind == "font" && Canvas.CustomFontAssetId(data.Definition) is Guid fontAssetId)
            {
                Require(await db.CatalogAssets.AsNoTracking().AnyAsync(x => x.Id == fontAssetId && x.Kind == "font", ct), "catalog.asset");
            }
            if (data.Kind is "theme" or "space-theme" && !string.IsNullOrWhiteSpace(data.Definition))
            {
                var palette = Application.Books.Layouts.Theme(data.Definition);
                if (Canvas.CustomFontAssetId(palette.Font) is Guid bodyFontId)
                    Require(await db.CatalogAssets.AsNoTracking().AnyAsync(x => x.Id == bodyFontId && x.Kind == "font", ct), "catalog.asset");
                if (Canvas.CustomFontAssetId(palette.HeadingFont) is Guid headingFontId)
                    Require(await db.CatalogAssets.AsNoTracking().AnyAsync(x => x.Id == headingFontId && x.Kind == "font", ct), "catalog.asset");
            }
            if (data.Kind is "frame" or "sticker" or "decoration" && !string.IsNullOrWhiteSpace(data.Definition))
            {
                var element = JsonSerializer.Deserialize<Element>(data.Definition, JsonSerializerOptions.Web);
                if (element?.CustomAssetId() is Guid artId)
                {
                    Require(data.RightsConfirmed, "catalog.rights");
                    Require(await db.CatalogAssets.AsNoTracking().AnyAsync(x => x.Id == artId && x.Kind == "artwork", ct), "catalog.asset");
                }
            }
        }
        CatalogItem row;
        if (id == null)
        {
            row = CatalogItem.Create(data.Kind, data.English!, data.Arabic!, data.Definition);
            if (!data.Published) row.Update(1, data.English!, data.Arabic!, data.Definition, false);
            db.Catalog.Add(row);
        }
        else
        {
            row = Found(await db.Catalog.SingleOrDefaultAsync(x => x.Id == id && x.Kind == data.Kind, ct));
            row.Update(data.Version, data.English!, data.Arabic!, data.Definition, data.Published);
        }
        Log("catalog", row.Id);
        await db.SaveChangesAsync(ct);
        return new(row.Id, row.Version);
    }
    public Task<List<CatalogView>> Catalog(bool admin, CancellationToken ct, bool settings = false) =>
        db.Catalog.Where(x => settings ? admin && x.Kind == "setting" : x.Kind != "setting" && (admin || x.Published))
        .OrderBy(x => x.Kind).ThenBy(x => x.Id).Take(500).Select(x => new CatalogView(x.Id, x.Kind, x.English, x.Arabic, x.Definition, x.Version, x.Published)).ToListAsync(ct);

    public async Task<CatalogAssetView> UploadCatalogAsset(string kind, bool rightsConfirmed, string? fileName, long? contentLength, Stream body, CancellationToken ct)
    {
        Require(kind is "font" or "artwork", "catalog.asset");
        Require(rightsConfirmed, "catalog.rights");
        var maxBytes = kind == "font" ? 4 * 1024 * 1024 : 2 * 1024 * 1024;
        Require(contentLength is null || contentLength <= maxBytes, "catalog.asset");

        using var buffer = new MemoryStream();
        var chunk = new byte[65536];
        while (true)
        {
            var read = await body.ReadAsync(chunk, ct);
            if (read == 0) break;
            Require(buffer.Length + read <= maxBytes, "catalog.asset");
            buffer.Write(chunk, 0, read);
        }
        var bytes = buffer.ToArray();
        Require(bytes.Length > 16, "catalog.asset");

        string mime;
        if (kind == "font")
        {
            mime = Media.CatalogArtwork.VerifyFontBytes(bytes);
        }
        else
        {
            try { Media.CatalogArtwork.VerifyBytes(bytes); }
            catch (Rule) { throw new Rule("catalog.asset"); }
            mime = "image/png";
        }

        var hash = Convert.ToHexString(SHA256.HashData(bytes));
        var id = Guid.CreateVersion7();
        var tempId = Guid.NewGuid();
        try
        {
            await using (var target = files.Create(tempId, "tmp"))
                await target.WriteAsync(bytes, ct);
            files.Promote(tempId, id, "catalog");
        }
        catch
        {
            try { files.Remove(tempId, "tmp"); } catch { }
            throw;
        }

        var entity = CatalogAsset.Create(kind, mime, fileName ?? (kind == "font" ? "custom-font" : "custom-artwork.png"), bytes.Length, hash, actor.User, time.GetUtcNow(), id);
        db.CatalogAssets.Add(entity);
        Log("catalog.asset", entity.Id);
        await db.SaveChangesAsync(ct);
        return new(entity.Id, entity.Kind, entity.Mime, entity.Size, entity.FileName);
    }

    public async Task<Download> ReadCatalogAsset(Guid id, CancellationToken ct)
    {
        var asset = Found(await db.CatalogAssets.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct));
        var path = files.FilePath(asset.Id, "catalog");
        Require(File.Exists(path), "missing", 404);
        return new(files.Read(asset.Id, "catalog"), asset.Mime);
    }
    public async Task Retry(Guid id, CancellationToken ct)
    {
        var job = Found(await db.Jobs.SingleOrDefaultAsync(x => x.Id == id && x.Failed, ct));
        if (job.Kind is "backup" or "restore-check" or "retire-backup")
        {
            Require(await db.UserClaims.AnyAsync(c => c.UserId == actor.User && c.ClaimType == "permission" && c.ClaimValue == "backup.manage", ct), "denied", 403);
        }
        if (job.Kind == "export")
            Require(await db.Publications.AnyAsync(p => p.Id == job.Target && p.UserId == job.UserId && p.State == "queued" &&
                p.Until > time.GetUtcNow(), ct), "missing", 404);
        if (job.Kind == "media")
            Require(await db.Assets.IgnoreQueryFilters(["ActorVisibility"]).AnyAsync(a => a.Id == job.Target && a.UserId == job.UserId &&
                a.SpaceId == job.SpaceId && a.State == "processing" && a.Deleted == null, ct), "missing", 404);
        // Privacy cleanup is triggered by a committed withdrawal or approved deletion.
        // Requiring an active user or an unrestricted tenant would permanently strand it.
        var cleanup = job.Kind is "erase-account" or "erase-space" or "dispose-object" or "retire-previews" or "erase";
        if (cleanup)
        {
            Require(job.Started != null && await db.UserClaims.AnyAsync(c => c.UserId == actor.User &&
                c.ClaimType == "permission" && c.ClaimValue == "jobs.retry", ct), "denied", 403);
            if (job.Kind == "erase-account")
                Require(await db.Users.AnyAsync(u => u.Id == job.UserId && u.Id == job.Target && u.ErasureRequested, ct), "missing", 404);
            if (job.Kind == "erase-space")
                Require(await db.Spaces.AnyAsync(s => s.Id == job.SpaceId && s.Restricted, ct) &&
                    await db.Approvals.CountAsync(p => p.RequestId == job.Target && db.Members.Any(m =>
                        m.SpaceId == job.SpaceId && m.UserId == p.UserId), ct) == 2, "deletion.approval", 403);
            // The worker independently checks the original instruction and all object references.
        }
        else if (job.Kind == "search-rebuild")
            Require(await db.UserClaims.AnyAsync(c => c.UserId == actor.User && c.ClaimType == "permission" && c.ClaimValue == "search.manage", ct), "denied", 403);
        else if (job.SpaceId.HasValue && job.SpaceId != Guid.Empty)
            Require(await db.Members.AnyAsync(m => m.SpaceId == job.SpaceId && m.UserId == job.UserId &&
                db.Spaces.Any(s => s.Id == m.SpaceId && !s.Restricted), ct), "denied", 403);
        Require(job.Retired == null && (job.Kind != "restore-check" || await db.Jobs.AnyAsync(j =>
            j.Kind == "backup" && j.Target == job.OperationId && j.Retired == null, ct)), "backup.retired", 409);
        Require(cleanup || job.UserId == Guid.Empty && job.Kind is "backup" or "retire-backup" || await db.Users.AnyAsync(u => u.Id == job.UserId && !u.Suspended && !u.ErasureRequested, ct), "denied", 403);
        if (job.SessionId.HasValue)
            Require(await db.Sessions.AnyAsync(s => s.Id == job.SessionId && s.UserId == job.UserId && !s.Revoked && s.Until > time.GetUtcNow(), ct), "denied", 403);
        job.Retry(time.GetUtcNow());
        Log("retry", id);
        await db.SaveChangesAsync(ct);
    }
}
