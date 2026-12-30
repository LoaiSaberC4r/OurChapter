namespace OurChapter.Infrastructure.Options;

public sealed class InitialAdminOptions
{
    public const string SectionName = "InitialAdmin";

    public string Email { get; set; } = "";

    public string Password { get; set; } = "";

    public string DisplayName { get; set; } = "OurChapter Admin";
}
