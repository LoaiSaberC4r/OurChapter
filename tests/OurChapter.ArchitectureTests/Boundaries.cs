using System.Xml.Linq;
namespace OurChapter.ArchitectureTests;

public class Boundaries
{
    [Theory]
    [InlineData("Domain", "")]
    [InlineData("Application", "Domain")]
    [InlineData("Infrastructure", "Application,Domain")]
    [InlineData("Api", "Application,Infrastructure")]
    [InlineData("Worker", "Application,Infrastructure")]
    public void DependenciesFollowLayerRules(string project, string allowed)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(dir.FullName, "OurChapter.sln"))) dir = dir.Parent!;
        var path = Path.Combine(dir.FullName, "src", "OurChapter." + project);
        var xml = XDocument.Load(Path.Combine(path, "OurChapter." + project + ".csproj"));
        var names = xml.Descendants("ProjectReference").Select(x => Path.GetFileNameWithoutExtension(x.Attribute("Include")!.Value));
        Assert.Equal(allowed.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(a => "OurChapter." + a).Order(), names.Order());
        if (project == "Domain") Assert.DoesNotContain(xml.Descendants(), x => x.Name.LocalName is "PackageReference" or "FrameworkReference");
        if (project is "Domain" or "Application")
            Assert.DoesNotContain(xml.Descendants("PackageReference"), x => x.Attribute("Include")!.Value.Contains("AspNetCore"));
    }
    [Fact]
    public void DomainIsFrameworkIndependent()
    {
        Assert.All(Domain.AssemblyReference.Assembly.GetReferencedAssemblies(), a => Assert.StartsWith("System", a.Name));
    }
}
