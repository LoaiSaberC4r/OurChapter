namespace OurChapter.Application;

public partial interface IStore
{
    DbSet<Book> Books { get; }
    DbSet<Revision> Revisions { get; }
    Task<List<Books.BookInfo>> ListBooks(Guid space, Guid user, bool? draft, int offset, CancellationToken ct);
}
