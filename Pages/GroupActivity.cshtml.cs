using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ScheduleStudio.Pages;

[Authorize]
public sealed class GroupActivityModel(StudioStore store) : PageModel
{
    public PrivateGroup Group { get; private set; } = null!;
    public GroupEvent[] Events { get; private set; } = [];

    public IActionResult OnGet(Guid id)
    {
        var account = Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var events = store.ReadGroupActivity(account, id);
        var group = store.GroupsFor(account).SingleOrDefault(group => group.Id == id);
        if (events is null || group is null) return NotFound();
        Group = group;
        Events = events;
        return Page();
    }
}
