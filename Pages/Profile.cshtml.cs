using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ScheduleStudio.Pages;

[Authorize(Policy = "PersonalAccount")]
public sealed class ProfileModel(StudioStore store, AccountCodes codes, PasswordHasher<Account> hasher) : PageModel
{
    private Guid AccountId => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    public Account Current { get; private set; } = null!;
    public string? Section { get; private set; }
    public bool MailAvailable => codes.Available;
    public string? NewEmail { get; private set; }
    public string? Error { get; private set; }
    public string? CodeError { get; private set; }
    public string? Information { get; private set; }
    [TempData] public string? ProfileNotice { get; set; }
    [TempData] public string? AccountNotice { get; set; }

    public IActionResult OnGet(string? section)
    {
        if (section is not (null or "email" or "password" or "verify") || !Load(section)) return NotFound();
        return Page();
    }

    public IActionResult OnPostUsername(string? username)
    {
        if (!Load(null)) return NotFound();
        var value = username?.Trim() ?? "";
        if (!Regex.IsMatch(value, "^[a-zA-Z0-9_.-]{3,40}$"))
            return Invalid("Use 3–40 letters, numbers, dots, underscores or hyphens.");
        if (!store.UpdateUsername(AccountId, value)) return Invalid("That username is already registered.");
        ProfileNotice = "Username updated.";
        return RedirectToPage(new { section = "" });
    }

    public IActionResult OnPostReminders(bool groupReminder, int groupDays, bool personalReminder, int personalDays)
    {
        if (!Load(null)) return NotFound();
        if (!ModelState.IsValid || groupDays is < 1 or > 30 || personalDays is < 1 or > 30)
            return Invalid("Choose a reminder between 1 and 30 days before the deadline.");
        store.SaveReminders(AccountId, groupReminder, groupDays, personalReminder, personalDays);
        ProfileNotice = "Email reminder preferences saved.";
        return RedirectToPage(new { section = "" });
    }

    public IActionResult OnPostSendEmailCode(string? newEmail)
    {
        if (!Load("email")) return NotFound();
        NewEmail = newEmail?.Trim();
        if (!MailAvailable) return Invalid("Email delivery must be configured first.");
        if (!ValidNewEmail(NewEmail)) return Invalid("Enter a valid email address different from your current address.");
        if (store.FindAccount(NewEmail!) is not null) return Invalid("That email address is already registered.");
        codes.Issue(Current.Email, AccountCodePurpose.ChangeEmail, NewEmail!);
        Information = "A code will be sent to your current email address.";
        return Page();
    }

    public IActionResult OnPostSendVerification()
    {
        if (!Load("verify")) return NotFound();
        if (Current.EmailVerified) return RedirectToPage(new { section = "" });
        if (!MailAvailable) return Invalid("Email delivery must be configured first.");
        codes.Issue(Current.Email, AccountCodePurpose.VerifyCurrentEmail);
        Information = "A code will be sent to your account email.";
        return Page();
    }

    public IActionResult OnPostVerifyEmail(string? code)
    {
        if (!Load("verify")) return NotFound();
        if (Current.EmailVerified) return RedirectToPage(new { section = "" });
        if (!MailAvailable) return Invalid("Email delivery must be configured first.");
        if (code is not { Length: 6 } || !code.All(char.IsAsciiDigit) || !codes.VerifyCurrentEmail(Current.Email, code))
        {
            CodeError = "Incorrect or expired code. Try again or select Send code.";
            return Page();
        }
        if (!store.SetEmailVerified(Current)) return Invalid("Your account changed. Please try again.");
        ProfileNotice = "Email verified.";
        return RedirectToPage(new { section = "" });
    }

    public async Task<IActionResult> OnPostChangeEmailAsync(string? newEmail, string? code)
    {
        if (!Load("email")) return NotFound();
        NewEmail = newEmail?.Trim();
        if (!MailAvailable) return Invalid("Email delivery must be configured first.");
        if (!ValidNewEmail(NewEmail)) return Invalid("Enter a valid email address different from your current address.");
        if (store.FindAccount(NewEmail!) is not null) return Invalid("That email address is already registered.");
        if (code is not { Length: 6 } || !code.All(char.IsAsciiDigit) ||
            !codes.VerifyEmailChange(Current.Email, NewEmail!, code))
        {
            CodeError = "Incorrect or expired code. Try again or select Send code.";
            return Page();
        }
        if (!store.UpdateEmail(Current, NewEmail!))
            return Invalid("Your account changed while this request was open. Please try again.");
        await HttpContext.SignOutAsync();
        AccountNotice = "Email updated. Sign in with your new email or username.";
        return RedirectToPage("/Account");
    }

    public async Task<IActionResult> OnPostChangePasswordAsync(string? currentPassword, string? password, string? confirmPassword)
    {
        if (!Load("password")) return NotFound();
        if (currentPassword is null or { Length: > 128 } ||
            hasher.VerifyHashedPassword(Current, Current.PasswordHash, currentPassword) == PasswordVerificationResult.Failed)
            return Invalid("Check your current password.");
        if (password is null or { Length: < 12 or > 128 })
            return Invalid("Use a new password between 12 and 128 characters.");
        if (password != confirmPassword) return Invalid("The new passwords must match.");
        if (!store.UpdatePassword(AccountId, Current.Email, Current.PasswordHash,
                hasher.HashPassword(Current, password), "Password changed"))
            return Invalid("Your account changed while this request was open. Please try again.");
        await HttpContext.SignOutAsync();
        AccountNotice = "Password updated. Sign in with your new password.";
        return RedirectToPage("/Account");
    }

    private bool Load(string? section)
    {
        Section = section;
        var current = store.FindAccount(AccountId);
        if (current is null) return false;
        Current = current;
        return true;
    }

    private bool ValidNewEmail(string? value) => value is { Length: > 0 and <= 254 } &&
        new EmailAddressAttribute().IsValid(value) &&
        !string.Equals(value, Current.Email, StringComparison.OrdinalIgnoreCase);

    private IActionResult Invalid(string message)
    {
        Error = message;
        return Page();
    }
}
