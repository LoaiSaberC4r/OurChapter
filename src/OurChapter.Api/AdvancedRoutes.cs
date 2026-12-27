using FluentValidation;
using OurChapter.Application;
using OurChapter.Application.Accounts;
using OurChapter.Application.Governance;
using OurChapter.Application.Books;
using OurChapter.Application.Library;
using OurChapter.Domain;
namespace OurChapter.Api;

public sealed record AcceptInput(Guid Operation, int Index);
public sealed record CopyRequest(Guid Operation, int Version, string? Title = null);
public sealed record RenameTag(int Version, string Name);
public sealed record MergeTag(int Version, Guid Target, int TargetVersion);

public static class AdvancedRoutes
{
    public static void MapAdvanced(this RouteGroupBuilder api)
    {
        var imports = api.MapGroup("/imports").WithTags("Imports");
        imports.MapPost("/", (Guid operation, string format, HttpRequest request, IImportReader h, CancellationToken ct) =>
            h.Preview(operation, format, request.Body, ct)).Accepts<Stream>("application/octet-stream", "application/zip", "application/json", "text/csv")
            .WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(512_000_000));
        imports.MapGet("/{id:guid}/preview", (Guid id, Imports h, CancellationToken ct) => h.Preview(id, ct));
        imports.MapPut("/{id:guid}/mappings", (Guid id, ImportMapping r, Imports h, IAtomic a, CancellationToken ct) => a.Run(() => h.Map(id, r, ct), ct));
        imports.MapPost("/{id:guid}/confirm", async (Guid id, ConfirmImport r, Dispatcher d, CancellationToken ct) =>
            TypedResults.Accepted((string?)null, await d.Send<ConfirmImport, Receipt>(r with { Preview = id }, ct)));
        Track(imports, "import");
        imports.MapGet("/{id:guid}/report", (Guid id, Operations h, CancellationToken ct) => h.Status(id, "import", ct));
        imports.MapPost("/{id:guid}/retry", (Guid id, Operations h, IAtomic a, CancellationToken ct) => a.Run(() => h.Control(id, "import", true, ct), ct));
        imports.MapPost("/{id:guid}/reverse", (Guid id, Guid operation, Dispatcher d, CancellationToken ct) =>
            d.Send<ReverseImport, Receipt>(new(id, operation), ct));
        Track(imports.MapGroup("/reversals"), "reverse");
        var books = api.MapGroup("/books").WithTags("Generation");
        books.MapPost("/generation/preview", async (Generate r, Generation h, IValidator<Generate> validator, CancellationToken ct) =>
        {
            await validator.ValidateAndThrowAsync(r, ct);
            var preview = await h.Compose(r, ct);
            return new GenerationPreview(preview.Sources.Length, preview.Choices.Select(x => x.Design.Pages.Length).ToArray(), preview.Sources);
        });
        var jobs = books.MapGroup("/generation/jobs");
        Track(jobs, "generation");
        jobs.MapGet("/", (Generation h, CancellationToken ct) => h.Pending(ct));
        jobs.MapPost("/", async (Generate r, Dispatcher d, CancellationToken ct) =>
            TypedResults.Accepted((string?)null, await d.Send<Generate, Receipt>(r, ct)));
        jobs.MapGet("/{id:guid}/proposals", (Guid id, Generation h, CancellationToken ct) => h.Read(id, ct));
        jobs.MapPost("/{id:guid}/accept", (Guid id, AcceptInput r, Dispatcher d, CancellationToken ct) =>
            d.Send<AcceptProposal, Receipt>(new(id, r.Operation, r.Index), ct));
        books.MapPost("/{id:guid}/regeneration", (Guid id, Generate r, Dispatcher d, CancellationToken ct) =>
            d.Send<Generate, Receipt>(r with { Book = id }, ct));
        books.MapPost("/{id:guid}/regeneration/{proposalId:guid}/accept", (Guid id, Guid proposalId, AcceptInput r, Dispatcher d, CancellationToken ct) =>
            d.Send<AcceptProposal, Receipt>(new(proposalId, r.Operation, r.Index, id), ct));
        books.MapGet("/{id:guid}/quality", async (Guid id, Studio studio, Generation h, CancellationToken ct) =>
            await h.Quality((await studio.Get(id, ct)).Design, ct));
        var history = api.MapGroup("/activities").WithTags("Activity");
        history.MapGet("/", (Guid? before, ISharedActivity h, CancellationToken ct) => h.List(0, ct, before));
        history.MapGet("/personal", (Guid? before, ISharedActivity h, CancellationToken ct) => h.List(0, ct, before, true));
        history.MapPost("/export", (Guid operation, Application.Publishing.Publishing h, CancellationToken ct) =>
            h.Queue(new(operation, "activity"), ct));
        api.MapGet("/memories/{id:guid}/activities", (Guid id, Guid? before, ISharedActivity h, CancellationToken ct) => h.List(0, ct, before, false, "memory", id));
        api.MapGet("/books/{id:guid}/activities", (Guid id, Guid? before, ISharedActivity h, CancellationToken ct) => h.List(0, ct, before, false, "book", id));
        api.MapGet("/books/{id:guid}/versions/compare", (Guid id, int from, int to, Compare h, CancellationToken ct) => h.Versions(id, from, to, ct));
        var account = api.MapGroup("/account").WithTags("Account");
        account.MapGet("/security", (IAccounts h, CancellationToken ct) => h.Summary(ct));
        account.MapGet("/security/history", (IAccounts h, CancellationToken ct) => h.History(ct));
        account.MapPost("/sessions/{id:guid}/revoke", (Guid id, IAccounts h, CancellationToken ct) => h.Revoke(id, ct));
        account.MapPost("/sessions/revoke-others", (IAccounts h, CancellationToken ct) => h.RevokeSessions(false, ct));
        account.MapPost("/sessions/revoke-all", (IAccounts h, CancellationToken ct) => h.RevokeSessions(true, ct));
        var search = api.MapGroup("/search").WithTags("Search");
        search.MapGet("/", ([AsParameters] SearchRequest request, Dispatcher d, CancellationToken ct) => d.Send<SearchRequest, List<SearchHit>>(request, ct));
        search.MapGet("/suggestions", (string q, Dispatcher d, CancellationToken ct) => d.Send<SearchRequest, List<SearchHit>>(new(q, Limit: 8), ct));
        search.MapGet("/saved", (ISearchService h, CancellationToken ct) => h.List(ct));
        search.MapPost("/saved", (SearchFilter request, ISearchService h, CancellationToken ct) => h.Save(null, request, ct));
        search.MapPut("/saved/{id:guid}", (Guid id, SearchFilter request, ISearchService h, CancellationToken ct) => h.Save(id, request, ct));
        search.MapDelete("/saved/{id:guid}", (Guid id, int version, ISearchService h, CancellationToken ct) => h.Remove(id, version, ct));
        var tags = api.MapGroup("/tags").WithTags("Tags");
        tags.MapGet("/", (int? offset, TagManager h, CancellationToken ct) => h.List(null, null, offset ?? 0, ct));
        tags.MapGet("/suggestions", (string q, TagManager h, CancellationToken ct) => h.List(q, null, 0, ct));
        tags.MapGet("/{id:guid}/usage", async (Guid id, TagManager h, CancellationToken ct) =>
            Rule.Found((await h.List(null, id, 0, ct)).SingleOrDefault()));
        tags.MapPut("/{id:guid}", (Guid id, RenameTag r, Dispatcher d, CancellationToken ct) =>
            d.Send<TagChange, Receipt>(new(id, r.Version, Rule.Text(r.Name, 100)), ct));
        tags.MapPost("/{id:guid}/merge", (Guid id, MergeTag r, Dispatcher d, CancellationToken ct) =>
            d.Send<TagChange, Receipt>(new(id, r.Version, null, r.Target, r.TargetVersion), ct));
        tags.MapDelete("/{id:guid}", (Guid id, int version, Dispatcher d, CancellationToken ct) =>
            d.Send<TagChange, Receipt>(new(id, version), ct));
        var memories = api.MapGroup("/memories").WithTags("Memories");
        memories.MapPost("/{id:guid}/duplicate", (Guid id, CopyRequest r, Dispatcher d, CancellationToken ct) =>
            d.Send<DuplicateMemory, Receipt>(new(id, r.Version, r.Operation, r.Title), ct));
        memories.MapGet("/{id:guid}/duplicate-suggestions", (Guid id, MediaInsights h, CancellationToken ct) => h.Duplicates(id, ct));
        memories.MapGet("/{id:guid}/quality", (Guid id, MediaInsights h, CancellationToken ct) => h.MemoryQuality(id, ct));
        var media = api.MapGroup("/media").WithTags("Media");
        media.MapGet("/{id:guid}/metadata", (Guid id, MediaInsights h, CancellationToken ct) => h.Metadata(id, ct));
        media.MapGet("/{id:guid}/quality", (Guid id, double? widthMm, double? heightMm, MediaInsights h, CancellationToken ct) => h.Quality(id, widthMm, heightMm, ct));
        media.MapGet("/{id:guid}/similar", (Guid id, MediaInsights h, CancellationToken ct) => h.Similar(id, ct));
        media.MapPost("/grouping/preview", (GroupInput r, MediaInsights h, CancellationToken ct) => h.Group(r, ct));
        media.MapPost("/grouping/accept", (AcceptGroup r, Dispatcher d, CancellationToken ct) => d.Send<AcceptGroup, Receipt>(r, ct));
        var bulk = memories.MapGroup("/bulk-operations");
        bulk.MapPost("/", async (BulkRequest request, Dispatcher d, CancellationToken ct) =>
            TypedResults.Accepted((string?)null, await d.Send<BulkRequest, Receipt>(request, ct)));
        bulk.MapGet("/", (bool restore, int? offset, Operations h, CancellationToken ct) => h.RecentBulk(restore, offset ?? 0, ct));
        Track(bulk, "bulk");
    }
    private static void Track(RouteGroupBuilder routes, string kind)
    {
        routes.MapGet("/{id:guid}", (Guid id, Operations h, CancellationToken ct) => h.Status(id, kind, ct));
        routes.MapGet("/{id:guid}/items", (Guid id, int? offset, Operations h, CancellationToken ct) => h.List(id, kind, offset ?? 0, ct));
        routes.MapPost("/{id:guid}/cancel", (Guid id, Operations h, IAtomic atomic, CancellationToken ct) =>
            atomic.Run(() => h.Control(id, kind, false, ct), ct));
    }
}
