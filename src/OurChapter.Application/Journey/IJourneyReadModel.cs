namespace OurChapter.Application.Journey;

public interface IJourneyReadModel
{
    IQueryable<Space> Spaces { get; }
    IQueryable<Memory> Memories { get; }
    IQueryable<Asset> Assets { get; }
    IQueryable<Book> Books { get; }
}
