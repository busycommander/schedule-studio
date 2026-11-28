using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ScheduleStudio.Pages;

[Authorize]
public sealed class GroupsModel(StudioStore store) : PageModel
{
    public PrivateGroup[] Groups { get; private set; } = [];
    public PrivateGroup? Selected { get; private set; }
    public Dictionary<Guid, string> Names { get; private set; } = [];
    public string? Error { get; private set; }
    public string? Invite { get; private set; }
    public string? Action { get; private set; }
    public int UnassignedTasks { get; private set; }
    [TempData] public string? GroupNotice { get; set; }
    public Guid AccountId => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    public IActionResult OnGet(Guid? id, string? invite, string? mode)
    {
        Groups = store.GroupsFor(AccountId);
        Invite = invite;
        Action = invite is not null ? "join" : mode;
        if (id is null) return Page();
        Selected = Groups.SingleOrDefault(group => group.Id == id &&
            (group.LeaderId == AccountId || group.Memberships.Any(member => member.AccountId == AccountId && member.Approved)));
        if (Selected is null) return NotFound();
        if (Selected.LeaderId == AccountId)
        {
            Names = store.MemberNames(Selected);
            UnassignedTasks = store.GroupTasksFor(AccountId, Selected.Id).Count(task => task.NeedsReassignment);
        }
        return Page();
    }

    public IActionResult OnPostCreate(string? name, string? description)
    {
        name = name?.Trim();
        description = description?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > 80 || description is { Length: > 1000 })
            return Failed("Use a group name up to 80 characters and a description up to 1,000 characters.", "create");
        var group = store.CreateGroup(AccountId, name, description);
        return RedirectToPage(new { id = group.Id });
    }

    public IActionResult OnPostJoin(string? invite)
    {
        var code = invite?.Trim() ?? "";
        if (Uri.TryCreate(code, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https")
            code = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(uri.Query)["invite"].ToString();
        if (code.Length != 16 || !code.All(Uri.IsHexDigit) || !store.RequestMembership(AccountId, code))
        {
            store.RecordAudit(AccountId, null, "Join request", false, "Invalid group code or invite link");
            return Failed("Enter a valid group code or invite link.", "join");
        }
        return RedirectToPage();
    }

    public IActionResult OnPostReview(Guid groupId, Guid accountId, string decision)
    {
        if (!store.ReviewMembership(AccountId, groupId, accountId, decision)) return NotFound();
        return RedirectToPage(new { id = groupId });
    }

    public IActionResult OnPostLeave(Guid groupId)
    {
        if (!store.LeaveGroup(AccountId, groupId)) return NotFound();
        GroupNotice = "You left the group.";
        return RedirectToPage();
    }

    private IActionResult Failed(string message, string action)
    {
        Groups = store.GroupsFor(AccountId);
        Error = message;
        Action = action;
        return Page();
    }
}
