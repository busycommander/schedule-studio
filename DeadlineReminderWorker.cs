using System.Net.Mail;

namespace ScheduleStudio;

public sealed class DeadlineReminderWorker(StudioStore store, RecoveryMail mail,
    ILogger<DeadlineReminderWorker> logger) : BackgroundService
{
    private readonly Dictionary<string, DateTime> retryAfter = new();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        do
        {
            if (!mail.Available) continue;
            try
            {
                await SendDueAsync(stoppingToken);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                logger.LogWarning("Deadline reminder storage was unavailable ({ErrorType}).", error.GetType().Name);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private async Task SendDueAsync(CancellationToken cancellationToken)
    {
        var now = DateTime.Now;
        foreach (var entry in retryAfter.Where(entry => entry.Value <= now).ToArray())
            retryAfter.Remove(entry.Key);

        foreach (var reminder in store.DueReminders(now))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (retryAfter.ContainsKey(reminder.Key) || !store.ReminderIsCurrent(reminder, DateTime.Now)) continue;
            var deadline = reminder.DueDate.ToString("dddd, MMMM d, yyyy");
            if (reminder.DueTime is { } time) deadline += $" at {time:h:mm tt}";
            var context = reminder.GroupName is null ? "" : $"\nGroup: {reminder.GroupName}";
            try
            {
                await mail.SendAsync(reminder.Email, "Schedule Studio deadline reminder",
                    $"Task: {reminder.Title}{context}\nDue: {deadline}", cancellationToken);
                retryAfter[reminder.Key] = DateTime.Now.AddMinutes(15);
                store.RecordReminderSent(reminder);
            }
            catch (Exception error) when (!cancellationToken.IsCancellationRequested &&
                error is SmtpException or OperationCanceledException or InvalidOperationException or ArgumentException or FormatException)
            {
                retryAfter[reminder.Key] = DateTime.Now.AddMinutes(15);
                logger.LogWarning("Deadline reminder email delivery failed ({ErrorType}).", error.GetType().Name);
                store.RecordAudit(reminder.AccountId, reminder.GroupId, "Deadline reminder", false, "Mail delivery failed");
            }
        }
    }
}
