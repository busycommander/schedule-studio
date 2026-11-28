using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ScheduleStudio.Pages;

[Authorize]
public sealed class GroupTasksModel(StudioStore store) : PageModel
{
    public PrivateGroup[] Groups { get; private set; } = [];
    public PrivateGroup? Group { get; private set; }
    public (GroupTask Task, string GroupName)[] Rows { get; private set; } = [];
    public Dictionary<Guid, string> Names { get; private set; } = [];
    public Guid? Filter { get; private set; }
    public bool Mine { get; private set; }
    public bool Unassigned { get; private set; }

    public IActionResult OnGet(Guid? id, Guid? filter, bool mine, bool unassigned)
    {
        var account = Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        Groups = store.GroupsFor(account)
            .Where(group => group.LeaderId == account ||
                group.Memberships.Any(member => member.AccountId == account && member.Approved))
            .OrderBy(group => group.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        if (id is null)
        {
            Filter = Groups.Any(group => group.Id == filter) ? filter : null;
            Rows = store.AssignedGroupTasks(account)
                .Where(row => Filter is null || row.Task.GroupId == Filter).ToArray();
            return Page();
        }

        Group = Groups.SingleOrDefault(group => group.Id == id);
        if (Group is null) return NotFound();
        Unassigned = unassigned && Group.LeaderId == account;
        Mine = mine && !Unassigned;
        Names = store.MemberNames(Group);
        Names[Group.LeaderId] = Group.LeaderId == account ? "You (leader)" : "Group leader";
        Rows = store.GroupTasksFor(account, Group.Id).Where(task => Unassigned ? task.NeedsReassignment :
                !Mine || task.Assignees.Contains(account))
            .Select(task => (task, Group.Name)).ToArray();
        return Page();
    }
}
