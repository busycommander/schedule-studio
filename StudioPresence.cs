using System.Collections.Concurrent;

namespace ScheduleStudio;

public sealed class StudioPresence
{
    private readonly ConcurrentDictionary<Guid, DateTimeOffset> seen = new();
    public void Record(Guid account) => seen[account] = DateTimeOffset.UtcNow;

    public (int Online, int Today) Counts()
    {
        var now = DateTimeOffset.Now;
        var activity = seen.Values.ToArray();
        return (activity.Count(at => at >= now.AddMinutes(-5)),
            activity.Count(at => at.LocalDateTime.Date == now.Date));
    }
}
