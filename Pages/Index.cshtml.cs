using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ScheduleStudio.Pages;

public enum CalendarPeriod { Day, Week, Month, Year }

public sealed class IndexModel(StudioStore store) : PageModel
{
    public TaskInput Input { get; private set; } = new();
    public DateOnly Monday { get; private set; }
    public DateOnly Anchor { get; private set; }
    public DateOnly Start { get; private set; }
    public DateOnly End { get; private set; }
    public CalendarPeriod Period { get; private set; } = CalendarPeriod.Week;
    public DateOnly? Previous => Adjacent(-1);
    public DateOnly? Next => Adjacent(1);
    public DateOnly[] Days => Enumerable.Range(0, 7).Select(Monday.AddDays).ToArray();
    public DateOnly[] MonthDays
    {
        get
        {
            var first = MondayOf(Start);
            var last = MondayOf(End).AddDays(6);
            return Enumerable.Range(0, last.DayNumber - first.DayNumber + 1).Select(first.AddDays).ToArray();
        }
    }
    public string PeriodLabel => Period switch
    {
        CalendarPeriod.Day => Anchor.ToString("dddd, MMM d, yyyy"),
        CalendarPeriod.Month => Anchor.ToString("MMMM yyyy"),
        CalendarPeriod.Year => Anchor.ToString("yyyy"),
        _ => $"{Start:MMM d} – {End:MMM d, yyyy}"
    };
    public string DueHeading => Period switch
    {
        CalendarPeriod.Day => "Due this day",
        CalendarPeriod.Month => "Due this month",
        CalendarPeriod.Year => "Due this year",
        _ => "Due this week"
    };
    public ScheduleTask[] Tasks { get; private set; } = [];
    public bool Adding { get; private set; }
    private Guid Owner => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    public void OnGet(DateOnly? week, CalendarPeriod? view, bool add = false)
    {
        Load(week, view);
        Adding = add;
        Input.DueDate = Anchor;
    }

    public IActionResult OnPostAdd(DateOnly? week, CalendarPeriod? view, TaskInput input)
    {
        Input = input;
        if (string.IsNullOrWhiteSpace(Input.Title))
            ModelState.AddModelError("Input.Title", "Enter a title.");
        if (Input.DueDate is { Year: < 2 or > 9998 })
            ModelState.AddModelError("Input.DueDate", "Enter a date between years 2 and 9998.");
        if (!ModelState.IsValid)
        {
            Load(week, view);
            Adding = true;
            return Page();
        }

        var date = Input.DueDate!.Value;
        store.AddTask(new(Guid.NewGuid(), Owner, Input.Title.Trim(), Input.Description?.Trim(),
            date, Input.DueTime, TaskStage.ToDo));
        return RedirectToPage(new { week = date.ToString("yyyy-MM-dd"), view });
    }

    public IActionResult OnPostStatus(Guid taskId, TaskStage? status, DateOnly? week, CalendarPeriod? view)
    {
        if (!ModelState.IsValid || status is not { } stage || !Enum.IsDefined(stage)) return BadRequest();
        if (!store.SetStatus(Owner, taskId, stage)) return NotFound();
        return RedirectToPage(new { week = week?.ToString("yyyy-MM-dd"), view });
    }

    public async Task<IActionResult> OnPostSignOutAsync()
    {
        await HttpContext.SignOutAsync();
        return RedirectToPage("/Account");
    }

    private void Load(DateOnly? week, CalendarPeriod? view)
    {
        Anchor = week is { Year: >= 2 and <= 9998 } validWeek
            ? validWeek : DateOnly.FromDateTime(DateTime.Now);
        Period = view is { } selected && Enum.IsDefined(selected) ? selected : CalendarPeriod.Week;
        Monday = MondayOf(Anchor);
        (Start, End) = Period switch
        {
            CalendarPeriod.Day => (Anchor, Anchor),
            CalendarPeriod.Month => (new(Anchor.Year, Anchor.Month, 1),
                new(Anchor.Year, Anchor.Month, DateTime.DaysInMonth(Anchor.Year, Anchor.Month))),
            CalendarPeriod.Year => (new(Anchor.Year, 1, 1), new(Anchor.Year, 12, 31)),
            _ => (Monday, Monday.AddDays(6))
        };
        Tasks = store.TasksFor(Owner).Where(task => task.DueDate >= Start && task.DueDate <= End).ToArray();
    }

    private static DateOnly MondayOf(DateOnly date) => date.AddDays(-((int)date.DayOfWeek + 6) % 7);

    private DateOnly? Adjacent(int direction)
    {
        var date = Period switch
        {
            CalendarPeriod.Day => Anchor.AddDays(direction),
            CalendarPeriod.Month => Start.AddMonths(direction),
            CalendarPeriod.Year => Start.AddYears(direction),
            _ => Anchor.AddDays(direction * 7)
        };
        return date.Year is >= 2 and <= 9998 ? date : null;
    }

    public sealed class TaskInput
    {
        [Required, StringLength(120)] public string Title { get; set; } = "";
        [StringLength(1500)] public string? Description { get; set; }
        [Required] public DateOnly? DueDate { get; set; }
        public TimeOnly? DueTime { get; set; }
    }
}
