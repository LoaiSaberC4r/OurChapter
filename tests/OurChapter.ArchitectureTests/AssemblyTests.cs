namespace OurChapter.ArchitectureTests;

public sealed class AssemblyTests
{
    [Fact]
    public void ApplicationCannotSeeTransportProvidersOrPersistenceAdapters()
    {
        var references = Application.AssemblyReference.Assembly.GetReferencedAssemblies();
        Assert.DoesNotContain(references, r => r.Name!.StartsWith("OurChapter.Infrastructure", StringComparison.Ordinal) ||
            r.Name.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal) || r.Name.StartsWith("BuildingBlock", StringComparison.Ordinal)
            || r.Name is "OurChapter.Api" or "OurChapter.Worker" or "Microsoft.EntityFrameworkCore.SqlServer" or "MailKit" or "Microsoft.Playwright");
    }
    [Fact]
    public void RequestHandlersAreInFeatureNamespaces()
    {
        var handlers = Application.AssemblyReference.Assembly.GetTypes().Where(t => t.IsClass && typeof(Application.ISlice).IsAssignableFrom(t)).ToArray();
        Assert.NotEmpty(handlers);
        Assert.All(handlers, x => Assert.StartsWith("OurChapter.Application.", x.Namespace));
    }
}
