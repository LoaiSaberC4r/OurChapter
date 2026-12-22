using System.Numerics;
using System.Text.Json;
namespace OurChapter.Application.Library;

public sealed record DateSuggestion(DateOnly Date, string Source, string Confidence);
public sealed record MediaView(Guid Id, int Version, int Width, int Height, double? Duration, string Mime,
    DateTimeOffset? CreatedByDevice, MediaDetails? Extracted, DateSuggestion Suggested);
public sealed record Warning(string Code, Guid Resource);
public sealed record MediaQuality(int Width, int Height, double? Aspect, double? Dpi, bool Playback, Warning[] Warnings);
public sealed record Match(Guid Id, int Score, string[] Reasons);
public sealed record GroupInput(Guid[] Assets, int? Minutes = null, int? Meters = null, bool Geographic = true);
public sealed record ProposedGroup(DateOnly Date, Guid[] Photos, double? Latitude, double? Longitude);
public sealed record AcceptGroup(Guid Operation, MemoryContent Content) : ICommand;

public sealed class MediaInsights(IStore db, Actor actor, StorageLimits options, Memories memories, Operations operations)
    : IHandler<AcceptGroup, Receipt>
{
    private IQueryable<Asset> Ready => db.Assets.AsNoTracking().Where(a => a.SpaceId == actor.Space &&
        a.Scope == "shared" && a.State == "ready" && a.Deleted == null);
    private async Task<Asset> Get(Guid id, CancellationToken ct) => Found(await Ready.SingleOrDefaultAsync(x => x.Id == id, ct));
    private static MediaView View(Asset a)
    {
        var data = a.Metadata == null ? null : JsonSerializer.Deserialize<MediaDetails>(a.Metadata);
        DateSuggestion suggestion = data?.LocalCapture is DateTime local ? new(DateOnly.FromDateTime(local), "capture", "high") :
            a.Captured is DateTimeOffset date ? new(DateOnly.FromDateTime(date.UtcDateTime), "creation", "medium") :
            a.FilenameDate.HasValue ? new(a.FilenameDate.Value, "filename", "medium") :
            new(DateOnly.FromDateTime(a.Created.UtcDateTime), "upload", "low");
        return new(a.Id, a.Version, a.Width, a.Height, a.Seconds, a.Mime, a.Captured, data, suggestion);
    }
    public async Task<MediaView> Metadata(Guid id, CancellationToken ct) => View(await Get(id, ct));
    public async Task<MediaQuality> Quality(Guid id, double? widthMm, double? heightMm, CancellationToken ct)
    {
        Require(widthMm is null or > 0 and <= 5000 && heightMm is null or > 0 and <= 5000 && widthMm.HasValue == heightMm.HasValue);
        var asset = await Get(id, ct);
        var warnings = new List<Warning>();
        double? dpi = widthMm.HasValue && asset.Width > 0 ? Math.Max(asset.Width / widthMm.Value, asset.Height / heightMm!.Value) * 25.4 : null;
        if (dpi < 300) warnings.Add(new("print.resolution", id));
        if (View(asset).Suggested.Confidence == "low") warnings.Add(new("capture.missing", id));
        return new(asset.Width, asset.Height, asset.Height == 0 ? null : (double)asset.Width / asset.Height,
            dpi, asset.Kind is "video" or "audio", warnings.ToArray());
    }
    private static int Distance(long a, long b) => BitOperations.PopCount((ulong)(a ^ b));
    public async Task<Match[]> Similar(Guid id, CancellationToken ct)
    {
        var asset = await Get(id, ct);
        if (asset.ImageHash == null) return [];
        var candidates = await Ready.Where(a => a.Id != id && a.HashVersion == asset.HashVersion && a.ImageHash != null)
            .OrderByDescending(a => a.Width == asset.Width).ThenByDescending(a => a.Created).ThenBy(a => a.Id)
            .Take(1000).Select(a => new { a.Id, a.ImageHash }).ToListAsync(ct);
        return candidates.Select(a => new { a.Id, Bits = Distance(a.ImageHash!.Value, asset.ImageHash.Value) })
            .Where(a => a.Bits <= 8).OrderBy(a => a.Bits).ThenBy(a => a.Id).Take(30)
            .Select(a => new Match(a.Id, 100 - a.Bits * 100 / 64, ["image.dhash.v1"])).ToArray();
    }
    public async Task<Match[]> Duplicates(Guid id, CancellationToken ct)
    {
        var source = (await memories.Get(id, ct)).Content;
        var hash = (await Get(source.Primary!.Value, ct)).ImageHash;
        var key = SearchText.Key(source.Title);
        var min = source.Date.DayNumber < 3 ? DateOnly.MinValue : source.Date.AddDays(-3);
        var max = source.Date.DayNumber > DateOnly.MaxValue.DayNumber - 3 ? DateOnly.MaxValue : source.Date.AddDays(3);
        var candidates = await memories.Visible().Where(m => m.Id != id && (m.Date >= min && m.Date <= max ||
            SearchText.Key(m.Title) == key || m.Photos.Any(p => source.Photos.Contains(p.AssetId))))
            .OrderByDescending(m => m.Date == source.Date).ThenBy(m => m.Id).Take(200)
            .Select(m => new
            {
                m.Id,
                m.Title,
                m.Location,
                m.Date,
                Shared = m.Photos.Any(p => source.Photos.Contains(p.AssetId)),
                Hash = Ready.Where(a => a.Id == m.Primary).Select(a => a.ImageHash).FirstOrDefault()
            }).ToListAsync(ct);
        return candidates.Select(c =>
        {
            var reasons = new List<string>();
            var score = 0;
            void Add(string why, int weight) { reasons.Add(why); score += weight; }
            if (SearchText.Key(c.Title) == key) Add("title", options.TitleWeight);
            if (source.Date == c.Date) Add("date", options.DateWeight);
            else if (Math.Abs(source.Date.DayNumber - c.Date.DayNumber) <= 3) Add("nearby", options.DateWeight / 2);
            if (!string.IsNullOrWhiteSpace(source.Location) && SearchText.Key(source.Location) == SearchText.Key(c.Location ?? "")) Add("location", options.LocationWeight);
            if (c.Shared) Add("media", options.PhotoWeight);
            else if (hash.HasValue && c.Hash.HasValue && Distance(hash.Value, c.Hash.Value) <= 8) Add("similar", options.PhotoWeight / 2);
            return new Match(c.Id, score, reasons.ToArray());
        }).Where(x => x.Score >= 30).OrderByDescending(x => x.Score).ThenBy(x => x.Id).Take(20).ToArray();
    }
    public async Task<List<Warning>> MemoryQuality(Guid id, CancellationToken ct)
    {
        var data = (await memories.Get(id, ct)).Content;
        var ids = data.Photos.Concat(data.Extras ?? []).Distinct().ToArray();
        var assets = await Ready.Where(a => ids.Contains(a.Id)).ToListAsync(ct);
        var warnings = ids.Except(assets.Select(a => a.Id)).Select(x => new Warning("media.missing", x)).ToList();
        foreach (var photo in assets.Where(x => x.Kind == "photo"))
        {
            if (Math.Max(photo.Width / 152.4, photo.Height / 101.6) * 25.4 < 300) warnings.Add(new("print.resolution", photo.Id));
            var date = View(photo).Suggested;
            if (date.Source == "capture" && date.Date != data.Date) warnings.Add(new("capture.inconsistent", photo.Id));
        }
        if (data.Links?.Any(l => !Uri.TryCreate(l, UriKind.Absolute, out var uri) || uri.Scheme != "https") == true)
            warnings.Add(new("link.unsupported", id));
        warnings.AddRange((await Duplicates(id, ct)).Select(m => new Warning("duplicate", m.Id)));
        return warnings;
    }
    private static double Metres(MediaDetails? a, MediaDetails? b)
    {
        if (a?.Latitude == null || b?.Latitude == null || a.Longitude == null || b.Longitude == null) return 0;
        const double rad = Math.PI / 180;
        var lat = (b.Latitude.Value - a.Latitude.Value) * rad;
        var lon = (b.Longitude.Value - a.Longitude.Value) * rad;
        var h = Math.Pow(Math.Sin(lat / 2), 2) + Math.Cos(a.Latitude.Value * rad) * Math.Cos(b.Latitude.Value * rad) * Math.Pow(Math.Sin(lon / 2), 2);
        return 12742000 * Math.Asin(Math.Sqrt(Math.Min(1, h)));
    }
    public async Task<ProposedGroup[]> Group(GroupInput request, CancellationToken ct)
    {
        Require(request.Assets is { Length: > 0 and <= 500 } && request.Minutes is null or >= 1 and <= 1440 && request.Meters is null or >= 1 and <= 100000);
        var rows = await Ready.Where(x => x.Kind == "photo" && request.Assets.Contains(x.Id)).ToListAsync(ct);
        Require(rows.Count == request.Assets.Distinct().Count(), "media.unavailable", 404);
        var groups = new List<List<MediaView>>();
        DateTime? last = null;
        foreach (var row in rows.Select(x => new { Asset = x, Info = View(x) }).Select(x => new
        {
            x.Info,
            At = x.Info.Extracted?.LocalCapture ?? x.Asset.Captured?.UtcDateTime ??
                x.Asset.FilenameDate?.ToDateTime(TimeOnly.MinValue) ?? x.Asset.Created.UtcDateTime
        }).OrderBy(x => x.At).ThenBy(x => x.Info.Id))
        {
            if (last == null || groups[^1].Count == 100 || (row.At - last.Value).TotalMinutes > (request.Minutes ?? options.GroupMinutes) ||
                request.Geographic && Metres(groups[^1][0].Extracted, row.Info.Extracted) > (request.Meters ?? options.GroupMeters)) groups.Add([]);
            groups[^1].Add(row.Info);
            last = row.At;
        }
        return groups.Select(g => new ProposedGroup(g[0].Suggested.Date, g.Select(x => x.Id).ToArray(),
            g[0].Extracted?.Latitude, g[0].Extracted?.Longitude)).ToArray();
    }
    public async Task<Receipt> Handle(AcceptGroup request, CancellationToken ct)
    {
        var (row, replay) = await operations.Start(request.Operation, "group", request, ct);
        if (replay) return new(row.Result!.Value, row.ResultVersion!.Value);
        var result = await memories.Handle(new SaveMemory(null, 0, Found(request.Content)), ct);
        row.Finish(result.Id, result.Version);
        return result;
    }
}
