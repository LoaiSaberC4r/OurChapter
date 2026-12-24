using System.Text.Json;
using OurChapter.Application.Books;
using OurChapter.Application.Library;
namespace OurChapter.Infrastructure;

internal sealed class GenerationJob(Access access, Actor actor, Operations operations, Generation generator, Media.PrivateStorage files)
    : StagedJob(files)
{
    public override string Kind => "generation";
    private Proposals? proposals;
    private async Task<Operation> Current(Job job, CancellationToken ct)
    {
        Require(job.SessionId.HasValue && await access.Bind(job.UserId, job.SessionId.Value, ct) && actor.Space == job.SpaceId, "auth.denied", 403);
        return await operations.Get(job.Target, Kind, ct);
    }
    public override async Task Run(Job job, CancellationToken ct)
    {
        var row = await Current(job, ct);
        proposals = await generator.Compose(JsonSerializer.Deserialize<Generate>(row.Parameters!)!, ct);
    }
    public override async Task<bool> Complete(Job job, CancellationToken ct)
    {
        var row = await Current(job, ct);
        await generator.Check(row, proposals!, ct);
        row.Publish(JsonSerializer.Serialize(proposals));
        return false;
    }
}
