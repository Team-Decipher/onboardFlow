namespace OnboardFlow.Api.Common.Email;

public sealed record EmailMessage(
    string ToEmail,
    string ToName,
    string Subject,
    string HtmlContent,
    string? TextContent = null);

public interface IEmailService
{
    Task SendEmailAsync(EmailMessage message, CancellationToken cancellationToken = default);
}
