using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ScheduleStudio.Pages;

public sealed class AccountModel(StudioStore store, PasswordHasher<Account> hasher,
    AccountCodes codes, IConfiguration configuration) : PageModel
{
    [BindProperty] public string? Login { get; set; }
    [BindProperty] public string? Username { get; set; }
    [BindProperty] public string? Email { get; set; }
    [BindProperty] public string? Password { get; set; }
    [BindProperty] public string? ConfirmPassword { get; set; }
    [BindProperty] public string? VerificationCode { get; set; }
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }
    [TempData] public string? AccountNotice { get; set; }
    public bool Register { get; set; }
    public bool DemoAvailable => configuration.GetValue<bool>("ScheduleStudio:EnableDemo");
    public bool VerificationAvailable => codes.Available;
    public bool VerificationRequired => VerificationAvailable ||
        configuration.GetValue<bool>("ScheduleStudio:RequireEmailVerification");
    public string? VerificationMessage { get; private set; }

    public IActionResult OnGet(bool register = false)
    {
        Register = register;
        return User.Identity?.IsAuthenticated == true ? AfterSignIn() : Page();
    }

    public async Task<IActionResult> OnPostSignInAsync()
    {
        var account = Login is { Length: <= 254 } ? store.FindAccount(Login.Trim()) : null;
        if (account is null || account.IsDemo || Password is null or { Length: > 128 }
            || hasher.VerifyHashedPassword(account, account.PasswordHash, Password) == PasswordVerificationResult.Failed)
        {
            store.RecordAudit(account?.Id, null, "Sign-in", false, "Invalid credentials");
            ModelState.AddModelError(string.Empty, "Check your email or username and password.");
            return Page();
        }
        return await SignInAsync(account);
    }

    public async Task<IActionResult> OnPostDemoAsync()
    {
        if (!DemoAvailable) return NotFound();
        var account = store.GetOrCreateDemoAccount();
        await SignInAsync(account);
        return RedirectToPage("/Index");
    }

    public async Task<IActionResult> OnPostRegisterAsync()
    {
        Register = true;
        var username = Username?.Trim() ?? "";
        var email = Email?.Trim() ?? "";
        if (!Regex.IsMatch(username, "^[a-zA-Z0-9_.-]{3,40}$"))
            ModelState.AddModelError(nameof(Username), "Use 3–40 letters, numbers, dots, underscores or hyphens.");
        if (email.Length is 0 or > 254 || !new EmailAddressAttribute().IsValid(email))
            ModelState.AddModelError(nameof(Email), "Enter a valid email address.");
        if (Password is null or { Length: < 12 or > 128 })
            ModelState.AddModelError(nameof(Password), "Use a password between 12 and 128 characters.");
        if (Password != ConfirmPassword)
            ModelState.AddModelError(nameof(ConfirmPassword), "The passwords must match.");
        if (VerificationRequired && !VerificationAvailable)
            ModelState.AddModelError(string.Empty, "Registration is unavailable until email delivery is configured.");
        if (!ModelState.IsValid) return Page();

        if (store.FindAccount(username) is not null || store.FindAccount(email) is not null)
        {
            ModelState.AddModelError(string.Empty, "That username or email is already registered.");
            return Page();
        }
        if (VerificationRequired && (VerificationCode is not { Length: 6 } ||
            !VerificationCode.All(char.IsAsciiDigit) || !codes.VerifyRegistration(email, VerificationCode)))
        {
            ModelState.AddModelError(nameof(VerificationCode), "Incorrect or expired code. Try again or select Send code.");
            return Page();
        }
        var account = new Account(Guid.NewGuid(), username, email, "", EmailVerified: VerificationRequired);
        account = account with { PasswordHash = hasher.HashPassword(account, Password!) };
        if (!store.CreateAccount(account))
        {
            ModelState.AddModelError(string.Empty, "That username or email is already registered.");
            return Page();
        }
        return await SignInAsync(account);
    }

    public IActionResult OnPostSendRegistration()
    {
        Register = true;
        VerificationCode = null;
        ModelState.Remove(nameof(VerificationCode));
        var email = Email?.Trim();
        if (email is null or { Length: 0 or > 254 } || !new EmailAddressAttribute().IsValid(email))
            ModelState.AddModelError(nameof(Email), "Enter a valid email address.");
        else if (VerificationAvailable)
        {
            codes.Issue(email, AccountCodePurpose.Registration);
            VerificationMessage = "If the address is available, a verification code will be sent.";
        }
        return Page();
    }

    private async Task<IActionResult> SignInAsync(Account account)
    {
        List<Claim> claims = [new(ClaimTypes.NameIdentifier, account.Id.ToString()),
            new(ClaimTypes.Name, account.Username), new("password_version", PasswordVersion(account))];
        if (account.IsDemo) claims.Add(new("demo", "true"));
        var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
        await HttpContext.SignInAsync(new ClaimsPrincipal(identity));
        store.RecordAudit(account.Id, null, account.IsDemo ? "Demo sign-in" : "Sign-in");
        return AfterSignIn();
    }

    private IActionResult AfterSignIn() => Url.IsLocalUrl(ReturnUrl)
        ? LocalRedirect(ReturnUrl!) : RedirectToPage("/Index");

    internal static string PasswordVersion(Account account) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(account.PasswordHash + "\n" + account.Email)));
}
