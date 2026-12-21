using OurChapter.Application.Accounts;
using OurChapter.Application.Library;
using OurChapter.Domain;
namespace OurChapter.Application.UnitTests;

public sealed class ValidationTests
{
    [Theory]
    [InlineData(11, false)]
    [InlineData(12, true)]
    [InlineData(128, true)]
    [InlineData(129, false)]
    public void PasswordLengthBoundaries(int length, bool accepted)
    {
        var user = new Register("account@example.test", new string('z', length));
        Assert.Equal(accepted, new RegistrationValidator().Validate(user).IsValid);
    }
    [Fact]
    public void InvalidLanguageIsRejected()
    {
        var user = new Register("account@example.test", Guid.NewGuid().ToString(), "bad");
        Assert.False(new RegistrationValidator().Validate(user).IsValid);
    }
    [Fact]
    public void MissingMemoryContentProducesValidationFailure()
    {
        var validation = new MemoryValidator().Validate(new SaveMemory(null, 0, null!));
        Assert.False(validation.IsValid);
    }
    [Fact]
    public void MediaSharingRejectsMissingTenant()
    {
        Assert.Throws<Rule>(() => Asset.Start(Guid.NewGuid(), null, "shared", "image/png", 128, DateTimeOffset.UnixEpoch));
    }
}
