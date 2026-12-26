using System.Net;
using System.Net.Http.Json;
using System.Text;
using OurChapter.Application;
using OurChapter.Application.Accounts;
using OurChapter.Application.Governance;
using OurChapter.Application.Library;
using OurChapter.Domain;

namespace OurChapter.IntegrationTests;

public sealed partial class Flows
{
    [Fact]
    public async Task Phase03CategoriesReorderImpactCountsAndDuplicateNameWork()
    {
        using var alice = FreshClient();
        using var bob = FreshClient();
        using var outsider = FreshClient();
        var (_, photo, prior) = await WithMemory(alice);
        var invite = await InvitePartner(alice, bob);
        (await bob.PostAsJsonAsync(Api + "invitations/accept", invite, Ct)).EnsureSuccessStatusCode();
        await WithMemory(outsider);

        var initial = (await alice.GetFromJsonAsync<CategoryView[]>(Api + "categories", Ct))!;
        var defaultCat = Assert.Single(initial, x => x.MemoryCount == 1);
        Assert.Equal(1, defaultCat.MemoryCount);

        // Duplicate name rejected (including case/whitespace normalization)
        var duplicateRes = await alice.PostAsJsonAsync(Api + "categories", new CategoryInput("  " + defaultCat.Name.ToLowerInvariant() + "  ", null, 1), Ct);
        Assert.Equal(HttpStatusCode.Conflict, duplicateRes.StatusCode);
        Assert.Contains("category.duplicate", await duplicateRes.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);

        // Create two custom categories
        var custom1 = await Create(alice, "categories", new CategoryInput("Travel", photo, initial.Length, false, 0, "plane", "#c86d51", "Trips together"));
        var custom2 = await Create(bob, "categories", new CategoryInput("Food", null, initial.Length + 1, false, 0, "utensils", "#4e7c6d", "Dinners"));

        var list = (await alice.GetFromJsonAsync<CategoryView[]>(Api + "categories", Ct))!;
        Assert.Equal(initial.Length + 2, list.Length);
        Assert.Equal(0, list.Single(x => x.Id == custom1.Id).MemoryCount);

        // Atomic reorder reverses full list and advances versions
        var reversed = list.Reverse().ToArray();
        var reversedOrder = new CategoryReorderInput(reversed.Select(x => new CategoryOrderItem(x.Id, x.Version)).ToArray());
        var reordered = await (await alice.PutAsJsonAsync(Api + "categories/reorder", reversedOrder, Ct))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<CategoryView[]>(Ct);
        Assert.NotNull(reordered);
        Assert.Equal(reversed.Select(x => x.Id), reordered!.Select(x => x.Id));
        Assert.Equal(Enumerable.Range(0, list.Length), reordered.Select(x => x.Position));

        // Stale version reorder fails with 409 conflict
        Assert.Equal(HttpStatusCode.Conflict, (await bob.PutAsJsonAsync(Api + "categories/reorder", reversedOrder, Ct)).StatusCode);

        // Cross-space isolation on impact and reorder
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync(Api + $"categories/{custom1.Id}/impact", Ct)).StatusCode);

        // Create exclusive memory in custom1 and shared memory in custom1 + custom2
        var exclusiveMem = await Create(alice, "memories", new MemoryContent("Rome", new(2025, 6, 10), [photo], [custom1.Id]));
        var multiMem = await Create(bob, "memories", new MemoryContent("Pasta", new(2025, 6, 11), [photo], [custom1.Id, custom2.Id]));

        var impact1 = (await alice.GetFromJsonAsync<CategoryImpact>(Api + $"categories/{custom1.Id}/impact", Ct))!;
        Assert.Equal(2, impact1.AffectedMemories);
        Assert.Equal(1, impact1.ExclusiveMemories);
        Assert.True(impact1.ReplacementRequired);

        var impact2 = (await alice.GetFromJsonAsync<CategoryImpact>(Api + $"categories/{custom2.Id}/impact", Ct))!;
        Assert.Equal(1, impact2.AffectedMemories);
        Assert.Equal(0, impact2.ExclusiveMemories);
        Assert.False(impact2.ReplacementRequired);

        // Verify MemoryCount aggregate projection updated accurately
        var refreshed = (await alice.GetFromJsonAsync<CategoryView[]>(Api + "categories", Ct))!;
        Assert.Equal(2, refreshed.Single(x => x.Id == custom1.Id).MemoryCount);
        Assert.Equal(1, refreshed.Single(x => x.Id == custom2.Id).MemoryCount);

        // Delete custom1 with replacement custom2; check deleted item carries human-readable Title
        var custom1Latest = refreshed.Single(x => x.Id == custom1.Id);
        var deletedCat = await Create(alice, "deleted", new RemovalInput("category", custom1.Id, custom1Latest.Version, custom2.Id));
        var deletedCats = (await alice.GetFromJsonAsync<DeletedItem[]>(Api + "deleted?kind=category", Ct))!;
        var deletedRow = Assert.Single(deletedCats, d => d.Id == deletedCat.Id);
        Assert.Equal("Travel", deletedRow.Title);

        // Exclusive memory was reassigned to custom2, multiMem preserved custom2
        var exView = (await bob.GetFromJsonAsync<MemoryView>(Api + $"memories/{exclusiveMem.Id}", Ct))!;
        Assert.Equal(custom2.Id, Assert.Single(exView.Content.Categories));
        var multiView = (await bob.GetFromJsonAsync<MemoryView>(Api + $"memories/{multiMem.Id}", Ct))!;
        Assert.Equal(custom2.Id, Assert.Single(multiView.Content.Categories));
        Assert.NotEqual(Guid.Empty, prior.Id);
    }

    [Fact]
    public async Task Phase03MemoriesProjectionsIdempotencyAndDeletedMetadataWork()
    {
        using var alice = FreshClient();
        using var bob = FreshClient();
        var (_, photo, _) = await WithMemory(alice);
        var invite = await InvitePartner(alice, bob);
        (await bob.PostAsJsonAsync(Api + "invitations/accept", invite, Ct)).EnsureSuccessStatusCode();

        (await alice.PutAsJsonAsync(Api + "account", new Preferences("Alice Founder", "en", "UTC", false), Ct)).EnsureSuccessStatusCode();
        (await bob.PutAsJsonAsync(Api + "account", new Preferences("Bob Partner", "en", "UTC", false), Ct)).EnsureSuccessStatusCode();

        var noteBytes = Encoding.UTF8.GetBytes("Memory attachment note.");
        var noteAsset = await UploadBytes(alice, noteBytes, "text/plain");
        await ProcessJobs();

        var visibleCat = (await alice.GetFromJsonAsync<CategoryView[]>(Api + "categories", Ct))!.First();
        var hiddenCat = await Create(alice, "categories", new CategoryInput("Secret", null, 5, Hidden: true));

        // Idempotent creation with operation UUID
        var opId = Guid.NewGuid();
        var content = new MemoryContent(
            "Evening Walk",
            new(2025, 8, 20),
            [photo],
            [visibleCat.Id, hiddenCat.Id],
            Primary: photo,
            Description: "By the Nile",
            Location: "Cairo",
            Tags: ["إسكندرية", "Summer"],
            Extras: [noteAsset],
            Links: ["https://example.test/watch"]);

        var firstCreate = await Create(alice, $"memories?operation={opId}", content);
        var replayCreate = await Create(alice, $"memories?operation={opId}", content);
        Assert.Equal(firstCreate, replayCreate);

        // Reusing same operation UUID with different payload returns 409 operation.conflict
        var conflictCreate = await alice.PostAsJsonAsync(Api + $"memories?operation={opId}", content with { Title = "Changed" }, Ct);
        Assert.Equal(HttpStatusCode.Conflict, conflictCreate.StatusCode);
        Assert.Contains("operation.conflict", await conflictCreate.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);

        // Partner edits memory; verify MemoryView enriched fields
        (await bob.PutAsJsonAsync(Api + $"memories/{firstCreate.Id}?version={firstCreate.Version}", content with { Description = "Updated by Bob" }, Ct))
            .EnsureSuccessStatusCode();
        var detail = (await alice.GetFromJsonAsync<MemoryView>(Api + $"memories/{firstCreate.Id}", Ct))!;
        Assert.Equal("Alice Founder", detail.CreatorName);
        Assert.Equal("Bob Partner", detail.LastEditorName);
        Assert.NotNull(detail.CategorySummaries);
        Assert.Equal(2, detail.CategorySummaries!.Length);
        Assert.Contains(detail.CategorySummaries, c => c.Id == hiddenCat.Id && c.Hidden);
        Assert.NotNull(detail.ExtraMedia);
        Assert.Equal(noteAsset, Assert.Single(detail.ExtraMedia!).Id);
        Assert.Equal("attachment", detail.ExtraMedia[0].Kind);

        // MemoryCard list projects CategorySummaries without N+1 and supports normalized tag filter
        var byTag = (await alice.GetFromJsonAsync<Page<MemoryCard>>(Api + "memories?Tag=" + Uri.EscapeDataString("اسكندرية"), Ct))!;
        var card = Assert.Single(byTag.Items);
        Assert.Equal(firstCreate.Id, card.Id);
        Assert.NotNull(card.Categories);
        Assert.Equal(2, card.Categories!.Length);

        // Soft-delete memory and verify DeletedItem includes Title and MemoryDate
        var deletion = await Create(bob, "deleted", new RemovalInput("memory", firstCreate.Id, detail.Version));
        var deletedMemories = (await alice.GetFromJsonAsync<DeletedItem[]>(Api + "deleted?kind=memory", Ct))!;
        var deletedMem = Assert.Single(deletedMemories, d => d.Id == deletion.Id);
        Assert.Equal("Evening Walk", deletedMem.Title);
        Assert.Equal(new DateOnly(2025, 8, 20), deletedMem.MemoryDate);
    }
}
