using OurChapter.Application.Library;
namespace OurChapter.Application.Journey;

public sealed record YearReview(int Year, int Total, Dictionary<int, int> ByMonth, Page<MemoryCard> Memories);
public sealed record PlaceSearch(string? Search, bool Pins, int Offset = 0);
public sealed record PinSearch(Guid Example, string? Search = null, int Offset = 0);
public sealed record PinPage(List<MemoryCard> Items, int Total);
public sealed record Place(string? Name, double? Latitude, double? Longitude, int Count, Guid Example);
public sealed record JourneyStats(int? Days, int Memories, int Photos, int Books, int Locations, Dictionary<int, int> ByYear, int SpecialDates);
public sealed class Journey(IJourneyReadModel db, Actor actor, TimeProvider time) : ISlice
{
    private DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.GetUtcNow(), TimeZoneInfo.FindSystemTimeZoneById(actor.Zone)).DateTime);
    private IQueryable<Memory> Memories => db.Memories.Where(x => x.SpaceId == actor.Space && x.Deleted == null);
    public async Task<JourneyStats> Stats(CancellationToken ct)
    {
        var space = await db.Spaces.SingleAsync(x => x.Id == actor.Space, ct);
        var start = space.Since;
        var years = await Memories.GroupBy(x => x.Date.Year).Select(g => new { Year = g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Year, x => x.Count, ct);
        return new(Today.DayNumber - start?.DayNumber, years.Values.Sum(), await db.Assets.CountAsync(x => x.SpaceId == actor.Space && x.Scope == "shared" && x.Kind == "photo" &&
            x.Deleted == null && x.State == "ready", ct), await db.Books.CountAsync(x => x.SpaceId == actor.Space && x.Deleted == null, ct),
            await Memories.Where(x => x.Location != null && x.Location != "").Select(x => x.Location).Distinct().CountAsync(ct), years,
            new[] { space.Since, space.SpecialDate, space.Engagement, space.Wedding }.Count(x => x != null));
    }
    private IQueryable<Memory> Locations(string? search, bool pins)
    {
        Require(search?.Length is null or <= 1024);
        var query = Memories.Where(x => pins ? x.Latitude != null && x.Longitude != null : x.Location != null && x.Location != "");
        if (!string.IsNullOrWhiteSpace(search)) query = query.Where(x => x.Location != null && x.Location.Contains(search.Trim()));
        return query;
    }

    public async Task<PinPage> Pin(PinSearch request, CancellationToken ct)
    {
        Require(request.Offset >= 0);
        var query = Locations(request.Search, true);
        // Compare the stored coordinates in SQL, without a round trip through JS.
        var group = query.Where(x => query.Any(anchor => anchor.Id == request.Example &&
            anchor.Latitude == x.Latitude && anchor.Longitude == x.Longitude));
        var total = await group.CountAsync(ct);
        var items = await group.OrderByDescending(x => x.Date).ThenBy(x => x.Id).Skip(request.Offset).Take(50)
            .Select(x => new MemoryCard(x.Id, x.Title, x.Date, x.Primary, x.Location, x.Version, null, null, null, null, null, x.Latitude, x.Longitude)).ToListAsync(ct);
        return new(items, total);
    }

    public async Task<List<Place>> Places(string? search, int offset, bool pins, CancellationToken ct)
    {
        Require(offset >= 0);
        var query = Locations(search, pins);
        if (pins)
            return await query.GroupBy(x => new { x.Latitude, x.Longitude })
                .OrderBy(g => g.Key.Latitude).ThenBy(g => g.Key.Longitude)
                .Select(g => new Place(g.Min(x => x.Location), g.Key.Latitude, g.Key.Longitude, g.Count(),
                    g.OrderByDescending(x => x.Date).ThenBy(x => x.Id).Select(x => x.Id).First()))
                .Skip(offset).Take(50).ToListAsync(ct);
        return await query.GroupBy(x => new { x.Location, Latitude = pins ? x.Latitude : null, Longitude = pins ? x.Longitude : null })
            .OrderBy(g => g.Key.Location).ThenBy(g => g.Key.Latitude).ThenBy(g => g.Key.Longitude)
            .Select(g => new Place(g.Key.Location, g.Key.Latitude, g.Key.Longitude, g.Count(),
                g.OrderByDescending(x => x.Date).ThenBy(x => x.Id).Select(x => x.Id).First()))
            .Skip(offset).Take(50).ToListAsync(ct);
    }
    public async Task<YearReview> Review(int year, int offset, CancellationToken ct)
    {
        Require(year is >= 1 and <= 9999 && offset >= 0);
        var query = Memories.Where(x => x.Date.Year == year);
        var months = await query.GroupBy(x => x.Date.Month).Select(g => new { Month = g.Key, Count = g.Count() })
            .OrderBy(x => x.Month).ToDictionaryAsync(x => x.Month, x => x.Count, ct);
        var items = await query.OrderBy(x => x.Date).ThenBy(x => x.Id).Skip(offset).Take(50)
            .Select(x => new MemoryCard(x.Id, x.Title, x.Date, x.Primary, x.Location, x.Version, null, null, null, null, null, x.Latitude, x.Longitude)).ToListAsync(ct);
        return new(year, months.Values.Sum(), months, new(items, offset, 50));
    }
    public async Task<List<MemoryCard>> Discover(string mode, int? year, string? location, int offset, CancellationToken ct)
    {
        var s = await db.Spaces.SingleAsync(x => x.Id == actor.Space, ct);
        var date = mode switch { "anniversary" => s.Since, "special" => s.SpecialDate, "engagement" => s.Engagement,
            "wedding" => s.Wedding, _ => Today } ?? throw new Rule("date.required");
        var q = mode switch
        {
            "today" or "anniversary" or "special" or "engagement" or "wedding" => Memories.Where(x => x.Date.Month == date.Month && x.Date.Day == date.Day),
            "year" when year.HasValue => Memories.Where(x => x.Date.Year == year),
            "location" when location != null => Memories.Where(x => x.Location == location),
            _ => throw new Rule("invalid")
        };
        if (mode == "today") q = q.Where(x => x.Date < Today);
        return await q.OrderByDescending(x => x.Date).ThenBy(x => x.Id).Skip(Math.Max(0, offset)).Take(50)
            .Select(x => new MemoryCard(x.Id, x.Title, x.Date, x.Primary, x.Location, x.Version, null, null, null, null, null, x.Latitude, x.Longitude)).ToListAsync(ct);
    }
}
