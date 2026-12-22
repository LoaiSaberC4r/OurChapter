namespace OurChapter.Application.Books;

public interface IBookPageReader
{
    Task<Canvas?> Find(Guid book, Guid page, CancellationToken ct);
}

public sealed class BookPages(IBookPageReader reader, IStore db, Actor actor) : ISlice
{
    public async Task<Canvas> Get(Guid book, Guid page, CancellationToken ct)
    {
        var canvas = Found(await reader.Find(book, page, ct));
        var visible = await Studio.AvailableDesign(db, actor.Space, new Design("", [canvas]), ct);
        return visible.Pages[0];
    }
}
