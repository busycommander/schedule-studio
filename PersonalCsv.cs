using System.Globalization;
using System.Text;
using Microsoft.VisualBasic.FileIO;

namespace ScheduleStudio;

public sealed record CsvTaskRow(int Row, string Title, string? Description, DateOnly? Date,
    TimeOnly? Time, TaskStage Status, string? Error);

public static class PersonalCsv
{
    public const int MaxBytes = 256 * 1024;
    private const int MaxRows = 500;
    private static readonly string[] Columns = ["title", "due_date", "due_time", "description", "status"];

    public static List<CsvTaskRow> Read(byte[] bytes)
    {
        var text = new UTF8Encoding(false, true).GetString(bytes).TrimStart('\uFEFF');
        using var reader = new TextFieldParser(new StringReader(text))
        {
            HasFieldsEnclosedInQuotes = true,
            TrimWhiteSpace = false
        };
        reader.SetDelimiters(",");
        var header = reader.ReadFields()?.Select(name => name.Trim().ToLowerInvariant()).ToArray();
        if (header is null || !header.Contains("title") || !header.Contains("due_date") ||
            header.Distinct().Count() != header.Length)
            throw new FormatException("Use unique column names and include title and due_date.");

        var rows = new List<CsvTaskRow>();
        while (!reader.EndOfData)
        {
            if (rows.Count == MaxRows) throw new FormatException("Import up to 500 tasks at a time.");
            var row = checked((int)reader.LineNumber);
            try
            {
                var fields = reader.ReadFields()!;
                if (fields.Length != header.Length)
                {
                    rows.Add(new(row, "", null, null, null, TaskStage.ToDo, "This row has the wrong number of columns."));
                    continue;
                }

                string Get(string column)
                {
                    var index = Array.IndexOf(header, column);
                    return index < 0 ? "" : fields[index].Trim();
                }

                var title = UnescapeSheetText(Get("title"));
                var description = UnescapeSheetText(Get("description"));
                var rawTime = Get("due_time");
                var rawStatus = Get("status").Trim().ToLowerInvariant();
                var dateOk = DateOnly.TryParseExact(Get("due_date"), "yyyy-MM-dd",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) && date.Year is >= 2 and <= 9998;
                var timeOk = TimeOnly.TryParseExact(rawTime, ["HH:mm", "H:mm"],
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out var time);
                var stage = rawStatus switch
                {
                    "" or "to do" or "to_do" => TaskStage.ToDo,
                    "in progress" or "in_progress" => TaskStage.InProgress,
                    "done" => TaskStage.Done,
                    _ => (TaskStage?)null
                };
                var error = title.Length is 0 or > 120 ? "Enter a title up to 120 characters." :
                    !dateOk ? "Use a valid date in YYYY-MM-DD format." :
                    rawTime.Length != 0 && !timeOk ? "Use 24-hour time in HH:mm format." :
                    description.Length > 1500 ? "Keep the description within 1,500 characters." :
                    stage is null ? "Use To do, In progress, or Done." : null;
                rows.Add(new(row, title, description.Length == 0 ? null : description,
                    dateOk ? date : null, timeOk ? time : null, stage ?? TaskStage.ToDo, error));
            }
            catch (MalformedLineException)
            {
                rows.Add(new(row, "", null, null, null, TaskStage.ToDo, "Check the quotation marks in this row."));
            }
        }
        return rows;
    }

    public static byte[] Write(IEnumerable<ScheduleTask> tasks)
    {
        var result = new StringBuilder(string.Join(',', Columns)).Append("\r\n");
        foreach (var task in tasks)
        {
            var status = task.Status switch { TaskStage.InProgress => "In progress", TaskStage.Done => "Done", _ => "To do" };
            result.AppendJoin(',', Quote(SheetText(task.Title)), task.DueDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                task.DueTime?.ToString("HH:mm", CultureInfo.InvariantCulture) ?? "",
                Quote(SheetText(task.Description ?? "")), status).Append("\r\n");
        }
        return Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(result.ToString())).ToArray();
    }

    private static string Quote(string value) => "\"" + value.Replace("\"", "\"\"") + "\"";
    private static bool StartsFormula(string value) =>
        value.TrimStart() is ['=' or '+' or '-' or '@', ..] || value is ['\t' or '\r' or '\n', ..];
    private static string SheetText(string value) =>
        StartsFormula(value) || value.StartsWith('\'') ? "'" + value : value;
    private static string UnescapeSheetText(string value) =>
        value.StartsWith('\'') && (value.StartsWith("''") || StartsFormula(value[1..])) ? value[1..] : value;
}
