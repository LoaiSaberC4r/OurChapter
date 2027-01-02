namespace OurChapter.Application.Accounts;

public sealed record Register(string Email, string Password, string Language = "en") : ICommand;
public sealed record Login(string Email, string Password, string? SecondFactor = null, bool Remember = false, string Device = "unknown");
public sealed record Rotate(string RefreshToken);
public sealed record SendCode(string Email);
public sealed record Proof(string Email, string Code, string? NewPassword = null);
public sealed record Credentials(string Password, string? NewPassword = null, string? Code = null);
public sealed record Preferences(string DisplayName, string Language, string Zone, bool NotifyEmail, string[]? Muted = null, Guid? AvatarMediaId = null, bool ClearAvatar = false);
public sealed record AuthPair(string AccessToken, string RefreshToken, Guid SessionId, DateTimeOffset Expires);
public sealed record Profile(Guid Id, string Email, string DisplayName, string Language, string Zone, bool NotifyEmail, bool TwoFactor, Guid? SpaceId, string[]? Muted = null, Guid? AvatarMediaId = null);
public sealed record DeviceInfo(Guid Id, string Device, DateTimeOffset Created, DateTimeOffset Until, bool Current, DateTimeOffset? LastActive = null);
public sealed record SecuritySummary(Guid CurrentSession, bool Verified, bool TwoFactor, int RecoveryCodes,
    bool Restricted, List<DeviceInfo> Sessions, List<SecurityEvent> Events, string[] Signals);
public sealed record SecurityEvent(string Action, DateTimeOffset At);

public sealed class RegistrationValidator : AbstractValidator<Register>
{
    public RegistrationValidator()
    {
        RuleFor(x => x.Email).NotEmpty().EmailAddress().MaximumLength(256);
        RuleFor(x => x.Password).NotEmpty().Length(12, 128);
        RuleFor(x => x.Language).Must(x => x is "en" or "ar");
    }
}
public interface IAccounts
{
    Task Register(Register command, CancellationToken ct);
    Task<AuthPair> Login(Login command, CancellationToken ct);
    Task<AuthPair> Rotate(Rotate command, CancellationToken ct);
    Task Send(string purpose, string email, CancellationToken ct);
    Task Verify(string purpose, Proof proof, CancellationToken ct);
    Task<SecuritySummary> Summary(CancellationToken ct);
    Task RevokeSessions(bool includeCurrent, CancellationToken ct);
    Task Revoke(Guid? session, CancellationToken ct);
    Task<Profile> Profile(CancellationToken ct);
    Task Update(Preferences data, CancellationToken ct);
    Task<string[]> Security(string action, Credentials data, CancellationToken ct);
    Task<List<DeviceInfo>> Devices(CancellationToken ct);
    Task<List<SecurityEvent>> History(CancellationToken ct);
}
public sealed class RegistrationHandler(IAccounts accounts) : IHandler<Register, bool>
{
    public async Task<bool> Handle(Register request, CancellationToken ct)
    {
        await accounts.Register(request, ct);
        return true;
    }
}
