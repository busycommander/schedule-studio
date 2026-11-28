using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ScheduleStudio.Pages;

[Authorize(Policy = "Maintainer")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class MaintainerUsersModel(StudioStore store) : PageModel
{
    public (string Username, string Email)[] Users { get; private set; } = [];

    public void OnGet() => Users = store.ReadUserDirectory();
}
