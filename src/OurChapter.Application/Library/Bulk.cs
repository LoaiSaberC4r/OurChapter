using System.Text.Json;
using OurChapter.Application.Governance;
using Publisher = OurChapter.Application.Publishing.Publishing;

namespace OurChapter.Application.Library;

public sealed record DuplicateMemory(Guid Source, int Version, Guid Operation, string? Title = null) : ICommand;
public sealed record Selection(Guid Id, int Version);
public sealed record BulkRequest(Guid Operation, string Action, Selection[] Items, Guid[]? Categories = null,
    string[]? Tags = null, DateOnly? Date = null) : ICommand;

public sealed class BulkValidator : AbstractValidator<BulkRequest>
{
    public BulkValidator()
    {
        RuleFor(x => x.Operation).NotEmpty();
        RuleFor(x => x.Items).NotEmpty().Must(x => x is { Length: <= 1000 } && x.All(i => i != null && i.Id != Guid.Empty && i.Version > 0));
        RuleFor(x => x.Action).Must((x, action) => action switch
        {
            "addCategories" or "removeCategories" or "replaceCategories" =>
                x.Categories is { Length: > 0 and <= 100 } && !x.Categories.Contains(Guid.Empty),
            "addTags" or "removeTags" => x.Tags is { Length: > 0 and <= 100 } && x.Tags.All(s =>
                !string.IsNullOrWhiteSpace(s) && s.Length <= 100 && SearchText.Key(s).Length > 0),
            "updateOccurrenceDate" => x.Date.HasValue && x.Date.Value != default,
            "softDelete" or "restore" or "export" => true,
            _ => false
        });
    }
}

public sealed class Bulk(IStore db, Actor actor, Operations operations, Memories memories, Recovery recovery, Publisher publisher)
    : IHandler<BulkRequest, Receipt>, IHandler<DuplicateMemory, Receipt>
{
    public async Task<Receipt> Handle(DuplicateMemory request, CancellationToken ct)
    {
        var (row, replay) = await operations.Start(request.Operation, "duplicate", request, ct);
        if (replay) return new(row.Result!.Value, row.ResultVersion!.Value);
        var original = await memories.Get(request.Source, ct);
        Require(original.Version == request.Version, "conflict", 409);
        var copy = await memories.Handle(new SaveMemory(null, 0, original.Content with { Title = request.Title ?? original.Content.Title }), ct);
        row.Finish(copy.Id, copy.Version);
        return copy;
    }

    public async Task<Receipt> Handle(BulkRequest request, CancellationToken ct)
    {
        var selected = request.Items.Distinct().OrderBy(i => i.Id).ToArray();
        Require(selected.DistinctBy(i => i.Id).Count() == selected.Length, "conflict", 409);
        request = request with
        {
            Items = selected,
            Categories = request.Categories?.Distinct().Order().ToArray(),
            Tags = request.Tags?.Select(SearchText.Clean).DistinctBy(SearchText.Key).Order(StringComparer.Ordinal).ToArray()
        };
        var (row, replay) = await operations.Start(request.Operation, "bulk", request, ct, true);
        if (!replay)
        {
            db.OperationItems.AddRange(selected.Select(i => new OperationItem
            {
                SpaceId = actor.Space,
                OperationId = row.Id,
                Source = i.Id,
                Expected = i.Version
            }));
            operations.Enqueue(row);
        }
        return new(row.Id);
    }

    public async Task<Receipt> Apply(Operation row, OperationItem item, CancellationToken ct)
    {
        var input = JsonSerializer.Deserialize<BulkRequest>(row.Parameters!)!;
        if (input.Action == "restore")
        {
            var memory = Found(await db.Memories.SingleOrDefaultAsync(m => m.SpaceId == actor.Space && m.Id == item.Source && m.Deleted != null, ct));
            memory.Expect(item.Expected);
            var deletion = Found(await db.Deletions.SingleOrDefaultAsync(d => d.SpaceId == actor.Space &&
                d.Target == item.Source && d.Kind == "memory" && !d.Closed, ct));
            return await recovery.DecideCore(deletion.Id, "restore", deletion.Version, ct);
        }
        var source = await memories.Get(item.Source, ct);
        Require(source.Version == item.Expected, "conflict", 409);
        if (input.Action == "softDelete") return await recovery.DeleteCore(new("memory", source.Id, source.Version), ct);
        if (input.Action == "export") return await publisher.QueueCore(new(item.Id, "memory", source.Id), ct);
        var data = source.Content;
        var updated = input.Action switch
        {
            "addCategories" => data with { Categories = data.Categories.Union(input.Categories!).ToArray() },
            "removeCategories" => data with { Categories = data.Categories.Except(input.Categories!).ToArray() },
            "replaceCategories" => data with { Categories = input.Categories! },
            "addTags" => data with { Tags = (data.Tags ?? []).Concat(input.Tags!).DistinctBy(SearchText.Key).ToArray() },
            "removeTags" => data with { Tags = (data.Tags ?? []).ExceptBy(input.Tags!.Select(SearchText.Key), SearchText.Key).ToArray() },
            "updateOccurrenceDate" => data with { Date = input.Date!.Value },
            _ => throw new Rule("invalid")
        };
        return await memories.Handle(new SaveMemory(source.Id, source.Version, updated), ct);
    }
}
