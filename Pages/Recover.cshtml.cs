using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ScheduleStudio.Pages;

public sealed class RecoverModel(AccountCodes recovery) : PageModel
{
    [BindProperty] public string? Email { get; set; }
    [BindProperty] public string? Code { get; set; }
    public string? Message { get; private set; }
    public bool InvalidCode { get; private set; }
    public bool Available => recovery.Available;
    [TempData] public string? RecoveryGrant { get; set; }

    public IActionResult OnPostSend()
    {
        Code = null;
        ModelState.Remove(nameof(Code));
        if (!ValidEmail())
            ModelState.AddModelError(nameof(Email), "Enter your account email address.");
        else if (Available)
        {
            recovery.Issue(Email!.Trim());
            Message = "If that email belongs to an account, a code will be sent.";
        }
        return Page();
    }

    public IActionResult OnPostVerify()
    {
        if (!Available) return Page();
        if (!ValidEmail())
        {
            ModelState.AddModelError(nameof(Email), "Enter your account email address.");
            return Page();
        }
        var grant = Code is { Length: 6 } && Code.All(char.IsAsciiDigit)
            ? recovery.Verify(Email!.Trim(), Code) : null;
        if (grant is null)
        {
            InvalidCode = true;
            ModelState.AddModelError(nameof(Code), "Incorrect or expired code. Try again or select Send code.");
            return Page();
        }
        RecoveryGrant = grant;
        return RedirectToPage("/ResetPassword");
    }

    private bool ValidEmail() => Email?.Trim() is { Length: > 0 and <= 254 } email &&
        new EmailAddressAttribute().IsValid(email);
}
