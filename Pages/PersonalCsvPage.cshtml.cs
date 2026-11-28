using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.VisualBasic.FileIO;

namespace ScheduleStudio.Pages;

[Authorize]
[RequestSizeLimit(600_000)]
[RequestFormLimits(ValueLengthLimit = 600_000, MultipartBodyLengthLimit = 300_000)]
public sealed class PersonalCsvPageModel(StudioStore store, IDataProtectionProvider protection) : PageModel
{
    private Guid Owner => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    private ITimeLimitedDataProtector PreviewProtector =>
        protection.CreateProtector("ScheduleStudio.CsvPreview", Owner.ToString()).ToTimeLimitedDataProtector();

    public bool Export { get; private set; }
    public DateOnly Monday { get; private set; }
    public List<CsvTaskRow> Rows { get; private set; } = [];
    public string? Token { get; private set; }
    public string? Error { get; private set; }
    [TempData] public string? Result { get; set; }

    public void OnGet(bool export, DateOnly? week)
    {
        Export = export;
        Monday = StartOfWeek(week);
    }

    public async Task<IActionResult> OnPostPreviewAsync(IFormFile? upload)
    {
        if (upload is null || upload.Length is 0 or > PersonalCsv.MaxBytes)
            return Invalid("Choose a CSV file no larger than 256 KB.");
        using var buffer = new MemoryStream();
        await upload.CopyToAsync(buffer);
        var bytes = buffer.ToArray();
        if (!TryRead(bytes)) return Page();
        if (Rows.Any(row => row.Error is null))
            Token = Convert.ToBase64String(PreviewProtector.Protect(bytes, TimeSpan.FromMinutes(15)));
        return Page();
    }

    public IActionResult OnPostImport(string? token)
    {
        if (token is null || token.Length > 360_000)
            return Invalid("Upload the CSV again to get a new preview.");
        byte[] bytes;
        try
        {
            bytes = PreviewProtector.Unprotect(Convert.FromBase64String(token));
        }
        catch (Exception error) when (error is FormatException or System.Security.Cryptography.CryptographicException)
        {
            return Invalid("This preview is invalid or expired. Upload the CSV again.");
        }

        if (!TryRead(bytes)) return Page();
        var valid = Rows.Where(row => row.Error is null).Select(row => new ScheduleTask(
            Guid.NewGuid(), Owner, row.Title, row.Description, row.Date!.Value, row.Time, row.Status)).ToArray();
        if (valid.Length == 0) return Invalid("There are no valid tasks to import.");
        var previewId = Convert.ToHexString(SHA256.HashData(Convert.FromBase64String(token)));
        if (!store.ImportTasks(Owner, previewId, valid))
        {
            Result = "These tasks have already been imported.";
            return RedirectToPage();
        }
        var skipped = Rows.Count - valid.Length;
        Result = $"Imported {valid.Length} {(valid.Length == 1 ? "task" : "tasks")}." +
            (skipped == 0 ? "" : $" Skipped {skipped} invalid {(skipped == 1 ? "row" : "rows")}.");
        return RedirectToPage();
    }

    public IActionResult OnGetDownload(string? scope, DateOnly? week)
    {
        if (scope is not ("week" or "all")) return BadRequest();
        var monday = StartOfWeek(week);
        var tasks = store.TasksFor(Owner).Where(task =>
            scope == "all" || task.DueDate >= monday && task.DueDate <= monday.AddDays(6));
        return File(PersonalCsv.Write(tasks), "text/csv; charset=utf-8", "schedule-studio.csv");
    }

    private bool TryRead(byte[] bytes)
    {
        try
        {
            Rows = PersonalCsv.Read(bytes);
            return true;
        }
        catch (FormatException error) { Error = error.Message; }
        catch (DecoderFallbackException) { Error = "Save the file as UTF-8 CSV and try again."; }
        catch (MalformedLineException) { Error = "Check the CSV header and quotation marks."; }
        return false;
    }

    private IActionResult Invalid(string message)
    {
        Error = message;
        return Page();
    }

    private static DateOnly StartOfWeek(DateOnly? week)
    {
        var date = week is { Year: >= 2 and <= 9998 } valid ? valid : DateOnly.FromDateTime(DateTime.Now);
        return date.AddDays(-((int)date.DayOfWeek + 6) % 7);
    }
}
