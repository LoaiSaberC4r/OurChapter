using System.Globalization;
using System.Text;
namespace OurChapter.Domain;

public static class SearchText
{
    public static string Clean(string text) => string.Join(" ", text.Normalize().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    public static string Key(string text)
    {
        var builder = new StringBuilder();
        foreach (var c in Clean(text).ToUpperInvariant())
        {
            if (c is >= '\u064B' and <= '\u065F' or '\u0670' or '\u0640') continue;
            builder.Append(c is 'أ' or 'إ' or 'آ' or 'ٱ' ? 'ا' : c);
        }
        return builder.ToString();
    }
}
public sealed class Tag : Versioned, ITenant
{
    public Guid SpaceId { get; init; }
    public string Name { get; private set; } = "";
    public string Normalized { get; private set; } = "";
    public Guid? Author { get; init; }
    public DateTimeOffset? Created { get; init; }
    public static Tag Create(Guid space, string name, Guid user, DateTimeOffset now)
    {
        var tag = new Tag { SpaceId = space, Author = user, Created = now };
        tag.Set(name);
        return tag;
    }
    private void Set(string name)
    {
        Name = SearchText.Clean(Rule.Text(name, 100));
        Normalized = Rule.Text(SearchText.Key(Name), 200);
    }
    public void Rename(int version, string name) { Expect(version); Set(name); Version++; }
}
public sealed record MemoryTag(Guid SpaceId, Guid MemoryId, Guid TagId) : ITenant;
