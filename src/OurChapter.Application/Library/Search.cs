namespace OurChapter.Application.Library;

public sealed record SearchRequest(string Q, string? Kind = null, int Offset = 0, int Limit = 30, DateOnly? From = null,
    DateOnly? Until = null, Guid? Category = null, Guid? Tag = null) : IQuery;
public sealed record SearchHit(Guid Id, string Kind, string Title, string? Summary, Guid? Preview, int Score, Guid? Book = null);
public sealed record SearchFilter(string Name, SearchRequest Filter, int Version = 0);
public sealed record SavedFilter(Guid Id, string Name, SearchRequest Filter, int Version);
public sealed class SearchValidator : AbstractValidator<SearchRequest>
{
    public SearchValidator()
    {
        RuleFor(x => x.Q).NotEmpty().MaximumLength(200).Must(s => !string.IsNullOrWhiteSpace(s) && SearchText.Key(s).Length > 0);
        RuleFor(x => x.Kind).Must(k => k is null or "memory" or "category" or "tag" or "media" or "book" or "chapter" or "page" or "capsule");
        RuleFor(x => x.Offset).InclusiveBetween(0, 2000);
        RuleFor(x => x.Limit).InclusiveBetween(1, 100);
        RuleFor(x => x.Until).Must((r, d) => d == null || r.From == null || d >= r.From);
    }
}

public interface ISearchService
{
    Task<List<SearchHit>> Search(SearchRequest request, CancellationToken ct);
    Task<List<SavedFilter>> List(CancellationToken ct);
    Task<Receipt> Save(Guid? id, SearchFilter request, CancellationToken ct);
    Task Remove(Guid id, int version, CancellationToken ct);
}
public sealed class Search(ISearchService provider) : IHandler<SearchRequest, List<SearchHit>>
{
    public Task<List<SearchHit>> Handle(SearchRequest request, CancellationToken ct) => provider.Search(request, ct);
}
