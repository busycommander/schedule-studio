using System.Text.Json;
using System.Security.Cryptography;

namespace ScheduleStudio;

public sealed record Account(Guid Id, string Username, string Email, string PasswordHash, bool EmailVerified = false,
    bool GroupReminder = false, int GroupLeadDays = 1, bool PersonalReminder = false, int PersonalLeadDays = 1,
    bool IsDemo = false);
public enum TaskStage { ToDo, InProgress, Done }
public sealed record ScheduleTask(Guid Id, Guid OwnerId, string Title, string? Description,
    DateOnly DueDate, TimeOnly? DueTime, TaskStage Status);
public sealed record GroupMembership(Guid AccountId, bool Approved);
public sealed record PrivateGroup(Guid Id, Guid LeaderId, string Name, string? Description,
    string InviteCode, List<GroupMembership> Memberships);

public sealed partial class StudioStore(IWebHostEnvironment environment, IConfiguration configuration)
{
    private readonly string path = Path.Combine(configuration["ScheduleStudio:DataDirectory"]
        ?? Path.Combine(environment.ContentRootPath, "App_Data"), "studio.json");
    private readonly object gate = new();

    private sealed record Data(List<Account> Accounts, List<ScheduleTask> Tasks)
    {
        public List<PrivateGroup> Groups { get; init; } = [];
        public List<GroupTask> GroupTasks { get; init; } = [];
        public List<GroupEvent> GroupEvents { get; init; } = [];
        public List<StudioNotification> Notifications { get; init; } = [];
        public HashSet<string> ImportedCsvPreviews { get; init; } = [];
        public List<AuditEvent> AuditEvents { get; init; } = [];
        public HashSet<string> SentDeadlineReminders { get; init; } = [];
    }

    public PrivateGroup[] GroupsFor(Guid accountId)
    {
        lock (gate)
            return Read().Groups.Where(group => group.LeaderId == accountId ||
                group.Memberships.Any(member => member.AccountId == accountId)).ToArray();
    }

    public PrivateGroup CreateGroup(Guid leaderId, string name, string? description)
    {
        lock (gate)
        {
            var data = Read();
            string code;
            do { code = Convert.ToHexString(RandomNumberGenerator.GetBytes(8)); }
            while (data.Groups.Any(group => group.InviteCode == code));
            var group = new PrivateGroup(Guid.NewGuid(), leaderId, name, description, code, []);
            data.Groups.Add(group);
            Log(data, group.Id, leaderId, "Created the group.");
            Audit(data, leaderId, group.Id, "Private group created");
            Save(data);
            return group;
        }
    }

    public bool RequestMembership(Guid accountId, string code)
    {
        lock (gate)
        {
            var data = Read();
            var group = data.Groups.FirstOrDefault(group => EqualsLogin(group.InviteCode, code));
            if (group is null) return false;
            var account = data.Accounts.Find(account => account.Id == accountId);
            var leader = data.Accounts.Find(account => account.Id == group.LeaderId);
            if (account is null || leader is null || account.IsDemo != leader.IsDemo) return false;
            if (group.LeaderId == accountId || group.Memberships.Any(member => member.AccountId == accountId))
                return true;
            group.Memberships.Add(new(accountId, false));
            Notify(data, group.Id, null, [group.LeaderId], "New request to join the group");
            Audit(data, accountId, group.Id, "Join request submitted");
            Save(data);
            return true;
        }
    }

    public bool ReviewMembership(Guid leader, Guid groupId, Guid accountId, string decision)
    {
        lock (gate)
        {
            var data = Read();
            var group = data.Groups.SingleOrDefault(group => group.Id == groupId && group.LeaderId == leader);
            if (group is null) return false;
            var index = group.Memberships.FindIndex(member => member.AccountId == accountId);
            if (index < 0) return false;
            var member = group.Memberships[index];
            if (decision == "remove" && member.Approved || decision == "decline" && !member.Approved)
            {
                group.Memberships.RemoveAt(index);
                if (member.Approved)
                    RemoveActiveAssignments(data, groupId, accountId);
            }
            else if (decision == "approve" && !member.Approved)
                group.Memberships[index] = member with { Approved = true };
            else
                return false;
            if (decision == "approve")
                Log(data, groupId, leader, $"Approved membership for {AccountName(data, accountId)}.");
            if (decision == "remove")
                Log(data, groupId, leader, $"Removed {AccountName(data, accountId)} from the group.");
            var message = decision switch
            {
                "approve" => $"Your request to join {group.Name} was approved",
                "decline" => $"Your request to join {group.Name} was declined",
                _ => $"You were removed from {group.Name}"
            };
            Notify(data, groupId, null, [accountId], message);
            Audit(data, leader, groupId, decision switch
            {
                "approve" => "Join request approved",
                "decline" => "Join request declined",
                _ => "Member removed"
            }, subject: accountId);
            Save(data);
            return true;
        }
    }

    public bool LeaveGroup(Guid accountId, Guid groupId)
    {
        lock (gate)
        {
            var data = Read();
            var group = data.Groups.Find(group => group.Id == groupId && group.LeaderId != accountId);
            var member = group?.Memberships.Find(member => member.AccountId == accountId && member.Approved);
            if (group is null || member is null) return false;
            group.Memberships.Remove(member);
            var unassigned = RemoveActiveAssignments(data, groupId, accountId);
            var username = AccountName(data, accountId);
            Log(data, groupId, accountId, "Left the group.");
            Audit(data, accountId, groupId, "Member left the group");
            var followUp = unassigned switch
            {
                0 => "",
                1 => " · 1 task needs reassignment",
                _ => $" · {unassigned} tasks need reassignment"
            };
            Notify(data, groupId, null, [group.LeaderId], $"{username} left {group.Name}{followUp}");
            Save(data);
            return true;
        }
    }

    private static int RemoveActiveAssignments(Data data, Guid groupId, Guid accountId)
    {
        var unassigned = 0;
        foreach (var task in data.GroupTasks.Where(task => task.GroupId == groupId && task.Stage != GroupTaskStage.Done))
            if (task.Assignees.Remove(accountId) && task.Assignees.Count == 0)
                unassigned++;
        return unassigned;
    }

    public Dictionary<Guid, string> MemberNames(PrivateGroup group)
    {
        lock (gate)
        {
            var data = Read();
            var ids = group.Memberships.Select(member => member.AccountId).ToHashSet();
            foreach (var task in data.GroupTasks.Where(task => task.GroupId == group.Id && task.Stage == GroupTaskStage.Done))
                ids.UnionWith(task.Assignees);
            return data.Accounts.Where(account => ids.Contains(account.Id))
                .ToDictionary(account => account.Id, account => account.Username);
        }
    }

    public Account? FindAccount(string login)
    {
        lock (gate)
            return Read().Accounts.FirstOrDefault(account =>
                EqualsLogin(login, account.Username) || EqualsLogin(login, account.Email));
    }

    public Account? FindAccount(Guid id)
    {
        lock (gate)
            return Read().Accounts.Find(account => account.Id == id);
    }

    public bool UpdatePassword(Guid id, string expectedEmail, string expectedHash, string passwordHash, string action)
    {
        lock (gate)
        {
            var data = Read();
            var index = data.Accounts.FindIndex(account => account.Id == id &&
                account.Email == expectedEmail && account.PasswordHash == expectedHash);
            if (index < 0) return false;
            data.Accounts[index] = data.Accounts[index] with { PasswordHash = passwordHash };
            Audit(data, id, null, action);
            Save(data);
            return true;
        }
    }

    public bool CreateAccount(Account account)
    {
        lock (gate)
        {
            var data = Read();
            if (data.Accounts.Any(existing => EqualsLogin(existing.Username, account.Username)
                || EqualsLogin(existing.Email, account.Email)))
                return false;
            data.Accounts.Add(account);
            Audit(data, account.Id, null, "Account registered");
            Save(data);
            return true;
        }
    }

    public Account GetOrCreateDemoAccount()
    {
        lock (gate)
        {
            var data = Read();
            var existing = data.Accounts.Find(account => account.IsDemo);
            if (existing is not null) return existing;
            var id = Guid.NewGuid();
            var username = data.Accounts.Any(account => EqualsLogin(account.Username, "demo"))
                ? $"demo-{id:N}" : "demo";
            var demo = new Account(id, username, $"demo-{id:N}@example.invalid", "", IsDemo: true);
            data.Accounts.Add(demo);
            Audit(data, id, null, "Demo workspace created");
            Save(data);
            return demo;
        }
    }

    public ScheduleTask[] TasksFor(Guid owner)
    {
        lock (gate)
            return Read().Tasks.Where(task => task.OwnerId == owner)
                .OrderBy(task => task.DueDate).ThenBy(task => task.DueTime).ToArray();
    }

    public void AddTask(ScheduleTask task)
    {
        lock (gate)
        {
            var data = Read();
            data.Tasks.Add(task);
            Audit(data, task.OwnerId, null, "Personal task created");
            Save(data);
        }
    }

    public bool ImportTasks(Guid owner, string previewId, IEnumerable<ScheduleTask> tasks)
    {
        lock (gate)
        {
            var data = Read();
            if (!data.ImportedCsvPreviews.Add(previewId)) return false;
            data.Tasks.AddRange(tasks);
            Audit(data, owner, null, "Personal schedule imported");
            Save(data);
            return true;
        }
    }

    public bool SetStatus(Guid owner, Guid id, TaskStage status)
    {
        lock (gate)
        {
            var data = Read();
            var index = data.Tasks.FindIndex(task => task.Id == id && task.OwnerId == owner);
            if (index < 0) return false;
            data.Tasks[index] = data.Tasks[index] with { Status = status };
            Audit(data, owner, null, "Personal task status updated");
            Save(data);
            return true;
        }
    }

    private static bool EqualsLogin(string first, string second) =>
        string.Equals(first, second, StringComparison.OrdinalIgnoreCase);

    private Data Read() => File.Exists(path)
        ? JsonSerializer.Deserialize<Data>(File.ReadAllText(path)) ?? throw new InvalidDataException("Empty data store.")
        : new([], []);

    private void Save(Data data)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        try
        {
            using (var stream = File.Create(temp))
                JsonSerializer.Serialize(stream, data);
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }
}
