namespace OurChapter.Infrastructure.Persistence;

public sealed partial class OurChapterDbContext
{
    partial void ConfigureFeatures(ModelBuilder b)
    {
        ConfigureLibrary(b);
        ConfigureBooks(b);
        ConfigurePublishing(b);
        ConfigureJourney(b);
        ConfigureGovernance(b);
        b.Entity<Space>().ToTable("Spaces", "couple");
        var member = b.Entity<Member>();
        member.ToTable("Members", "couple", t => t.HasCheckConstraint("CK_Slots", "[Slot] IN (1,2)"));
        member.HasKey(x => x.UserId);
        member.HasIndex(x => new { x.SpaceId, x.Slot }).IsUnique();
        member.HasOne<Space>().WithMany().HasForeignKey(x => x.SpaceId);
        member.HasOne<Account>().WithMany().HasForeignKey(x => x.UserId);
    }
}
