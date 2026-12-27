namespace OurChapter.Domain;

public sealed class Book : Recoverable
{
    private Book() { }
    public string Title { get; private set; } = "";
    public string Snapshot { get; private set; } = "";
    public int StorageVersion { get; private set; }
    public int PageCount { get; private set; }
    public int ChapterCount { get; private set; }
    public Guid? CoverMediaId { get; private set; }
    public int PayloadBytes { get; private set; }
    public DateTimeOffset? Created { get; private set; }
    public DateTimeOffset? Updated { get; private set; }
    public void Stamp(DateTimeOffset at, bool created)
    {
        if (created) Created = at;
        Updated = at;
    }
    public bool Final { get; private set; }
    public int Cursor { get; private set; } = 1;
    public int? Redo { get; private set; }
    public int[]? RedoTrail { get; private set; }
    private void ClearRedo()
    {
        Redo = null;
        RedoTrail = null;
    }
    public static int CountChapters(Design design) =>
        design.Binding != null
            ? design.Binding.Chapters.Length
            : design.Pages.Select(p => p.Chapter).Where(c => c != null).Distinct(StringComparer.Ordinal).Count();

    public void ApplyPageBackedMetadata(string headerJson, Design design, int payloadBytes)
    {
        StorageVersion = 1;
        Title = design.Title;
        Snapshot = headerJson;
        PageCount = design.Pages.Length;
        ChapterCount = CountChapters(design);
        CoverMediaId = design.Cover;
        PayloadBytes = payloadBytes;
    }

    public static Book Draft(Guid space, Design design)
    {
        var snapshot = design.Snapshot();
        return new()
        {
            SpaceId = space,
            Title = design.Title,
            Snapshot = snapshot,
            StorageVersion = 0,
            PageCount = design.Pages.Length,
            ChapterCount = CountChapters(design),
            CoverMediaId = design.Cover,
            PayloadBytes = snapshot.Length
        };
    }

    public static Book DraftPageBacked(Guid space, Design design, string headerJson, int payloadBytes) => new()
    {
        SpaceId = space,
        Title = design.Title,
        Snapshot = headerJson,
        StorageVersion = 1,
        PageCount = design.Pages.Length,
        ChapterCount = CountChapters(design),
        CoverMediaId = design.Cover,
        PayloadBytes = payloadBytes
    };

    public Revision Record(Guid user, Guid operation, string action, int? parent = null, string? snapshot = null)
    {
        Rule.Require(operation != Guid.Empty);
        return new(SpaceId, Id, user, Version, operation, snapshot ?? Snapshot, action, parent);
    }

    public Revision Save(int expected, Guid user, Guid operation, Design design)
    {
        Editable(expected);
        Rule.Require(design.Binding != null || Design.Parse(Snapshot).Binding == null, "canvas.upgrade", 409);
        var json = design.Snapshot();
        var prior = Cursor;
        Advance(expected); Cursor = Version; ClearRedo();
        Title = design.Title; Snapshot = json; StorageVersion = 0;
        PageCount = design.Pages.Length; ChapterCount = CountChapters(design);
        CoverMediaId = design.Cover; PayloadBytes = json.Length;
        return Record(user, operation, "save", prior, json);
    }

    public Revision SavePageBacked(int expected, Guid user, Guid operation, Design design, string headerJson, string fullSnapshot, int payloadBytes)
    {
        Editable(expected);
        Rule.Require(design.Binding != null || Design.Parse(Snapshot).Binding == null, "canvas.upgrade", 409);
        var prior = Cursor;
        Advance(expected); Cursor = Version; ClearRedo();
        ApplyPageBackedMetadata(headerJson, design, payloadBytes);
        return Record(user, operation, "save", prior, fullSnapshot);
    }

    public Revision SaveSinglePage(int expected, Guid user, Guid operation, int nextPageCount, int nextPayloadBytes, string revisionSnapshot)
    {
        Editable(expected);
        Rule.Require(StorageVersion == 1, "book.state", 409);
        Rule.Require(nextPageCount is >= 0 and <= 500, "book.limit", 409);
        Rule.Require(nextPayloadBytes <= 4_000_000, "canvas.large", 413);
        var prior = Cursor;
        Advance(expected); Cursor = Version; ClearRedo();
        PageCount = nextPageCount;
        PayloadBytes = nextPayloadBytes;
        return Record(user, operation, "save", prior, revisionSnapshot);
    }

    public Revision ChangeState(int expected, Guid user, Guid operation, bool finalize, string? fullSnapshot = null)
    {
        Expect(expected);
        var hasPages = StorageVersion == 1 ? PageCount > 0 : Design.Parse(Snapshot).Pages.Length > 0;
        Rule.Require(Deleted == null && Final != finalize && (!finalize || hasPages), "book.state", 409);
        Advance(expected); Final = finalize; ClearRedo();
        return Record(user, operation, finalize ? "finalize" : "reopen", snapshot: fullSnapshot ?? Snapshot);
    }

    public Revision Navigate(int expected, Guid user, Guid operation, Revision head, Revision target, bool redo,
        string? pageBackedHeader = null, Design? restoredDesign = null, int? payloadBytes = null)
    {
        Editable(expected);
        Rule.Require(head.BookId == Id && target.BookId == Id && head.Number == Cursor && (redo
            ? Redo == target.Number && target.Parent == head.Number && target.Author == user : head.Parent == target.Number && head.Author == user), "history.conflict", 409);
        var restored = restoredDesign ?? Design.Parse(target.Snapshot);
        var upgraded = restored.Binding == null && Design.Parse(Snapshot).Binding != null
            ? restored.UpgradeLegacy() : restored;
        var fullSnapshot = ReferenceEquals(upgraded, restored) ? target.Snapshot : upgraded.Snapshot();
        if (redo)
        {
            if (RedoTrail is { Length: > 0 } trail)
            {
                Redo = trail[^1];
                RedoTrail = trail.Length > 1 ? trail[..^1] : null;
            }
            else ClearRedo();
        }
        else
        {
            if (Redo is int next) RedoTrail = [.. RedoTrail ?? [], next];
            Redo = Cursor;
        }
        Cursor = target.Number;
        Advance(expected);
        if (pageBackedHeader != null && payloadBytes.HasValue)
            ApplyPageBackedMetadata(pageBackedHeader, upgraded, payloadBytes.Value);
        else
        {
            StorageVersion = 0;
            Snapshot = fullSnapshot; Title = upgraded.Title;
            PageCount = upgraded.Pages.Length; ChapterCount = CountChapters(upgraded);
            CoverMediaId = upgraded.Cover; PayloadBytes = fullSnapshot.Length;
        }
        return Record(user, operation, redo ? "redo" : "undo", snapshot: fullSnapshot);
    }

    public void EnsureEditable(int version) => Editable(version);

    private void Editable(int version)
    {
        Expect(version);
        Rule.Require(!Final && Deleted == null, "book.locked", 409);
    }
}

public sealed class BookPage : ITenant
{
    public Guid SpaceId { get; init; }
    public Guid BookId { get; init; }
    public Guid PageId { get; init; }
    public int Position { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public string? Chapter { get; set; }
    public Guid? ChapterId { get; set; }
    public string? CoverSide { get; set; }
    public Guid? Spread { get; set; }
    public Guid? SourceMemory { get; set; }
    public string CanvasJson { get; set; } = "";
}

public sealed class BookElementKey : ITenant
{
    public Guid SpaceId { get; init; }
    public Guid BookId { get; init; }
    public Guid PageId { get; init; }
    public Guid KeyId { get; init; }
    public bool IsGroup { get; set; }
}

public sealed record Revision(Guid SpaceId, Guid BookId, Guid Author, int Number, Guid Operation, string Snapshot, string Action, int? Parent) : ITenant
{
    public DateTimeOffset? Recorded { get; init; }
    public string? RequestHash { get; init; }
}

public sealed class Bookmark : ITenant
{
    public Guid SpaceId { get; init; }
    public Guid BookId { get; init; }
    public int Revision { get; init; }
    public Guid UserId { get; init; }
    public Guid PageId { get; set; }
}
