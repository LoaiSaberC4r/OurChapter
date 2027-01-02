namespace OurChapter.Domain;

public sealed class CatalogItem : Versioned
{
    private CatalogItem() { }
    public string Kind { get; private set; } = "";
    public string English { get; private set; } = "";
    public string Arabic { get; private set; } = "";
    public string? Definition { get; private set; }
    public bool Published { get; private set; }
    public static CatalogItem Create(string kind, string english, string arabic, string? definition, Guid? id = null)
    {
        Rule.Require(id is null || id.Value != Guid.Empty);
        Rule.Require(kind is "category" or "template" or "theme" or "space-theme" or "font" or "sticker" or "frame" or "decoration" or "background" or "setting");
        if (kind == "category") CategoryStyle.Parse(definition);
        return new CatalogItem
        {
            Id = id ?? Guid.CreateVersion7(),
            Kind = kind,
            English = Rule.Text(english, 200),
            Arabic = Rule.Text(arabic, 200),
            Definition = definition,
            Published = true
        };
    }
    public void Update(int version, string english, string arabic, string? definition, bool published)
    {
        if (Kind == "category") CategoryStyle.Parse(definition);
        Advance(version); English = Rule.Text(english, 200); Arabic = Rule.Text(arabic, 200); Definition = definition; Published = published;
    }
    public void RefreshSeedDefinition(string? definition)
    {
        if (Version != 1 || !Published) return;
        if (Kind == "category") CategoryStyle.Parse(definition);
        Definition = definition;
    }
}

public sealed class CatalogAsset : Entity
{
    private CatalogAsset() { }
    public string Kind { get; private set; } = "";
    public string Mime { get; private set; } = "";
    public string FileName { get; private set; } = "";
    public long Size { get; private set; }
    public string Hash { get; private set; } = "";
    public Guid UploadedBy { get; private set; }
    public DateTimeOffset Created { get; private set; }

    public static CatalogAsset Create(string kind, string mime, string fileName, long size, string hash, Guid uploadedBy, DateTimeOffset now, Guid? id = null)
    {
        Rule.Require(id is null || id.Value != Guid.Empty);
        Rule.Require(kind is "font" or "artwork" && size > 0 && !string.IsNullOrWhiteSpace(mime), "catalog.asset");
        var cleanName = string.IsNullOrWhiteSpace(fileName) ? "asset" : fileName.Trim();
        if (cleanName.Length > 160) cleanName = cleanName[..160];
        return new CatalogAsset
        {
            Id = id ?? Guid.CreateVersion7(),
            Kind = kind,
            Mime = mime,
            FileName = cleanName,
            Size = size,
            Hash = hash,
            UploadedBy = uploadedBy,
            Created = now
        };
    }
}
