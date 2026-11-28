using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ScheduleStudio.Pages;

public sealed class ResetPasswordModel(AccountCodes recovery) : PageModel
{
    [TempData] public string? RecoveryGrant { get; set; }
    [TempData] public string? AccountNotice { get; set; }
    [BindProperty] public string? Password { get; set; }
    [BindProperty] public string? ConfirmPassword { get; set; }

    public IActionResult OnGet()
    {
        if (RecoveryGrant is null || !recovery.ValidGrant(RecoveryGrant))
            return RedirectToPage("/Recover");
        TempData.Keep(nameof(RecoveryGrant));
        return Page();
    }

    public IActionResult OnPost()
    {
        if (RecoveryGrant is null || !recovery.ValidGrant(RecoveryGrant))
            return RedirectToPage("/Recover");
        if (Password is null or { Length: < 12 or > 128 })
            ModelState.AddModelError(nameof(Password), "Use a password between 12 and 128 characters.");
        if (Password != ConfirmPassword)
            ModelState.AddModelError(nameof(ConfirmPassword), "The passwords must match.");
        if (!ModelState.IsValid)
        {
            TempData.Keep(nameof(RecoveryGrant));
            return Page();
        }
        if (!recovery.Reset(RecoveryGrant, Password!)) return RedirectToPage("/Recover");
        AccountNotice = "Password reset. Sign in with your new password.";
        return RedirectToPage("/Account");
    }
}
