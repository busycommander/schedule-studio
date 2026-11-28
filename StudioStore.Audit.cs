namespace ScheduleStudio;

public sealed record AuditEvent(Guid Id, Guid? Actor, Guid? Subject, Guid? Group, string Action,
    DateTimeOffset At, bool Succeeded, string? Reason);
public sealed record GroupMetric(Guid Id, string Name, DateTimeOffset? Created, int MemberCount);
public sealed record PlatformData(int AccountCount, int NewAccountsToday, GroupMetric[] Groups,
    AuditEvent[] Events, Dictionary<Guid, string> Accounts);

public sealed partial class StudioStore
{
    public (string Username, string Email)[] ReadUserDirectory()
    {
        lock (gate)
            return Read().Accounts.OrderBy(account => account.Username, StringComparer.OrdinalIgnoreCase)
                .Select(account => (account.Username, account.Email)).ToArray();
    }

    public void RecordAudit(Guid? actor, Guid? group, string action, bool succeeded = true, string? reason = null)
    {
        lock (gate)
        {
            var data = Read();
            Audit(data, actor, group, action, succeeded, reason);
            Save(data);
        }
    }

    public PlatformData ReadPlatform()
    {
        lock (gate)
        {
            var data = Read();
            var created = data.AuditEvents.Where(item => item.Action == "Private group created" && item.Group.HasValue)
                .ToDictionary(item => item.Group!.Value, item => item.At);
            var groups = data.Groups.Select(group => new GroupMetric(group.Id, group.Name,
                created.TryGetValue(group.Id, out var timestamp) ? timestamp : null,
                1 + group.Memberships.Count(member => member.Approved))).ToArray();
            return new(data.Accounts.Count, data.AuditEvents.Count(item => item.Action == "Account registered" &&
                item.At.LocalDateTime.Date == DateTime.Today), groups, data.AuditEvents.AsEnumerable().Reverse().ToArray(),
                data.Accounts.ToDictionary(account => account.Id, account => account.Username));
        }
    }

    private static void Audit(Data data, Guid? actor, Guid? group, string action,
        bool succeeded = true, string? reason = null, Guid? subject = null) =>
        data.AuditEvents.Add(new(Guid.NewGuid(), actor, subject, group, action, DateTimeOffset.UtcNow, succeeded, reason));
}
