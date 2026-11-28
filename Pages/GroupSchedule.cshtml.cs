using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ScheduleStudio.Pages;

[Authorize]
public sealed class GroupScheduleModel(StudioStore store) : PageModel
{
    public PrivateGroup Group { get; private set; } = null!;
    public GroupTask[] Tasks { get; private set; } = [];
    public Dictionary<Guid, string> Names { get; private set; } = [];
    public bool Review { get; private set; }
    public bool Mine { get; private set; }
    public string? Error { get; private set; }
    public DateOnly Monday { get; private set; }
    public DateOnly[] Days => Enumerable.Range(0, 7).Select(Monday.AddDays).ToArray();
    public Guid AccountId => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    public bool IsLeader => Group.LeaderId == AccountId;

    public IActionResult OnGet(Guid id, DateOnly? week, bool review, bool mine)
    {
        if (!Load(id, week, review, mine)) return NotFound();
        return Page();
    }

    public IActionResult OnPostSchedule(Guid id, Guid? taskId, string? title, string? description,
        DateOnly? deadline, TimeOnly? time, Guid[] assignees)
    {
        if (!Load(id, deadline, false, false) || !IsLeader) return NotFound();
        if (!ModelState.IsValid || string.IsNullOrWhiteSpace(title) || title.Trim().Length > 120 ||
            description?.Length > 1500 || deadline is not { Year: >= 2 and <= 9998 } || time is null)
            return Invalid("Enter a task title, date and time.");
        if (taskId.HasValue && !store.GroupTasksFor(AccountId, id).Any(task => task.Id == taskId.Value))
            return NotFound();
        var task = new GroupTask(taskId ?? Guid.NewGuid(), id, title.Trim(), description?.Trim(),
            deadline.Value, time.Value, assignees.Distinct().ToList());
        if (!store.ScheduleGroupTask(AccountId, task)) return Invalid("Choose at least one current group member.");
        return RedirectToPage(new { id, week = deadline.Value.ToString("yyyy-MM-dd") });
    }

    public IActionResult OnPostSubmit(Guid id, Guid taskId, DateOnly? week, string? document, string? action)
    {
        if (!Load(id, week, false, false)) return NotFound();
        document = string.IsNullOrWhiteSpace(document) ? null : document.Trim();
        if (document is not null && (document.Length > 2048 ||
            !Uri.TryCreate(document, UriKind.Absolute, out var url) || url.Scheme is not ("https" or "http")))
            return Invalid("Enter a document link that starts with https:// or http://.");
        if (action is not ("submit" or "progress")) return BadRequest();
        if (!store.SubmitGroupTask(AccountId, id, taskId, action == "submit", document)) return NotFound();
        return RedirectToPage(new { id, week = Monday.ToString("yyyy-MM-dd") });
    }

    public IActionResult OnPostReview(Guid id, Guid taskId, DateOnly? deadline, TimeOnly? time, string? note, string? action)
    {
        if (!Load(id, null, true, false)) return NotFound();
        if (action is not ("approve" or "changes")) return BadRequest();
        if (action == "changes" && (!ModelState.IsValid || deadline is not { Year: >= 2 and <= 9998 } ||
            time is null || note?.Length > 1000))
        {
            store.RecordAudit(AccountId, id, "Request changes", false, "Invalid revision deadline or note");
            return Invalid("Enter a new deadline with a date and time to request changes.");
        }
        if (!store.ReviewGroupTask(AccountId, id, taskId, action == "approve", deadline, time, note?.Trim()))
            return NotFound();
        return RedirectToPage(new { id, review = true });
    }

    private bool Load(Guid id, DateOnly? week, bool review, bool mine)
    {
        var group = store.GroupsFor(AccountId).SingleOrDefault(group => group.Id == id &&
            (group.LeaderId == AccountId || group.Memberships.Any(member => member.AccountId == AccountId && member.Approved)));
        if (group is null || review && group.LeaderId != AccountId) return false;
        Group = group;
        Review = review;
        Mine = mine;
        Names = store.MemberNames(group);
        Names[group.LeaderId] = group.LeaderId == AccountId ? "You (leader)" : "Group leader";
        var date = week is { Year: >= 2 and <= 9998 } valid ? valid : DateOnly.FromDateTime(DateTime.Now);
        Monday = date.AddDays(-((int)date.DayOfWeek + 6) % 7);
        Tasks = store.GroupTasksFor(AccountId, id).Where(task => review
            ? task.Stage == GroupTaskStage.PendingApproval
            : task.DueDate >= Monday && task.DueDate <= Monday.AddDays(6) &&
              (!mine || task.Assignees.Contains(AccountId))).ToArray();
        return true;
    }

    private IActionResult Invalid(string message)
    {
        Error = message;
        return Page();
    }

    public static string StageLabel(GroupTaskStage stage) => stage switch
    {
        GroupTaskStage.ToDo => "To do",
        GroupTaskStage.InProgress => "In progress",
        GroupTaskStage.PendingApproval => "Pending approval",
        GroupTaskStage.ChangesRequested => "Changes requested",
        _ => "Done"
    };
}
