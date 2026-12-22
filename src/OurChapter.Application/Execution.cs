using Microsoft.Extensions.DependencyInjection;
namespace OurChapter.Application;

public interface ICommand;
public interface IQuery;
public interface ISlice;
public interface IHandler<in T, R> : ISlice { Task<R> Handle(T request, CancellationToken ct); }
public sealed record Receipt(Guid Id, int Version = 1);
public sealed record Page<T>(IReadOnlyList<T> Items, int Offset, int Limit);
public sealed record Download(Stream Stream, string ContentType, string? FileName = null, Func<CancellationToken, Task<bool>>? Eligible = null);
public sealed class Actor
{
    public Guid User { get; private set; }
    public Guid Session { get; private set; }
    public Guid? Tenant { get; private set; }
    public Guid Space => Tenant ?? throw new Rule("space.required", 403);
    public string Email { get; private set; } = "";
    public string Language { get; private set; } = "en";
    public string[] Muted { get; private set; } = [];
    public void Preferences(string[] muted) => Muted = muted;
    public string Zone { get; private set; } = "UTC";
    public void Bind(Guid user, Guid session, Guid? space, string email, string language, string zone)
        => (User, Session, Tenant, Email, Language, Zone) = (user, session, space, email, language, zone);
}
public sealed class Dispatcher(IServiceProvider services, Library.IAtomic atomic)
{
    public async Task<R> Send<T, R>(T message, CancellationToken ct) where T : notnull
    {
        ct.ThrowIfCancellationRequested();
        if ((message is ICommand) == (message is IQuery)) throw new InvalidOperationException("Specify exactly one request kind");
        foreach (var validator in services.GetServices<IValidator<T>>())
            await validator.ValidateAndThrowAsync(message, ct);
        var handler = services.GetRequiredService<IHandler<T, R>>();
        return message is ICommand
            ? await atomic.Run(() => handler.Handle(message, ct), ct)
            : await handler.Handle(message, ct);
    }
}
public static class Registration
{
    public static IServiceCollection AddSlices(this IServiceCollection services)
    {
        services.AddScoped<Actor>().AddScoped<Dispatcher>().AddSingleton(TimeProvider.System);
        services.AddValidatorsFromAssembly(AssemblyReference.Assembly, includeInternalTypes: true);
        foreach (var type in AssemblyReference.Assembly.GetTypes().Where(t => t.IsClass && !t.IsAbstract && typeof(ISlice).IsAssignableFrom(t)))
        {
            services.AddScoped(type);
            foreach (var contract in type.GetInterfaces().Where(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IHandler<,>)))
                services.AddScoped(contract, type);
        }
        return services;
    }
}
