using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ScheduleStudio.Pages;

[Authorize(Policy = "Maintainer")]
public sealed class MaintainerModel(StudioStore store, StudioPresence presence) : PageModel
{
    public PlatformData Data { get; private set; } = null!;
    public (int Online, int Today) Usage { get; private set; }
    public AuditEvent[] Results { get; private set; } = [];
    public AuditEvent? Selected { get; private set; }
    public bool Audit { get; private set; }
    public string? Outcome { get; private set; }
    public Guid? Group { get; private set; }
    public Guid? Account { get; private set; }
    public DateOnly? Date { get; private set; }
    public string? EventType { get; private set; }
    public int NewGroups => Data.Groups.Count(group => group.Created >= DateTimeOffset.Now.AddDays(-7));

    public IActionResult OnGet(bool audit, Guid? eventId, Guid? group, Guid? account, DateOnly? date,
        string? outcome, string? eventType)
    {
        Data = store.ReadPlatform();
        Usage = presence.Counts();
        Audit = audit || eventId.HasValue;
        Group = group;
        Account = account;
        Date = date;
        Outcome = outcome;
        EventType = eventType;
        if (eventId.HasValue)
        {
            Selected = Data.Events.SingleOrDefault(item => item.Id == eventId);
            if (Selected is null) return NotFound();
        }
        Results = Data.Events.Where(item => (Group is null || item.Group == Group) &&
            (Account is null || item.Actor == Account || item.Subject == Account) &&
            (Date is null || DateOnly.FromDateTime(item.At.LocalDateTime) == Date) &&
            (EventType is null || item.Action == EventType) &&
            (Outcome is not ("failed" or "succeeded") || item.Succeeded == (Outcome == "succeeded")))
            .Take(200).ToArray();
        return Page();
    }

    public string AccountName(Guid? id) => id is { } account ? Data.Accounts.GetValueOrDefault(account, "Unknown account") : "—";
    public string GroupName(Guid? id) => Data.Groups.FirstOrDefault(group => group.Id == id)?.Name ?? "—";
}
