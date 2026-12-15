using System.Net.Mail;

namespace Erp_Aits.Services;

public interface ICompanySignupEmailSender
{
    Task SendAsync(string email, string code, CancellationToken cancellationToken = default);
}

public sealed class CompanySignupEmailSender(IPlatformEmailSettings emailSettings) : ICompanySignupEmailSender
{
    public async Task SendAsync(string email, string code, CancellationToken cancellationToken = default)
    {
        var settings=emailSettings.Get();

        using var message = new MailMessage(settings.User, email)
        {
            Subject = "Verify your HRMS company email",
            Body = $"Your HRMS company signup verification code is: {code}\n\nThis code expires in 10 minutes. Your trial starts only after you submit the completed company form.\n\nIf you did not request this, ignore this email."
        };
        using var smtp=PlatformEmailSettings.CreateClient(settings);
        cancellationToken.ThrowIfCancellationRequested();
        await smtp.SendMailAsync(message, cancellationToken);
    }
}
