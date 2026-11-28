using System.Globalization;

namespace ScheduleStudio;

public sealed record DeadlineReminder(Guid AccountId, string Email, Guid TaskId, string Title,
    DateOnly DueDate, TimeOnly? DueTime, Guid? GroupId, string? GroupName)
{
    public string Key => $"{AccountId:N}:{TaskId:N}:{DueDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}:" +
        DueTime?.ToString("HH:mm", CultureInfo.InvariantCulture);
}

public sealed partial class StudioStore
{
    public DeadlineReminder[] DueReminders(DateTime now)
    {
        lock (gate)
        {
            var data = Read();
            return EligibleReminders(data, now).ToArray();
        }
    }

    public bool ReminderIsCurrent(DeadlineReminder reminder, DateTime now)
    {
        lock (gate)
            return EligibleReminders(Read(), now).Any(current => current == reminder);
    }

    public void RecordReminderSent(DeadlineReminder reminder)
    {
        lock (gate)
        {
            var data = Read();
            if (!data.SentDeadlineReminders.Add(reminder.Key)) return;
            Audit(data, reminder.AccountId, reminder.GroupId, "Deadline reminder sent");
            Save(data);
        }
    }

    private static IEnumerable<DeadlineReminder> EligibleReminders(Data data, DateTime now)
    {
        var accounts = data.Accounts.Where(account => account.EmailVerified &&
            (account.PersonalReminder || account.GroupReminder)).ToDictionary(account => account.Id);
        foreach (var task in data.Tasks)
        {
            if (task.Status == TaskStage.Done || !accounts.TryGetValue(task.OwnerId, out var account) ||
                !account.PersonalReminder || !WithinReminderWindow(task.DueDate, task.DueTime, account.PersonalLeadDays, now))
                continue;
            var candidate = new DeadlineReminder(account.Id, account.Email, task.Id, task.Title,
                task.DueDate, task.DueTime, null, null);
            if (!data.SentDeadlineReminders.Contains(candidate.Key)) yield return candidate;
        }

        var groups = data.Groups.ToDictionary(group => group.Id);
        foreach (var task in data.GroupTasks)
        {
            if (task.Stage is GroupTaskStage.Done or GroupTaskStage.PendingApproval ||
                !groups.TryGetValue(task.GroupId, out var group)) continue;
            foreach (var id in task.Assignees)
            {
                if (!accounts.TryGetValue(id, out var account) || !account.GroupReminder || !CanEnter(group, id) ||
                    !WithinReminderWindow(task.DueDate, task.DueTime, account.GroupLeadDays, now)) continue;
                var candidate = new DeadlineReminder(id, account.Email, task.Id, task.Title,
                    task.DueDate, task.DueTime, group.Id, group.Name);
                if (!data.SentDeadlineReminders.Contains(candidate.Key)) yield return candidate;
            }
        }
    }

    private static bool WithinReminderWindow(DateOnly date, TimeOnly? time, int leadDays, DateTime now)
    {
        var earliest = date.AddDays(-Math.Clamp(leadDays, 1, 30)).ToDateTime(new TimeOnly(9, 0));
        var deadline = date.ToDateTime(time ?? TimeOnly.MaxValue);
        return now >= earliest && now < deadline;
    }
}
