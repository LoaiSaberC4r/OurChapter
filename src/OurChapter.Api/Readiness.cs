using Microsoft.Extensions.Diagnostics.HealthChecks;
using OurChapter.Infrastructure.Media;
namespace OurChapter.Api;

internal sealed class StorageHealth(PrivateStorage files) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct)
    {
        var key = Guid.NewGuid();
        try
        {
            await using (var handle = files.Create(key, "tmp"))
                await handle.WriteAsync(new byte[] { 1 }, ct);
            return HealthCheckResult.Healthy();
        }
        finally { files.Remove(key, "tmp"); }
    }
}
