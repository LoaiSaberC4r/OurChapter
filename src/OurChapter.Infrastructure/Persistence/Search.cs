using System.Text.Json;
using OurChapter.Application.Library;
using FluentValidation;
namespace OurChapter.Infrastructure.Persistence;

internal sealed class SavedSearch : Versioned
{
    public Guid UserId { get; init; }
    public Guid SpaceId { get; init; }
    public string Name { get; private set; } = "";
    public string Filter { get; private set; } = "";
    public DateTimeOffset Updated { get; private set; }
    public void Save(SearchFilter input, DateTimeOffset now, bool edit)
    {
        if (edit) Advance(input.Version);
        Name = Text(input.Name, 100);
        Filter = JsonSerializer.Serialize(input.Filter);
        Updated = now;
    }
}
internal sealed class SqlSearch(OurChapterDbContext db, Actor actor, IAtomic atomic, IValidator<SearchRequest> validator,
    TimeProvider time, IConfiguration config) : ISearchService
{
    private IQueryable<SavedSearch> Mine => db.Set<SavedSearch>().Where(x => x.SpaceId == actor.Space && x.UserId == actor.User);
    public async Task<List<SavedFilter>> List(CancellationToken ct) =>
        (await Mine.AsNoTracking().OrderByDescending(x => x.Updated).ThenBy(x => x.Id).Take(100).ToListAsync(ct))
        .Select(x => new SavedFilter(x.Id, x.Name, JsonSerializer.Deserialize<SearchRequest>(x.Filter)!, x.Version)).ToList();
    public Task<Receipt> Save(Guid? id, SearchFilter request, CancellationToken ct) => atomic.Run(async () =>
    {
        await validator.ValidateAndThrowAsync(Found(request.Filter), ct);
        var row = id.HasValue ? Found(await Mine.SingleOrDefaultAsync(x => x.Id == id, ct)) :
            new SavedSearch { SpaceId = actor.Space, UserId = actor.User };
        row.Save(request, time.GetUtcNow(), id.HasValue);
        if (!id.HasValue) db.Add(row);
        return new Receipt(row.Id, row.Version);
    }, ct);
    public Task Remove(Guid id, int version, CancellationToken ct) => atomic.Run(async () =>
    {
        var row = Found(await Mine.SingleOrDefaultAsync(x => x.Id == id, ct));
        row.Expect(version);
        db.Remove(row);
        return true;
    }, ct);

    private sealed class Candidate
    {
        public Guid Id { get; set; }
        public required string Kind { get; set; }
        public required string Title { get; set; }
        public string? Summary { get; set; }
        public Guid? Preview { get; set; }
        public int Score { get; set; }
        public Guid? Book { get; set; }
    }
    public async Task<List<SearchHit>> Search(SearchRequest r, CancellationToken ct)
    {
        var key = SearchText.Key(r.Q);
        var space = actor.Space;
        var user = actor.User;
        var results = new List<Candidate>();
        var cap = r.Offset + r.Limit;
        int Weight(string name, int fallback) => Math.Clamp(config.GetValue("Search:" + name, fallback), 1, 10000);
        var exact = Weight("Exact", 100);
        var prefix = Weight("Prefix", 80);
        var title = Weight("Title", 70);
        var tag = Weight("Tag", 60);
        var detail = Weight("Detail", 40);
        var body = Weight("Body", 25);
        var page = Weight("Page", 10);
        async Task Add(IQueryable<Candidate> q)
        {
            results.AddRange(await q.Where(x => x.Score > 0).OrderByDescending(x => x.Score).ThenBy(x => x.Id).ThenBy(x => x.Book)
                .Take(cap).ToListAsync(ct));
        }
        bool Include(string kind) => (r.Kind == null || r.Kind == kind) && (kind == "memory" ||
            r.Category == null && r.Tag == null && r.From == null && r.Until == null);
        var categories = db.Categories.Where(x => x.SpaceId == space && x.Deleted == null && !x.Hidden);
        var memories = db.Memories.Where(m => m.SpaceId == space && m.Deleted == null);
        var tags = db.Tags.Where(t => t.SpaceId == space && db.MemoryTags.Any(l => l.SpaceId == space && l.TagId == t.Id &&
            memories.Any(m => m.Id == l.MemoryId)));
        var books = db.Books.Where(b => b.SpaceId == space && b.Deleted == null);
        if (Include("memory"))
        {
            if (r.Category.HasValue) memories = memories.Where(m => m.Categories.Any(c => c.CategoryId == r.Category && categories.Any(a => a.Id == c.CategoryId)));
            if (r.Tag.HasValue) memories = memories.Where(m => db.MemoryTags.Any(l => l.SpaceId == space && l.MemoryId == m.Id && l.TagId == r.Tag));
            if (r.From.HasValue) memories = memories.Where(m => m.Date >= r.From);
            if (r.Until.HasValue) memories = memories.Where(m => m.Date <= r.Until);
            await Add(memories.Select(m => new Candidate
            {
                Id = m.Id,
                Kind = "memory",
                Title = m.Title,
                Summary = (m.Description ?? "").Substring(0, 160),
                Preview = m.Primary,
                Score = EF.Property<string>(m, "TitleKey") == key ? exact : EF.Property<string>(m, "TitleKey").StartsWith(key) ? prefix :
                EF.Property<string>(m, "TitleKey").Contains(key) ? title :
                db.MemoryTags.Any(l => l.SpaceId == space && l.MemoryId == m.Id && db.Tags.Any(t =>
                    t.SpaceId == space && t.Id == l.TagId && t.Normalized.Contains(key))) ? tag :
                EF.Property<string>(m, "LocationKey").Contains(key) || m.Categories.Any(c => categories.Any(a => a.Id == c.CategoryId &&
                    EF.Property<string>(a, "NameKey").Contains(key))) ? detail :
                EF.Property<string>(m, "BodyKey").Contains(key) ? body : 0,
                Book = null
            }));
        }
        if (Include("category")) await Add(categories.Select(c => new Candidate
        {
            Id = c.Id,
            Kind = "category",
            Title = c.Name,
            Summary = c.Arabic,
            Preview = null,
            Score = SearchText.Key(c.Name) == key || SearchText.Key(c.Arabic ?? "") == key ? exact :
            SearchText.Key(c.Name + " " + (c.Arabic ?? "")).Contains(key) ? title : 0,
            Book = null
        }));
        if (Include("tag")) await Add(tags.Select(t => new Candidate
        {
            Id = t.Id,
            Kind = "tag",
            Title = t.Name,
            Summary = null,
            Preview = null,
            Score = t.Normalized == key ? exact : t.Normalized.Contains(key) ? tag : 0,
            Book = null
        }));
        if (Include("book")) await Add(books.Select(b => new Candidate
        {
            Id = b.Id,
            Kind = "book",
            Title = b.Title,
            Summary = null,
            Preview = null,
            Score = SearchText.Key(b.Title) == key ? exact : SearchText.Key(b.Title).StartsWith(key) ? prefix :
            SearchText.Key(b.Title).Contains(key) ? title : 0,
            Book = null
        }));
        if (Include("media")) await Add(db.Assets.Where(a => a.SpaceId == space && a.Scope == "shared" && a.State == "ready" && a.Deleted == null)
            .Select(a => new Candidate
            {
                Id = a.Id,
                Kind = "media",
                Title = a.Mime,
                Summary = a.Kind,
                Preview = a.Id,
                Score = SearchText.Key(a.Mime + " " + a.Kind).Contains(key) ? detail : 0,
                Book = null
            }));
        if (Include("capsule")) await Add(db.Capsules.Where(c => c.SpaceId == space && (c.Author == user || c.Sealed && c.Recipient == user))
            .Select(c => new Candidate
            {
                Id = c.Id,
                Kind = "capsule",
                Title = c.Title,
                Summary = null,
                Preview = null,
                Score = SearchText.Key(c.Title) == key ? exact :
                SearchText.Key(c.Title).Contains(key) ? title : 0,
                Book = null
            }));
        if (Include("chapter") || Include("page"))
        {
            // Only the active snapshot. Exclude hidden notes, links and media-derived fallback content.
            var chapters = Include("chapter");
            var pages = Include("page");
            results.AddRange(await db.Database.SqlQuery<Candidate>($"""
                SELECT TOP ({cap}) p.Id, hit.Kind, b.Title, LEFT(hit.Summary,160) Summary,
                    CAST(NULL AS uniqueidentifier) Preview, hit.Score, b.Id Book
                FROM books.Books b
                JOIN couple.Spaces s ON s.Id=b.SpaceId AND s.Restricted=0
                JOIN couple.Members m ON m.SpaceId=b.SpaceId AND m.UserId={user}
                CROSS APPLY OPENJSON(b.Snapshot,'$.Pages') WITH (Id uniqueidentifier, Chapter nvarchar(200), Elements nvarchar(max) AS JSON) p
                CROSS APPLY (
                    SELECT 'chapter' Kind, p.Chapter Summary, {detail} Score
                    WHERE {chapters}=1 AND CHARINDEX({key},dbo.SearchKey(p.Chapter))>0
                    UNION ALL
                    SELECT 'page', MIN(e.[Text]), {page}
                    FROM OPENJSON(p.Elements) WITH (Kind nvarchar(32), [Text] nvarchar(max)) e
                    WHERE {pages}=1 AND e.Kind IN ('text','date') AND CHARINDEX({key},dbo.SearchKey(e.[Text]))>0
                    HAVING COUNT(*)>0
                ) hit
                WHERE b.SpaceId={space} AND b.Deleted IS NULL
                ORDER BY hit.Score DESC, p.Id, b.Id, hit.Kind
                """).ToListAsync(ct));
        }
        return results.OrderByDescending(x => x.Score).ThenBy(x => new System.Data.SqlTypes.SqlGuid(x.Id))
            .ThenBy(x => new System.Data.SqlTypes.SqlGuid(x.Book ?? Guid.Empty)).ThenBy(x => x.Kind, StringComparer.Ordinal)
            .Skip(r.Offset).Take(r.Limit).Select(x => new SearchHit(x.Id, x.Kind, x.Title, x.Summary, x.Preview, x.Score, x.Book)).ToList();
    }
}
