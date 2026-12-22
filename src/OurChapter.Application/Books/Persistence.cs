namespace OurChapter.Application;

public partial interface IStore
{
    DbSet<Book> Books { get; }
    DbSet<Revision> Revisions { get; }
}
