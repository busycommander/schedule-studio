using System.Net;
using System.Net.Mail;

namespace ScheduleStudio;

public sealed class RecoveryMail(IConfiguration settings, IWebHostEnvironment environment)
{
    private string? Pickup => environment.IsDevelopment() ? settings["Mail:PickupDirectory"] : null;
    public bool Available => !string.IsNullOrWhiteSpace(settings["Mail:From"]) &&
        (!string.IsNullOrWhiteSpace(settings["Mail:Host"]) || !string.IsNullOrWhiteSpace(Pickup));

    public Task SendCodeAsync(string recipient, string code, AccountCodePurpose purpose)
    {
        var (subject, label) = purpose switch
        {
            AccountCodePurpose.Registration => ("Verify your Schedule Studio email", "registration"),
            AccountCodePurpose.ChangeEmail => ("Confirm your Schedule Studio email change", "email change"),
            AccountCodePurpose.VerifyCurrentEmail => ("Verify your Schedule Studio email", "email verification"),
            _ => ("Your Schedule Studio password reset code", "password reset")
        };
        return SendAsync(recipient, subject,
            $"Your {label} code is {code}. It expires in 10 minutes. If you did not request this, you can ignore this message.");
    }

    public async Task SendAsync(string recipient, string subject, string body, CancellationToken cancellationToken = default)
    {
        using var message = new MailMessage(settings["Mail:From"]!, recipient)
        {
            Subject = subject,
            Body = body
        };
        using var client = new SmtpClient();
        if (Pickup is { Length: > 0 } pickup)
        {
            client.DeliveryMethod = SmtpDeliveryMethod.SpecifiedPickupDirectory;
            client.PickupDirectoryLocation = Path.GetFullPath(pickup);
        }
        else
        {
            client.Host = settings["Mail:Host"]!;
            client.Port = settings.GetValue("Mail:Port", 587);
            client.EnableSsl = settings.GetValue("Mail:EnableSsl", true);
            if (settings["Mail:Username"] is { Length: > 0 } username)
                client.Credentials = new NetworkCredential(username, settings["Mail:Password"]);
        }
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(12));
        await client.SendMailAsync(message, timeout.Token);
    }
}
