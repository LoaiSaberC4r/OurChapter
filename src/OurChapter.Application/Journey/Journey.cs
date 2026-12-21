using OurChapter.Application.Library;
namespace OurChapter.Application.Journey;

public sealed record JourneyStats(int Days, int Memories, int Photos, int Books, int Locations, Dictionary<int, int> ByYear);
public sealed class Journey(IStore db, Actor actor, TimeProvider time) : ISlice
{
    private DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.GetUtcNow(), TimeZoneInfo.FindSystemTimeZoneById(actor.Zone)).DateTime);
    private IQueryable<Memory> Memories => db.Memories.Where(x => x.SpaceId == actor.Space && x.Deleted == null);
    public async Task<JourneyStats> Stats(CancellationToken ct)
    {
        var start = await db.Spaces.Where(x => x.Id == actor.Space).Select(x => x.Since).SingleAsync(ct);
        var years = await Memories.GroupBy(x => x.Date.Year).Select(g => new { Year = g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Year, x => x.Count, ct);
        return new(Today.DayNumber - start.DayNumber, years.Values.Sum(), await db.Assets.CountAsync(x => x.SpaceId == actor.Space && x.Kind == "photo" &&
            x.Deleted == null && x.State == "ready", ct), await db.Books.CountAsync(x => x.SpaceId == actor.Space && x.Deleted == null, ct),
            await Memories.Where(x => x.Location != null && x.Location != "").Select(x => x.Location).Distinct().CountAsync(ct), years);
    }
    public async Task<List<MemoryCard>> Discover(string mode, int? year, string? location, int offset, CancellationToken ct)
    {
        var s = await db.Spaces.SingleAsync(x => x.Id == actor.Space, ct);
        var date = mode switch { "anniversary" => s.Since, "special" => s.SpecialDate ?? throw new Rule("date.required"), _ => Today };
        var q = mode switch
        {
            "today" or "anniversary" or "special" => Memories.Where(x => x.Date.Month == date.Month && x.Date.Day == date.Day),
            "year" when year.HasValue => Memories.Where(x => x.Date.Year == year),
            "location" when location != null => Memories.Where(x => x.Location == location),
            _ => throw new Rule("invalid")
        };
        return await q.OrderByDescending(x => x.Date).ThenBy(x => x.Id).Skip(Math.Max(0, offset)).Take(50)
            .Select(x => new MemoryCard(x.Id, x.Title, x.Date, x.Primary, x.Location, x.Version)).ToListAsync(ct);
    }
}
