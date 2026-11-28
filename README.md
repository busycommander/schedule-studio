# Schedule Studio

Create an account, sign in with a username or email, and add dated tasks to a personal schedule with Day, Week, Month, and Year views. The Day view places timed tasks on a 24-hour timeline. Each personal task can be To do, In progress, or Done. In Private Group, create a group or request to join one using its invite code or link. Group leaders can approve or decline requests and remove members.

On the group calendar, a leader can schedule a task and assign it to one or more members. Assignees can save progress or submit for review, with an optional document link. The leader can approve the work or request changes with a new deadline and an optional note.

Members can leave a group from its overview. Leaving revokes group access, clears the departing member from active assignments, and notifies the leader. Co-assignees and completed task history are kept. Leaders can open the reassignment list from group management and assign those tasks again in the calendar.

Approved group members can see the group's activity history. The notification bell opens the signed-in account's inbox for relevant assignments, deadline changes, reviews, and membership decisions.

My Group Tasks lists the signed-in member's assignments across private groups. Each group's Progress Sheet lists deadlines, assignees and statuses, with a My tasks filter.

The personal workspace can preview and import UTF-8 CSV files. Use the header
`title,due_date,due_time,description,status`. Only `title` and `due_date` are required.
Use `YYYY-MM-DD` for dates, `HH:mm` for optional 24-hour times, and `To do`,
`In progress`, or `Done` for status. Export the selected week or the entire personal schedule.

## Demo videos

- [Personal workspace demo (MP4)](https://github.com/busycommander/schedule-studio/releases/download/v0.1.0/schedule-studio-personal-demo.mp4) shows task creation, status changes, calendar views, and CSV import and export.
- [Private group demo (MP4)](https://github.com/busycommander/schedule-studio/releases/download/v0.1.0/schedule-studio-group-demo.mp4) shows the member and leader side by side as they join a group, assign work, request changes, and approve a task.

## Download a release

See [GitHub Releases](https://github.com/busycommander/schedule-studio/releases) for the Windows x64 package. Install the ASP.NET Core 10 Runtime, extract the ZIP, and run this command from the extracted folder:

```powershell
dotnet ScheduleStudio.dll --urls http://localhost:5274
```

Keep the terminal open. Once the server is listening, enter `http://localhost:5274`
in your browser on the same computer. This address only works while Schedule
Studio is running locally.

## Run locally

Install the .NET 10 SDK and run this command from the project folder.

```powershell
dotnet run --urls http://localhost:5274
```

Keep the terminal open and enter `http://localhost:5274` in your local browser.

The app starts empty. The local JSON store is created on the first write under `App_Data`, which is ignored by Git. `ScheduleStudio__DataDirectory` can point to a separate runtime folder.

## Account email delivery

Set `Mail__Host`, `Mail__From`, and your SMTP provider's `Mail__Username` and `Mail__Password` in the environment that starts the app. `Mail__Port` defaults to 587 and `Mail__EnableSsl` defaults to true. Keep credentials outside the repository. Restart the app after configuring delivery.

Forgot password verifies a single-use six-digit code before opening the reset page. Codes and reset grants expire after ten minutes and are cleared when the server restarts. Resetting a password invalidates existing sign-in sessions. A development-only `Mail__PickupDirectory` can point to an existing local folder for testing without an SMTP provider.

When mail is configured, new registrations also require a separate, single-use code sent to the address entered on the registration form. The no-mail local preview can still create accounts for local development. Set `ScheduleStudio__RequireEmailVerification=true` to block registration whenever email delivery is unavailable. Accounts created before verification is enabled retain their existing access.

The profile can update the username, change the password with the current password, or change the email by confirming a code sent to the current address. The email change code authorizes the change from the existing address, so the new address is saved without a Verified badge. Changing the password or email invalidates existing sign-in sessions.

Opt in from Profile to receive personal and group deadline reminders at separate lead times. The app checks each minute while running, starting at 9:00 AM on the selected reminder day in the server's time zone. If it was offline at send time, it can catch up before the deadline. The worker skips completed tasks and group submissions awaiting review. Each task deadline is recorded after delivery to prevent normal repeat sends. Verify your current email in Profile if your account was created without email verification or you recently changed your address.

## Self-host for a private team

Build the app with `dotnet publish -c Release -o ./publish` using the .NET 10 SDK.
Copy the published files onto a server with the ASP.NET Core 10 Runtime. Start
`ScheduleStudio.dll` with `dotnet` and keep one app instance running.

Configure these settings on the server:

| Setting | Internal deployment |
| --- | --- |
| `ScheduleStudio__DataDirectory` | An absolute path to a private, persistent directory writable by the app. Back it up as part of regular server maintenance. |
| `ScheduleStudio__EnableDemo` | Set to `false` to keep the shared demo disabled. |
| `ScheduleStudio__MaintainerAccountId` | Set after registering the account that will manage this instance. See below. |
| Mail settings | Configure SMTP if you need account verification, password recovery, or deadline reminders. |

Serve the app over HTTPS and restrict access to your team through your internal
network, VPN, or an access-controlled reverse proxy. Disabling the demo leaves
regular registration available to anyone who can reach the application.

Each installation starts with an empty store and manages its own users, groups,
and maintainer. Keep runtime data and mail credentials on the deployment host.

## Set up the maintainer

The dashboard and audit log require an explicitly configured existing account. After registering, run the following locally from the project folder to list account IDs and usernames. Only those two fields are printed.

```powershell
(Get-Content App_Data/studio.json -Raw | ConvertFrom-Json).Accounts | Select-Object Id, Username
```

Set `ScheduleStudio__MaintainerAccountId` to the chosen account ID in the environment that starts the app, then restart. Sign in with that account and open `/Maintainer` on your running instance. The audit records events as they occur. Usage metrics count recent signed-in requests, and service health confirms that the app itself is responding.
If you configured a separate data directory, read `studio.json` from that
directory instead. For a deployed instance, open `/Maintainer` on your own
site after signing in.

The maintainer-only **Users** page lists registered usernames and email addresses.

## Shared demo

Set `ScheduleStudio__EnableDemo=true` to add **Try the demo** to the sign-in page. The first visitor creates a shared, initially empty workspace. Its account has no password sign-in and can use its own personal schedule and groups. Visitors share their changes in that workspace. Account settings, regular private groups, and maintainer pages require a regular account with the appropriate access.

## Build a release

Run `dotnet publish -c Release` from this folder. The build excludes `App_Data`, so local accounts, passwords, schedules, audit records, and signing keys stay out of the published files.

Run the published application on a host with the ASP.NET Core 10 runtime. For a hosted demo, use HTTPS and a single running instance with a private, persistent data directory configured through `ScheduleStudio__DataDirectory`. Set mail and maintainer configuration for the hosted instance separately. A fresh deployment starts empty.

## License

[MIT](LICENSE)
