using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace OnboardFlow.Api.Common.Email;

public sealed class BrevoEmailService : IEmailService
{
    private readonly HttpClient _httpClient;
    private readonly BrevoOptions _options;
    private readonly ILogger<BrevoEmailService> _logger;

    public BrevoEmailService(
        HttpClient httpClient,
        IOptions<BrevoOptions> options,
        ILogger<BrevoEmailService> logger)
    {
        _httpClient = httpClient;
        _options = options.Value;
        _logger = logger;
    }

    public async Task SendEmailAsync(EmailMessage message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        if (string.IsNullOrWhiteSpace(_options.ApiKey))
        {
            _logger.LogError(
                "Brevo API key is not configured. Email delivery to {RecipientEmail} with subject {Subject} cannot proceed.",
                message.ToEmail,
                message.Subject);

            throw new InvalidOperationException("Email delivery service is not configured.");
        }

        var baseUrl = string.IsNullOrWhiteSpace(_options.ApiBaseUrl)
            ? "https://api.brevo.com/v3/"
            : _options.ApiBaseUrl.TrimEnd('/') + "/";

        var endpointUri = _httpClient.BaseAddress != null
            ? new Uri(_httpClient.BaseAddress, "smtp/email")
            : new Uri(new Uri(baseUrl, UriKind.Absolute), "smtp/email");

        var payload = new BrevoSendEmailRequest
        {
            Sender = new BrevoContact
            {
                Email = _options.SenderEmail,
                Name = _options.SenderName
            },
            To =
            [
                new BrevoContact
                {
                    Email = message.ToEmail,
                    Name = string.IsNullOrWhiteSpace(message.ToName) ? message.ToEmail : message.ToName
                }
            ],
            Subject = message.Subject,
            HtmlContent = message.HtmlContent,
            TextContent = message.TextContent
        };

        using var request = new HttpRequestMessage(HttpMethod.Post, endpointUri)
        {
            Content = JsonContent.Create(payload)
        };
        request.Headers.Add("api-key", _options.ApiKey);
        request.Headers.Add("Accept", "application/json");

        using var response = await _httpClient.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            _logger.LogError(
                "Brevo API returned status {StatusCode} while sending email to {RecipientEmail} with subject {Subject}.",
                (int)response.StatusCode,
                message.ToEmail,
                message.Subject);

            throw new InvalidOperationException(
                $"Brevo email delivery failed with status code {(int)response.StatusCode}.");
        }

        _logger.LogInformation(
            "Transactional email sent via Brevo to {RecipientEmail} with subject {Subject}.",
            message.ToEmail,
            message.Subject);
    }

    private sealed class BrevoSendEmailRequest
    {
        [JsonPropertyName("sender")]
        public BrevoContact Sender { get; set; } = new();

        [JsonPropertyName("to")]
        public List<BrevoContact> To { get; set; } = [];

        [JsonPropertyName("subject")]
        public string Subject { get; set; } = string.Empty;

        [JsonPropertyName("htmlContent")]
        public string HtmlContent { get; set; } = string.Empty;

        [JsonPropertyName("textContent")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? TextContent { get; set; }
    }

    private sealed class BrevoContact
    {
        [JsonPropertyName("email")]
        public string Email { get; set; } = string.Empty;

        [JsonPropertyName("name")]
        public string Name { get; set; } = string.Empty;
    }
}
