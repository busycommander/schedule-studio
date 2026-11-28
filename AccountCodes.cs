using System.Security.Cryptography;
using System.Text;
using System.Threading.Channels;
using Microsoft.AspNetCore.Identity;

namespace ScheduleStudio;

public enum AccountCodePurpose { Reset, Registration, ChangeEmail, VerifyCurrentEmail }

public sealed class AccountCodes(StudioStore store, PasswordHasher<Account> hasher,
    RecoveryMail mail, ILogger<AccountCodes> logger) : BackgroundService
{
    private sealed record Challenge(string Code, DateTimeOffset Until, int Attempts);
    private sealed record Grant(Guid Account, string ExpectedEmail, string ExpectedHash, DateTimeOffset Until);
    private readonly Dictionary<string, Challenge> challenges = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Grant> grants = new(StringComparer.Ordinal);
    private readonly object gate = new();
    private readonly byte[] key = RandomNumberGenerator.GetBytes(32);
    private readonly Channel<(string Email, AccountCodePurpose Purpose, string Scope)> requests =
        Channel.CreateBounded<(string Email, AccountCodePurpose Purpose, string Scope)>(new BoundedChannelOptions(64)
    {
        SingleReader = true,
        FullMode = BoundedChannelFullMode.DropWrite
    });
    public bool Available => mail.Available;

    public void Issue(string email, AccountCodePurpose purpose = AccountCodePurpose.Reset, string scope = "")
    {
        if (Available) requests.Writer.TryWrite((email, purpose, scope));
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var request in requests.Reader.ReadAllAsync(stoppingToken))
            await DeliverAsync(request.Email, request.Purpose, request.Scope);
    }

    private async Task DeliverAsync(string email, AccountCodePurpose purpose, string scope)
    {
        if (!Available) return;
        var account = store.FindAccount(email);
        if (account?.IsDemo == true ||
            (purpose == AccountCodePurpose.Registration ? account is not null :
            account is null || !string.Equals(account.Email, email, StringComparison.OrdinalIgnoreCase))) return;
        var challengeKey = ChallengeKey(email, purpose);
        var code = RandomNumberGenerator.GetInt32(1_000_000).ToString("D6");
        var now = DateTimeOffset.UtcNow;
        lock (gate)
        {
            foreach (var entry in challenges.Where(entry => entry.Value.Until <= now).ToArray())
                challenges.Remove(entry.Key);
            if (challenges.TryGetValue(challengeKey, out var old) && old.Until > now.AddMinutes(9))
                return;
            challenges[challengeKey] = new(Digest(code + scope.ToUpperInvariant()), now.AddMinutes(10), 0);
        }
        try
        {
            await mail.SendCodeAsync(account?.Email ?? email, code, purpose);
        }
        catch (Exception error) when (error is System.Net.Mail.SmtpException or OperationCanceledException or
            IOException or InvalidOperationException or ArgumentException or FormatException)
        {
            lock (gate)
            {
                if (challenges.TryGetValue(challengeKey, out var current) && current.Code == Digest(code + scope.ToUpperInvariant()))
                    challenges.Remove(challengeKey);
            }
            logger.LogWarning("Account code delivery failed ({ErrorType}).", error.GetType().Name);
            store.RecordAudit(account?.Id, null, $"{purpose} code delivery", false, "Mail delivery failed");
        }
    }

    public string? Verify(string email, string code)
    {
        lock (gate)
        {
            var now = DateTimeOffset.UtcNow;
            if (!ConsumeChallenge(email, code, AccountCodePurpose.Reset, now)) return null;
            var account = store.FindAccount(email);
            if (account is null) return null;
            foreach (var entry in grants.Where(entry => entry.Value.Until <= now ||
                entry.Value.Account == account.Id).ToArray())
                grants.Remove(entry.Key);
            var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            grants[Digest(token)] = new(account.Id, account.Email, account.PasswordHash, now.AddMinutes(10));
            return token;
        }
    }

    public bool VerifyRegistration(string email, string code)
    {
        lock (gate)
            return ConsumeChallenge(email, code, AccountCodePurpose.Registration, DateTimeOffset.UtcNow);
    }

    public bool VerifyEmailChange(string oldEmail, string newEmail, string code)
    {
        lock (gate)
            return ConsumeChallenge(oldEmail, code, AccountCodePurpose.ChangeEmail, DateTimeOffset.UtcNow, newEmail);
    }

    public bool VerifyCurrentEmail(string email, string code)
    {
        lock (gate)
            return ConsumeChallenge(email, code, AccountCodePurpose.VerifyCurrentEmail, DateTimeOffset.UtcNow);
    }

    private bool ConsumeChallenge(string email, string code, AccountCodePurpose purpose, DateTimeOffset now, string scope = "")
    {
        var challengeKey = ChallengeKey(email, purpose);
        if (!challenges.TryGetValue(challengeKey, out var challenge) ||
            challenge.Until <= now || challenge.Attempts >= 5) return false;
        challenges[challengeKey] = challenge with { Attempts = challenge.Attempts + 1 };
        if (!CryptographicOperations.FixedTimeEquals(Convert.FromHexString(challenge.Code),
                Convert.FromHexString(Digest(code + scope.ToUpperInvariant())))) return false;
        challenges.Remove(challengeKey);
        return true;
    }

    private static string ChallengeKey(string email, AccountCodePurpose purpose) => $"{purpose}:{email}";

    public bool ValidGrant(string token)
    {
        if (token.Length != 64) return false;
        lock (gate)
            return grants.TryGetValue(Digest(token), out var grant) && grant.Until > DateTimeOffset.UtcNow;
    }

    public bool Reset(string token, string password)
    {
        if (token.Length != 64) return false;
        lock (gate)
        {
            if (!grants.Remove(Digest(token), out var grant) || grant.Until <= DateTimeOffset.UtcNow) return false;
            var account = store.FindAccount(grant.Account);
            if (account is null) return false;
            return store.UpdatePassword(account.Id, grant.ExpectedEmail, grant.ExpectedHash,
                hasher.HashPassword(account, password), "Password reset");
        }
    }

    private string Digest(string value) => Convert.ToHexString(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(value)));
}
