namespace OnboardFlow.Api.Common.Email;

public sealed class BrevoOptions
{
    public const string SectionName = "Brevo";

    public string ApiKey { get; set; } = string.Empty;
    public string SenderEmail { get; set; } = "noreply@onboardflow.app";
    public string SenderName { get; set; } = "OnboardFlow";
    public string ApiBaseUrl { get; set; } = "https://api.brevo.com/v3/";
}
