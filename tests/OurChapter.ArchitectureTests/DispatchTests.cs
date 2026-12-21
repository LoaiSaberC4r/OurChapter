using OurChapter.Application;
namespace OurChapter.ArchitectureTests;
public sealed class DispatchTests
{
    [Fact]
    public void EachRequestHasOneHandlerAndOneKind()
    {
        var contracts = typeof(Dispatcher).Assembly.GetTypes().SelectMany(t => t.GetInterfaces())
            .Where(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IHandler<,>))
            .Select(i => i.GenericTypeArguments[0]).ToList();
        var requests = typeof(Dispatcher).Assembly.GetTypes().Where(t => t.IsClass && !t.IsAbstract &&
            (typeof(IQuery).IsAssignableFrom(t) || typeof(ICommand).IsAssignableFrom(t)));
        Assert.All(requests, t =>
        {
            Assert.NotEqual(typeof(IQuery).IsAssignableFrom(t), typeof(ICommand).IsAssignableFrom(t));
            Assert.Single(contracts, r => r == t);
        });
    }
}
