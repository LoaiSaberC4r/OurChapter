namespace OurChapter.Application.Books;

public sealed record RefreshSource(Guid Operation, int Version, int SourceVersion, string[] Fields);
public sealed record RefreshPreview(int Version, int SourceVersion, Canvas Current, Canvas Proposed);

public sealed class SourceChanges(Studio studio, IStore db, Actor actor) : ISlice
{
    public async Task<RefreshPreview> Preview(Guid id, Guid page, CancellationToken ct)
    {
        var book = await studio.Get(id, ct);
        var current = Found(book.Design.Pages.SingleOrDefault(x => x.Id == page));
        var source = Found(await db.Memories.AsNoTracking().SingleOrDefaultAsync(x => x.SpaceId == actor.Space &&
            x.Deleted == null && x.Id == current.SourceMemory, ct));
        var proposed = current with
        {
            Elements = current.Elements.Select(e => e.SourceField switch
            {
                "primary" when e.Kind == "photo" => e with { Media = source.Primary },
                "date" => e with { Text = source.Date.ToString("O") },
                "title" => e with { Text = source.Title },
                "description" => e with { Text = source.Description },
                _ => e
            }).ToArray()
        };
        return new(book.Version, source.Version, current, proposed);
    }
    public async Task<Receipt> Apply(Guid id, Guid page, RefreshSource command, CancellationToken ct)
    {
        var hash = Library.Operations.Fingerprint(new { page, command });
        if (await studio.Duplicate(id, command.Operation, "save", hash, ct) is { } prior) return prior;
        var preview = await Preview(id, page, ct);
        Require(preview.Version == command.Version && preview.SourceVersion == command.SourceVersion, "conflict", 409);
        Require(command.Fields is { Length: > 0 and <= 4 } && command.Fields.All(f => f != null && preview.Current.Elements.Any(e => e.SourceField == f)));
        var book = await studio.Get(id, ct);
        var updated = preview.Current with
        {
            Elements = preview.Current.Elements.Select((e, i) => e.SourceField != null && command.Fields.Contains(e.SourceField)
                ? preview.Proposed.Elements[i] : e).ToArray()
        };
        return await studio.Page(id, new(command.Operation, command.Version, updated, Array.FindIndex(book.Design.Pages, x => x.Id == page)),
            new SourceExpectation(preview.Current.SourceMemory!.Value, command.SourceVersion), hash, ct);
    }
    public async Task<Receipt> Restore(Guid id, int number, Transition request, CancellationToken ct)
    {
        var design = await studio.Revision(id, number, ct);
        if (design.Binding == null && (await studio.Get(id, ct)).Design.Binding != null)
            design = design.UpgradeLegacy();
        return await studio.Save(id, new(request.Operation, request.Version, design, request.LayoutPreview), null,
            Library.Operations.Fingerprint(new { number, request }), ct);
    }
}
