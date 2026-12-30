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
}
