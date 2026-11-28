namespace ScheduleStudio;

public enum GroupTaskStage { ToDo, InProgress, PendingApproval, ChangesRequested, Done }
public sealed record GroupTask(Guid Id, Guid GroupId, string Title, string? Description,
    DateOnly DueDate, TimeOnly DueTime, List<Guid> Assignees,
    GroupTaskStage Stage = GroupTaskStage.ToDo, string? Document = null,
    string? ReviewNote = null)
{
    public bool NeedsReassignment => Assignees.Count == 0 && Stage != GroupTaskStage.Done;
}

public sealed partial class StudioStore
{
    public (GroupTask Task, string GroupName)[] AssignedGroupTasks(Guid account)
    {
        lock (gate)
        {
            var data = Read();
            var groups = data.Groups.Where(group => CanEnter(group, account))
                .ToDictionary(group => group.Id, group => group.Name);
            return data.GroupTasks.Where(task => task.Assignees.Contains(account) && groups.ContainsKey(task.GroupId))
                .OrderBy(task => task.DueDate).ThenBy(task => task.DueTime)
                .Select(task => (task, groups[task.GroupId])).ToArray();
        }
    }

    public GroupTask[] GroupTasksFor(Guid account, Guid groupId)
    {
        lock (gate)
        {
            var data = Read();
            var group = data.Groups.Find(group => group.Id == groupId);
            return group is not null && CanEnter(group, account)
                ? data.GroupTasks.Where(task => task.GroupId == groupId)
                    .OrderBy(task => task.DueDate).ThenBy(task => task.DueTime).ToArray()
                : [];
        }
    }

    public bool ScheduleGroupTask(Guid leader, GroupTask task)
    {
        lock (gate)
        {
            var data = Read();
            var group = data.Groups.Find(group => group.Id == task.GroupId && group.LeaderId == leader);
            if (group is null || task.Assignees.Count == 0 ||
                task.Assignees.Any(id => !CanEnter(group, id))) return false;

            var index = data.GroupTasks.FindIndex(item => item.Id == task.Id && item.GroupId == task.GroupId);
            if (index < 0)
            {
                data.GroupTasks.Add(task);
                Log(data, task.GroupId, leader, $"Scheduled {task.Title} and assigned {FormatAssignees(data, task.Assignees)}.");
                Notify(data, task.GroupId, task.Id, task.Assignees.Where(id => id != leader), $"You were assigned {task.Title}");
            }
            else
            {
                var existing = data.GroupTasks[index];
                data.GroupTasks[index] = existing with
                {
                    Title = task.Title, Description = task.Description, DueDate = task.DueDate,
                    DueTime = task.DueTime, Assignees = task.Assignees
                };
                var added = task.Assignees.Except(existing.Assignees).Where(id => id != leader);
                var removed = existing.Assignees.Except(task.Assignees).Where(id => id != leader);
                Log(data, task.GroupId, leader, $"Updated {task.Title}.");
                Notify(data, task.GroupId, task.Id, added, $"You were assigned {task.Title}");
                Notify(data, task.GroupId, null, removed, $"You were unassigned from {task.Title}");
                if (task.DueDate != existing.DueDate || task.DueTime != existing.DueTime)
                    Notify(data, task.GroupId, task.Id, existing.Assignees.Intersect(task.Assignees).Where(id => id != leader),
                        $"Deadline changed for {task.Title}");
            }
            Audit(data, leader, task.GroupId, index < 0 ? "Group task scheduled" : "Group task updated");
            Save(data);
            return true;
        }
    }

    public bool SubmitGroupTask(Guid account, Guid groupId, Guid taskId, bool forReview, string? document)
    {
        lock (gate)
        {
            var data = Read();
            var group = data.Groups.Find(group => group.Id == groupId);
            if (group is null || !CanEnter(group, account)) return false;
            var index = data.GroupTasks.FindIndex(task => task.Id == taskId && task.GroupId == groupId);
            if (index < 0) return false;
            var task = data.GroupTasks[index];
            if (!task.Assignees.Contains(account) || task.Stage is GroupTaskStage.Done or GroupTaskStage.PendingApproval)
                return false;
            data.GroupTasks[index] = task with
            {
                Stage = forReview ? GroupTaskStage.PendingApproval : GroupTaskStage.InProgress,
                Document = document
            };
            Log(data, groupId, account, forReview
                ? $"Submitted {task.Title} for review." : $"Saved progress on {task.Title}.");
            if (forReview && group.LeaderId != account)
                Notify(data, groupId, taskId, [group.LeaderId], $"{task.Title} is ready for review", review: true);
            Audit(data, account, groupId, forReview ? "Task submitted for review" : "Task progress saved");
            Save(data);
            return true;
        }
    }

    public bool ReviewGroupTask(Guid leader, Guid groupId, Guid taskId, bool approve,
        DateOnly? deadline, TimeOnly? time, string? note)
    {
        lock (gate)
        {
            var data = Read();
            if (!data.Groups.Any(group => group.Id == groupId && group.LeaderId == leader)) return false;
            var index = data.GroupTasks.FindIndex(task => task.Id == taskId && task.GroupId == groupId &&
                task.Stage == GroupTaskStage.PendingApproval);
            if (index < 0 || !approve && (deadline is null || time is null)) return false;
            var task = data.GroupTasks[index];
            data.GroupTasks[index] = approve
                ? task with { Stage = GroupTaskStage.Done }
                : task with { Stage = GroupTaskStage.ChangesRequested, DueDate = deadline!.Value,
                    DueTime = time!.Value, ReviewNote = note };
            Log(data, groupId, leader, approve ? $"Approved {task.Title}." : $"Requested changes on {task.Title}.");
            Notify(data, groupId, taskId, task.Assignees.Where(id => id != leader),
                approve ? $"{task.Title} was approved" : $"Changes requested for {task.Title}");
            Audit(data, leader, groupId, approve ? "Task approved" : "Task changes requested");
            Save(data);
            return true;
        }
    }

    private static bool CanEnter(PrivateGroup group, Guid account) =>
        group.LeaderId == account || group.Memberships.Any(member => member.AccountId == account && member.Approved);
}
