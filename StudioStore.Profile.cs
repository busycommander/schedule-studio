namespace ScheduleStudio;

public sealed partial class StudioStore
{
    public bool SetEmailVerified(Account current)
    {
        lock (gate)
        {
            var data = Read();
            var index = data.Accounts.FindIndex(account => account.Id == current.Id &&
                account.Email == current.Email && account.PasswordHash == current.PasswordHash);
            if (index < 0) return false;
            if (data.Accounts[index].EmailVerified) return true;
            data.Accounts[index] = data.Accounts[index] with { EmailVerified = true };
            Audit(data, current.Id, null, "Account email verified");
            Save(data);
            return true;
        }
    }

    public bool UpdateUsername(Guid id, string username)
    {
        lock (gate)
        {
            var data = Read();
            var index = data.Accounts.FindIndex(account => account.Id == id);
            if (index < 0 || data.Accounts.Any(account => account.Id != id && EqualsLogin(account.Username, username)))
                return false;
            if (data.Accounts[index].Username == username) return true;
            data.Accounts[index] = data.Accounts[index] with { Username = username };
            Audit(data, id, null, "Username updated");
            Save(data);
            return true;
        }
    }

    public bool UpdateEmail(Account current, string email)
    {
        lock (gate)
        {
            var data = Read();
            var index = data.Accounts.FindIndex(account => account.Id == current.Id &&
                account.Email == current.Email && account.PasswordHash == current.PasswordHash);
            if (index < 0 || data.Accounts.Any(account => EqualsLogin(account.Email, email))) return false;
            data.Accounts[index] = data.Accounts[index] with { Email = email, EmailVerified = false };
            Audit(data, current.Id, null, "Account email changed");
            Save(data);
            return true;
        }
    }

    public void SaveReminders(Guid id, bool group, int groupDays, bool personal, int personalDays)
    {
        lock (gate)
        {
            var data = Read();
            var index = data.Accounts.FindIndex(account => account.Id == id);
            if (index < 0) return;
            data.Accounts[index] = data.Accounts[index] with
            {
                GroupReminder = group,
                GroupLeadDays = groupDays,
                PersonalReminder = personal,
                PersonalLeadDays = personalDays
            };
            Audit(data, id, null, "Email reminder preferences updated");
            Save(data);
        }
    }
}
