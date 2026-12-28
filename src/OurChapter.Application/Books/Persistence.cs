namespace OurChapter.Application;

public partial interface IStore
{
    DbSet<Bookmark> Bookmarks { get; }
    DbSet<Book> Books { get; }
    DbSet<BookPage> BookPages { get; }
    DbSet<BookElementKey> BookElementKeys { get; }
    DbSet<Revision> Revisions { get; }
    Task<List<Books.BookInfo>> ListBooks(Guid space, Guid user, bool? draft, int offset, CancellationToken ct, string? search = null, string? sort = null);
}
