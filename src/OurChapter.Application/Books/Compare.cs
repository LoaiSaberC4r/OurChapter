namespace OurChapter.Application.Books;

public sealed record Difference(string Kind, Guid Id, string Change, string[] Fields);
public sealed class Compare(Studio studio) : ISlice
{
    public async Task<List<Difference>> Versions(Guid id, int from, int to, CancellationToken ct)
    {
        var a = await studio.Revision(id, from, ct);
        var b = await studio.Revision(id, to, ct);
        var result = new List<Difference>();
        void Changes<T>(string kind, Guid key, T left, T right, params string[] exclude)
        {
            var fields = typeof(T).GetProperties().Where(p => !exclude.Contains(p.Name) && System.Text.Json.JsonSerializer.Serialize(p.GetValue(left)) != System.Text.Json.JsonSerializer.Serialize(p.GetValue(right)))
                .Select(p => p.Name).Order().ToArray();
            if (fields.Length > 0) result.Add(new(kind, key, "modified", fields));
        }
        Changes("book", id, a, b, "Pages");
        var old = a.Pages.ToDictionary(p => p.Id);
        var current = b.Pages.ToDictionary(p => p.Id);
        foreach (var key in old.Keys.Union(current.Keys).Order())
        {
            if (!old.TryGetValue(key, out var first)) { result.Add(new("page", key, "added", [])); continue; }
            if (!current.TryGetValue(key, out var last)) { result.Add(new("page", key, "removed", [])); continue; }
            Changes("page", key, first, last, "Elements");
            if (Array.IndexOf(a.Pages, first) != Array.IndexOf(b.Pages, last)) result.Add(new("page", key, "modified", ["Position"]));
            var before = first.Elements.ToDictionary(x => x.Id);
            var after = last.Elements.ToDictionary(x => x.Id);
            foreach (var element in before.Keys.Union(after.Keys).Order())
            {
                if (!before.TryGetValue(element, out var left)) result.Add(new("element", element, "added", []));
                else if (!after.TryGetValue(element, out var right)) result.Add(new("element", element, "removed", []));
                else Changes("element", element, left, right);
            }
        }
        return result;
    }
}
