using System.Threading.RateLimiting;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using ScheduleStudio;

var builder = WebApplication.CreateBuilder(args);
var appData = builder.Configuration["ScheduleStudio:DataDirectory"]
    ?? Path.Combine(builder.Environment.ContentRootPath, "App_Data");
var protection = builder.Services.AddDataProtection()
    .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(appData, "keys")))
    .SetApplicationName("ScheduleStudio");
if (OperatingSystem.IsWindows()) protection.ProtectKeysWithDpapi();
builder.Services.AddRazorPages(options => options.Conventions.AuthorizePage("/Index"));
builder.Services.AddSingleton<StudioStore>();
builder.Services.AddSingleton<StudioPresence>();
builder.Services.AddSingleton<PasswordHasher<Account>>();
builder.Services.AddSingleton<RecoveryMail>();
builder.Services.AddSingleton<AccountCodes>();
builder.Services.AddHostedService(service => service.GetRequiredService<AccountCodes>());
builder.Services.AddHostedService<DeadlineReminderWorker>();
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/Account";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Events.OnValidatePrincipal = async context =>
        {
            var principal = context.Principal;
            var store = context.HttpContext.RequestServices.GetRequiredService<StudioStore>();
            var account = Guid.TryParse(principal?.FindFirstValue(ClaimTypes.NameIdentifier), out var id)
                ? store.FindAccount(id) : null;
            if (account is not null && (!account.IsDemo ||
                    builder.Configuration.GetValue<bool>("ScheduleStudio:EnableDemo") && principal?.HasClaim("demo", "true") == true)
                && principal?.FindFirstValue("password_version") ==
                ScheduleStudio.Pages.AccountModel.PasswordVersion(account)) return;
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync();
        };
    });
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("PersonalAccount", policy => policy.RequireAuthenticatedUser()
        .RequireAssertion(context => !context.User.HasClaim("demo", "true")));
    options.AddPolicy("Maintainer", policy => policy.RequireAuthenticatedUser().RequireAssertion(context =>
        !context.User.HasClaim("demo", "true") &&
        Guid.TryParse(builder.Configuration["ScheduleStudio:MaintainerAccountId"], out var allowed) &&
        allowed != Guid.Empty &&
        Guid.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var current) &&
        current == allowed));
});
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
        HttpMethods.IsPost(context.Request.Method) && (context.Request.Path == "/Account" ||
            context.Request.Path == "/Recover" || context.Request.Path == "/ResetPassword" ||
            context.Request.Path.StartsWithSegments("/Profile"))
            ? RateLimitPartition.GetFixedWindowLimiter(context.Connection.RemoteIpAddress?.ToString() ?? "local",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) })
            : RateLimitPartition.GetNoLimiter("other"));
});

var app = builder.Build();
app.UseStaticFiles();
app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
var presence = app.Services.GetRequiredService<StudioPresence>();
app.Use(async (context, next) =>
{
    if (Guid.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var account))
        presence.Record(account);
    await next(context);
});
app.UseAuthorization();
app.MapRazorPages();
app.Run();
