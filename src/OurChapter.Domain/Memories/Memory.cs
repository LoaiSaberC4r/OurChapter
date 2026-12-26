namespace OurChapter.Domain;

public abstract class Recoverable : Versioned, ITenant
{
    public Guid SpaceId { get; protected init; }
    public DateTimeOffset? Deleted { get; private set; }
    public void Delete(int version, DateTimeOffset now)
    {
        Rule.Require(Deleted == null);
        Advance(version); Deleted = now;
    }
    public void Restore(int version, DateTimeOffset now)
    {
        Rule.Require(Deleted > now.AddDays(-30), "recovery.expired", 409);
        Advance(version); Deleted = null;
    }
}
public sealed record MemoryContent(string Title, DateOnly Date, Guid[] Photos, Guid[] Categories, Guid? Primary = null,
    string? Description = null, string? Location = null, string[]? Tags = null, Guid[]? Extras = null, string[]? Links = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    double? Latitude = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    double? Longitude = null)
{
    public Guid Validate()
    {
        Rule.Text(Title, 200);
        Rule.Require(Latitude == null && Longitude == null ||
            Latitude is >= -90 and <= 90 && Longitude is >= -180 and <= 180, "coordinates.invalid");
        Rule.Require(Date != default, "date.required");
        Rule.Require(Photos is { Length: > 0 and <= 100 } && !Photos.Contains(Guid.Empty) && Photos.Distinct().Count() == Photos.Length, "photos.invalid");
        Rule.Require(Categories is { Length: > 0 and <= 100 } && !Categories.Contains(Guid.Empty) && Categories.Distinct().Count() == Categories.Length, "categories.invalid");
        var selected = Primary ?? (Photos!.Length == 1 ? Photos[0] : Guid.Empty);
        Rule.Require(Photos!.Contains(selected), "primary.invalid");
        Rule.Require((Tags?.Length ?? 0) <= 100 && (Tags ?? []).All(t => !string.IsNullOrWhiteSpace(t) && t.Length <= 100));
        Rule.Require((Links?.Length ?? 0) <= 100 && (Links ?? []).All(x => Uri.TryCreate(x, UriKind.Absolute, out var uri) && uri.Scheme == "https" && uri.UserInfo == ""));
        Rule.Require((Extras?.Length ?? 0) <= 100 && (Description?.Length ?? 0) <= 20000 && (Location?.Length ?? 0) <= 500);
        return selected;
    }
}
public sealed class Memory : Recoverable
{
    private Memory() { }
    public Guid? Creator { get; private set; }
    public Guid? LastEditor { get; private set; }
    public DateTimeOffset? Created { get; private set; }
    public DateTimeOffset? Updated { get; private set; }
    public void Record(Guid actor, DateTimeOffset now, bool created = false)
    {
        if (created) { Creator = actor; Created = now; }
        Updated = now; LastEditor = actor;
    }
    public void ChangeTags(string[] values, Guid user, DateTimeOffset now)
    {
        Rule.Require(values.Length <= 100 && values.All(t => t.Length is > 0 and <= 100));
        Tags = values.DistinctBy(SearchText.Key).ToArray();
        Record(user, now);
        Version++;
    }
    public void Detach(Guid category, Guid? replacement, Guid user, DateTimeOffset now)
    {
        if (categories.All(c => c.CategoryId != category)) return;
        Rule.Require(categories.Count > 1 || replacement.HasValue && replacement != category, "categories.replacement", 409);
        categories.RemoveAll(c => c.CategoryId == category);
        if (categories.Count == 0) categories.Add(new(SpaceId, Id, replacement!.Value));
        Record(user, now);
        Version++;
    }
    public string Title { get; private set; } = "";
    public DateOnly Date { get; private set; }
    public Guid Primary { get; private set; }
    public string? Description { get; private set; }
    public double? Latitude { get; private set; }
    public double? Longitude { get; private set; }
    public string? Location { get; private set; }
    public string[] Tags { get; private set; } = [];
    public string[] Links { get; private set; } = [];
    public Guid[] Extras { get; private set; } = [];
    private readonly List<MemoryCategory> categories = [];
    private readonly List<MemoryPhoto> photos = [];
    public IReadOnlyList<MemoryCategory> Categories => categories;
    public IReadOnlyList<MemoryPhoto> Photos => photos;
    public static Memory Create(Guid space, MemoryContent data)
    {
        var memory = new Memory { SpaceId = space };
        memory.Apply(data);
        return memory;
    }
    public void Edit(int version, MemoryContent data)
    {
        Rule.Require(Deleted == null);
        Expect(version); Apply(data); Version++;
    }
    private void Apply(MemoryContent data)
    {
        Primary = data.Validate();
        Latitude = data.Latitude;
        Longitude = data.Longitude;
        Date = data.Date; Title = data.Title.Trim(); Description = data.Description; Location = data.Location;
        Tags = (data.Tags ?? []).Select(SearchText.Clean).DistinctBy(SearchText.Key).ToArray(); Links = data.Links ?? []; Extras = data.Extras ?? [];
        categories.RemoveAll(x => !data.Categories.Contains(x.CategoryId));
        photos.RemoveAll(x => !data.Photos.Contains(x.AssetId));
        foreach (var id in data.Categories.Except(categories.Select(x => x.CategoryId)).ToArray()) categories.Add(new(SpaceId, Id, id));
        foreach (var id in data.Photos.Except(photos.Select(x => x.AssetId)).ToArray()) photos.Add(new(SpaceId, Id, id));
        foreach (var photo in photos) photo.Position = Array.IndexOf(data.Photos, photo.AssetId);
    }
}
public sealed record MemoryPhoto(Guid SpaceId, Guid MemoryId, Guid AssetId) : ITenant { public int Position { get; internal set; } }
public sealed record MemoryCategory(Guid SpaceId, Guid MemoryId, Guid CategoryId) : ITenant;
