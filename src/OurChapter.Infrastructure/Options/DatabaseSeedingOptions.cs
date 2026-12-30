namespace OurChapter.Infrastructure.Options;

public sealed class DatabaseSeedingOptions
{
    public bool Admin { get; set; } = true;

    public bool DefaultCategories { get; set; } = true;

    public bool StudioCatalog { get; set; } = true;

    public bool Fonts { get; set; } = true;

    public bool SpaceThemes { get; set; } = true;

    public bool PlatformSettings { get; set; } = true;

    public bool AnyEnabled =>
        Admin || DefaultCategories || StudioCatalog || Fonts || SpaceThemes || PlatformSettings;

    public string[] EnabledGroups()
    {
        var groups = new List<string>(6);
        if (Admin) groups.Add(nameof(Admin));
        if (DefaultCategories) groups.Add(nameof(DefaultCategories));
        if (StudioCatalog) groups.Add(nameof(StudioCatalog));
        if (Fonts) groups.Add(nameof(Fonts));
        if (SpaceThemes) groups.Add(nameof(SpaceThemes));
        if (PlatformSettings) groups.Add(nameof(PlatformSettings));
        return [.. groups];
    }

    public string[] DisabledGroups()
    {
        var groups = new List<string>(6);
        if (!Admin) groups.Add(nameof(Admin));
        if (!DefaultCategories) groups.Add(nameof(DefaultCategories));
        if (!StudioCatalog) groups.Add(nameof(StudioCatalog));
        if (!Fonts) groups.Add(nameof(Fonts));
        if (!SpaceThemes) groups.Add(nameof(SpaceThemes));
        if (!PlatformSettings) groups.Add(nameof(PlatformSettings));
        return [.. groups];
    }
}
