using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ScheduleStudio.Pages;

[Authorize]
public sealed class NotificationsModel(StudioStore store) : PageModel
{
    public StudioNotification[] Items { get; private set; } = [];
    public bool Unread { get; private set; }
    public Dictionary<Guid, PrivateGroup> VisibleGroups { get; private set; } = [];
    private Guid AccountId => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    public void OnGet(bool unread = false)
    {
        Unread = unread;
        Items = store.NotificationsFor(AccountId).Where(item => !unread || !item.Read).ToArray();
        VisibleGroups = store.GroupsFor(AccountId)
            .Where(group => group.LeaderId == AccountId ||
                group.Memberships.Any(member => member.AccountId == AccountId && member.Approved))
            .ToDictionary(group => group.Id);
    }

    public IActionResult OnPostMarkRead()
    {
        store.MarkNotificationsRead(AccountId);
        return RedirectToPage();
    }

    public string? WeekFor(StudioNotification item) => item.TaskId is { } task
        ? store.GetGroupTaskDeadline(AccountId, item.GroupId, task)?.ToString("yyyy-MM-dd")
        : null;
}
