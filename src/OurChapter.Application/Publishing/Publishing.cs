using System.Text.Json;
using System.Text.Json.Serialization;
using OurChapter.Application.Library;
namespace OurChapter.Application.Publishing;

public sealed record OutputRequest(Guid Operation, string Kind, Guid? Target = null, PrintSettings? Print = null, int? Revision = null);
public sealed record PrintSettings(string Size = "A4", bool Landscape = false, bool HighQuality = false, Guid[]? Pages = null, bool PageNumbers = false,
    bool? IncludeQr = null, bool? IncludeCovers = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Preview = false);
public sealed record PrintReceipt(Guid Id, int Revision, PrintSettings Settings, DateTimeOffset Until);
public sealed record Retarget(int Version, ReferenceRequest Reference);
public sealed record OutputInfo(Guid Id, string Kind, string State, DateTimeOffset Until, string? Warning, MediaRights Rights);
public sealed record MediaRights(string Code, string Message, bool CopiesRecallable,
    bool ExternalVideoRequiresVisiblePlayer, bool ExternalAudioExtractionAllowed)
{
    public static MediaRights For(string language) => new("media.rights", language == "ar"
        ? "تحتفظ بحقوقك في المحتوى الذي ترفعه. استخدم فقط الوسائط التي يحق لك استخدامها والتزم بشروط مزوّد الفيديو. لا يمكن سحب النسخ التي سبق تنزيلها أو طباعتها."
        : "You retain your rights to uploaded content. Use only media you have permission to use and follow the video provider’s terms. Previously downloaded or printed copies cannot be recalled.",
        CopiesRecallable: false, ExternalVideoRequiresVisiblePlayer: true, ExternalAudioExtractionAllowed: false);
}
public sealed record ReferenceRequest(Guid Target, string Kind, int Scale = 6, string? Color = null, string? Destination = null);
public sealed record TargetInfo(Guid Id, string Kind, string? Destination = null, int Version = 1, string? Color = null,
    int Books = 0, int Revisions = 0, int CurrentDraftBooks = 0);
public interface IQrEncoder { Stream Encode(Guid id, int scale, string? color); }

public sealed class Publishing(IStore db, Actor actor, IObjects files, IQrEncoder qr, TimeProvider time, IAtomic atomic) : ISlice
{
    public static async Task<bool> Available(IStore db, Guid? space, string kind, Guid? target, CancellationToken ct)
    {
        if (kind == "personal") return space == null && target == null;
        if (space == null) return false;
        return kind switch
        {
            "world" or "activity" => target == null,
            "external" => target == Guid.Empty,
            "gallery" => target == space,
            "category" => await db.Categories.AnyAsync(x => x.Id == target && x.SpaceId == space && x.Deleted == null, ct),
            "memory" => await db.Memories.AnyAsync(x => x.Id == target && x.SpaceId == space && x.Deleted == null, ct),
            "pdf" or "book" => await db.Books.AnyAsync(x => x.Id == target && x.SpaceId == space && x.Deleted == null, ct),
            "media" => await db.Assets.AnyAsync(x => x.Id == target && x.SpaceId == space && x.Scope == "shared" && x.State == "ready" && x.Deleted == null, ct),
            _ => false
        };
    }
    // Resolve references in a single statement, including destinations that
    // became unavailable after a book revision was saved.
    public static IQueryable<QrReference> EligibleCodes(IStore db, Guid space, Guid[] codes) =>
        db.Qr.Where(q => q.SpaceId == space && codes.Contains(q.Id) && !q.Revoked && (
            q.Kind == "external" && q.Target == Guid.Empty ||
            q.Kind == "gallery" && q.Target == space ||
            q.Kind == "category" && db.Categories.Any(c => c.SpaceId == space && c.Id == q.Target && c.Deleted == null) ||
            q.Kind == "memory" && db.Memories.Any(m => m.SpaceId == space && m.Id == q.Target && m.Deleted == null) ||
            q.Kind == "book" && db.Books.Any(b => b.SpaceId == space && b.Id == q.Target && b.Deleted == null) ||
            q.Kind == "media" && db.Assets.Any(a => a.SpaceId == space && a.Id == q.Target &&
                a.Scope == "shared" && a.State == "ready" && a.Deleted == null)));

    public Task<Receipt> Queue(OutputRequest data, CancellationToken ct) => atomic.Run(() => QueueCore(data, ct), ct);
    internal async Task<Receipt> QueueCore(OutputRequest data, CancellationToken ct)
    {
        Require(data.Kind is "personal" or "world" or "activity" or "memory" or "category" or "pdf");
        var scope = data.Kind == "personal" ? (Guid?)null : actor.Space;
        var hash = Operations.Fingerprint(data);
        Require(await Available(db, scope, data.Kind, data.Target, ct), "missing", 404);
        var existing = await db.Publications.SingleOrDefaultAsync(x => x.UserId == actor.User && x.Operation == data.Operation, ct);
        if (existing != null)
        {
            Require(existing.Kind == data.Kind && existing.Target == data.Target && scope == existing.SpaceId, "conflict", 409);
            Require(existing.RequestHash == hash || existing.RequestHash == null && data.Kind != "pdf" &&
                data.Print == null && data.Revision == null, "operation.conflict", 409);
            Require((data.Revision == null || existing.Revision == data.Revision) &&
                (data.Print == null || existing.Options == JsonSerializer.Serialize(data.Print) || data.Print.Size == "square" && existing.Options == JsonSerializer.Serialize(data.Print with { Landscape = false })), "operation.conflict", 409);
            return new Receipt(existing.Id);
        }
        Require(data.Kind == "pdf" || data.Revision == null && data.Print == null);
        var print = data.Print ?? new();
        int? revision = null;
        if (data.Kind == "pdf")
        {
            var revisions = db.Revisions.Where(x => x.BookId == data.Target && x.SpaceId == scope);
            if (data.Revision.HasValue) revisions = revisions.Where(x => x.Number == data.Revision);
            var chosen = Found(await revisions.OrderByDescending(x => x.Number).FirstOrDefaultAsync(ct));
            var design = await Books.RevisionHistory.Read(db, chosen.SpaceId, chosen.BookId, chosen.Number, chosen.Snapshot, ct);
            if (data.Print == null) print = new(design.Size, design.Landscape);
            Require(print.Size is "A4" or "A5" or "square");
            if (print.Size == "square") print = print with { Landscape = false };
            var pages = design.Pages.Where(p => print.IncludeCovers != false || p.Details?.CoverSide == null).ToArray();
            Require(pages.Length > 0 && (print.Pages == null || print.Pages.Length > 0 && print.Pages.Distinct().Count() == print.Pages.Length &&
                print.Pages.All(id => pages.Any(p => p.Id == id))));
            revision = chosen.Number;
        }
        var item = Publication.Queue(actor.User, actor.Session, scope, data.Operation, data.Kind, data.Target, revision, JsonSerializer.Serialize(print), time.GetUtcNow(), hash);
        db.Publications.Add(item);
        db.Jobs.Add(new Job { UserId = actor.User, SpaceId = scope, Kind = "export", SessionId = actor.Session, OperationId = data.Operation, Target = item.Id, Due = time.GetUtcNow() });
        return new Receipt(item.Id);
    }
    private async Task<Publication> Get(Guid id, CancellationToken ct)
    {
        var item = Found(await db.Publications.SingleOrDefaultAsync(x => x.UserId == actor.User && x.Id == id && (x.SpaceId == null || x.SpaceId == actor.Tenant), ct));
        Require(await Available(db, item.SpaceId, item.Kind, item.Target, ct), "missing", 404);
        return item;
    }
    public async Task<List<PrintReceipt>> Recent(Guid book, CancellationToken ct)
    {
        Require(await Available(db, actor.Space, "book", book, ct), "missing", 404);
        var now = time.GetUtcNow();
        var jobs = await db.Publications.AsNoTracking().Where(x => x.SpaceId == actor.Space && x.Target == book &&
            x.UserId == actor.User && x.Kind == "pdf" && x.Revision != null && x.Until > now && x.State != "revoked")
            .OrderByDescending(x => x.Until).Take(30).ToListAsync(ct);
        return jobs.Select(x => (Row: x, Settings: JsonSerializer.Deserialize<PrintSettings>(x.Options)!))
            .Where(x => !x.Settings.Preview)
            .Take(10)
            .Select(x => new PrintReceipt(x.Row.Id, x.Row.Revision!.Value, x.Settings, x.Row.Until)).ToList();
    }
    public async Task<OutputInfo> Status(Guid id, CancellationToken ct)
    {
        var item = await Get(id, ct);
        var state = item.Until <= time.GetUtcNow() ? "expired" : item.State;
        if (state == "queued" && await db.Jobs.AnyAsync(x => x.Kind == "export" && x.Target == id && x.Failed, ct)) state = "failed";
        return new(item.Id, item.Kind, state, item.Until, item.Warning, MediaRights.For(actor.Language));
    }
    public async Task Revoke(Guid id, CancellationToken ct)
    {
        var item = await Get(id, ct);
        if (item.State == "queued")
        {
            var work = await db.Jobs.SingleOrDefaultAsync(x => x.Kind == "export" && x.UserId == actor.User &&
                x.Target == id && !x.Done, ct);
            work?.Cancel(time.GetUtcNow());
        }
        item.Revoke();
        await db.SaveChangesAsync(ct);
    }
    public async Task<Download> Download(Guid id, CancellationToken ct)
    {
        var info = await Status(id, ct);
        Require(info.State == "ready", "missing", 404);
        var ext = info.Kind == "pdf" ? "pdf" : "zip";
        return new(files.Read(id, ext), "application/" + ext, "OurChapter." + ext, token => db.Publications.AsNoTracking().AnyAsync(x =>
            x.Id == id && x.State == "ready" && x.UserId == actor.User && x.Until > time.GetUtcNow() &&
            (x.SpaceId == null || x.SpaceId == actor.Tenant), token));
    }
    public Task<Receipt> CreateQr(ReferenceRequest r, CancellationToken ct) => atomic.Run(async () =>
    {
        Require(r.Kind is "memory" or "book" or "media" or "gallery" or "category" or "external" && await Available(db, actor.Space, r.Kind, r.Target, ct), "missing", 404);
        var item = QrReference.Create(actor.Space, r.Target, r.Kind, r.Scale, r.Color, r.Destination);
        db.Qr.Add(item);
        return new Receipt(item.Id);
    }, ct);
    private async Task<QrReference> Resolve(Guid id, CancellationToken ct)
    {
        return Found(await EligibleCodes(db, actor.Space, [id]).SingleOrDefaultAsync(ct));
    }
    public async Task<TargetInfo> Target(Guid id, CancellationToken ct)
    {
        var item = await Resolve(id, ct);
        var needle = id.ToString("D");
        var activeBooks = db.Books.AsNoTracking().Where(b => b.SpaceId == actor.Space && b.Deleted == null);
        var candidateIds = await db.Revisions.AsNoTracking()
            .Where(r => r.SpaceId == actor.Space && r.Snapshot.Contains(needle) && activeBooks.Any(b => b.Id == r.BookId))
            .Select(r => r.BookId).Distinct().ToListAsync(ct);
        var pageHits = await db.BookPages.AsNoTracking()
            .Where(p => p.SpaceId == actor.Space && p.CanvasJson.Contains(needle) && activeBooks.Any(b => b.Id == p.BookId))
            .Select(p => p.BookId).Distinct().ToListAsync(ct);
        var candidates = candidateIds.Union(pageHits).Distinct().ToArray();
        int books = 0, revisions = 0, currentDraftBooks = 0;
        if (candidates.Length > 0)
        {
            static bool HasCode(Design d, Guid code) =>
                d.Pages.Any(p => p.Elements.Any(e => e.Qr == code));
            var rows = await activeBooks.Where(b => candidates.Contains(b.Id)).ToListAsync(ct);
            foreach (var book in rows)
            {
                var current = await Books.Studio.LoadDesign(db, actor.Space, book, ct);
                var inCurrent = HasCode(current, id);
                if (inCurrent && !book.Final) currentDraftBooks++;
                var bookAffected = inCurrent;
                var replay = new Books.RevisionHistory.Replay();
                var history = db.Revisions.AsNoTracking()
                    .Where(r => r.SpaceId == actor.Space && r.BookId == book.Id)
                    .OrderBy(r => r.Number)
                    .Select(r => new { r.Number, r.Snapshot });
                await foreach (var rev in history.AsAsyncEnumerable().WithCancellation(ct))
                {
                    if (HasCode(replay.Add(rev.Number, rev.Snapshot), id))
                    {
                        revisions++;
                        bookAffected = true;
                    }
                }
                if (bookAffected) books++;
            }
        }
        return new(item.Target, item.Kind, item.Destination, item.Version, item.Color, books, revisions, currentDraftBooks);
    }
    public Task<Receipt> UpdateQr(Guid id, Retarget update, CancellationToken ct) => atomic.Run(async () =>
    {
        var item = await Resolve(id, ct);
        var r = Found(update.Reference);
        Require(r.Kind is "memory" or "book" or "media" or "gallery" or "category" or "external" &&
            await Available(db, actor.Space, r.Kind, r.Target, ct), "missing", 404);
        item.Retarget(update.Version, r.Target, r.Kind, r.Scale, r.Color, r.Destination);
        return new Receipt(id, item.Version);
    }, ct);
    public async Task<Download> Code(Guid id, CancellationToken ct)
    {
        var item = await Resolve(id, ct);
        return new(qr.Encode(id, item.Scale, item.Color), "image/png");
    }
    public async Task RevokeQr(Guid id, CancellationToken ct)
    {
        (await Resolve(id, ct)).Revoke();
        await db.SaveChangesAsync(ct);
    }
}
