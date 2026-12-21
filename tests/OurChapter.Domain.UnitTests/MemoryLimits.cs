using OurChapter.Domain;
namespace OurChapter.Domain.UnitTests;

public sealed class MemoryLimits
{
    [Fact]
    public void MultipleCategoriesShareTheSamePrimaryAndDoNotCascade()
    {
        var one = Guid.NewGuid();
        var two = Guid.NewGuid();
        var photo = Guid.NewGuid();
        var row = Memory.Create(Guid.NewGuid(), new("test", new(2025, 1, 1), [photo], [one, two]));
        Assert.All(row.Categories, c => Assert.Equal(row.Id, c.MemoryId));
        row.Detach(one, null, Guid.NewGuid(), DateTimeOffset.UnixEpoch);
        Assert.Equal(two, Assert.Single(row.Categories).CategoryId);
        Assert.Equal(photo, row.Primary);
        Assert.Null(row.Deleted);
    }
    [Fact]
    public void OrderedPhotosAndPrimarySurviveEditsWithinLimit()
    {
        var ids = Enumerable.Range(0, 100).Select(_ => Guid.NewGuid()).ToArray();
        var data = new MemoryContent("day", new(2026, 1, 1), ids, [Guid.NewGuid()], ids[5]);
        var row = Memory.Create(Guid.NewGuid(), data);
        row.Edit(1, data with { Photos = ids.Reverse().ToArray() });
        Assert.Equal(ids[5], row.Primary);
        Assert.Equal(ids[99], row.Photos.OrderBy(p => p.Position).First().AssetId);
        Assert.Throws<Rule>(() => row.Edit(2, data with { Photos = [.. ids, Guid.NewGuid()] }));
        Assert.Throws<Rule>(() => row.Edit(2, data with { Photos = ids[6..] }));
        Assert.Throws<Rule>(() => row.Edit(2, data with { Categories = [] }));
        row.Edit(2, data with { Photos = [ids[0]], Primary = null });
        Assert.Equal(ids[0], row.Primary);
    }
}
