namespace ScheduleStudio;

public sealed record GroupEvent(Guid GroupId, string Member, string Activity, DateTimeOffset At);
public sealed record StudioNotification(Guid Id, Guid RecipientId, Guid GroupId, Guid? TaskId,
    string Message, DateTimeOffset At, bool Review, bool Read = false);

public sealed partial class StudioStore
{
    public GroupEvent[]? ReadGroupActivity(Guid accountId, Guid groupId)
    {
        lock (gate)
        {
            var data = Read();
            return data.Groups.Any(group => group.Id == groupId && CanEnter(group, accountId))
                ? data.GroupEvents.Where(item => item.GroupId == groupId).Reverse().ToArray()
                : null;
        }
    }

    public StudioNotification[] NotificationsFor(Guid accountId)
    {
        lock (gate)
            return Read().Notifications.Where(item => item.RecipientId == accountId).Reverse().ToArray();
    }

    public void MarkNotificationsRead(Guid accountId)
    {
        lock (gate)
        {
            var data = Read();
            var changed = false;
            for (var index = 0; index < data.Notifications.Count; index++)
            {
                var item = data.Notifications[index];
                if (item.RecipientId != accountId || item.Read) continue;
                data.Notifications[index] = item with { Read = true };
                changed = true;
            }
            if (changed) Save(data);
        }
    }

    public DateOnly? GetGroupTaskDeadline(Guid accountId, Guid groupId, Guid taskId)
    {
        lock (gate)
        {
            var data = Read();
            return data.Groups.Any(group => group.Id == groupId && CanEnter(group, accountId))
                ? data.GroupTasks.Find(task => task.GroupId == groupId && task.Id == taskId)?.DueDate
                : null;
        }
    }

    private static void Log(Data data, Guid group, Guid actor, string activity) =>
        data.GroupEvents.Add(new(group, AccountName(data, actor), activity, DateTimeOffset.UtcNow));

    private static string AccountName(Data data, Guid accountId) =>
        data.Accounts.Find(account => account.Id == accountId)?.Username ?? "Member";

    private static string FormatAssignees(Data data, IEnumerable<Guid> accounts) =>
        string.Join(", ", accounts.Select(account => AccountName(data, account)));

    private static void Notify(Data data, Guid group, Guid? task, IEnumerable<Guid> recipients,
        string message, bool review = false)
    {
        var timestamp = DateTimeOffset.UtcNow;
        foreach (var recipient in recipients.Distinct())
            data.Notifications.Add(new(Guid.NewGuid(), recipient, group, task, message, timestamp, review));
    }
}
