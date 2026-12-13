using System.Net;
using System.Security.Claims;
using System.Text.Json;
using System.Web;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OnboardFlow.Api.Common.Authorization;
using OnboardFlow.Api.Common.Email;
using OnboardFlow.Api.Controllers;
using OnboardFlow.Api.Data;
using OnboardFlow.Api.Models;
using OnboardFlow.Api.Modules.UsersAndAccess.Domain;
using OnboardFlow.Api.Modules.UsersAndAccess.DTOs;
using OnboardFlow.Api.Modules.UsersAndAccess.Services;
using OnboardFlow.Api.Modules.UsersAndAccess.Validators;
using ClientOrganisation = OnboardFlow.Api.Modules.UsersAndAccess.Domain.ClientOrganisation;
using Xunit;

namespace OnboardFlow.Api.Tests;

public class PasswordResetTests
{
    private static AppDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new AppDbContext(options);
    }

    private static IConfiguration CreateConfig() =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:Key"] = "unit-test-secret-key-at-least-32-characters-long-123456",
                ["Jwt:Issuer"] = "OnboardFlowTest",
                ["Jwt:Audience"] = "OnboardFlowTestAudience",
                ["App:FrontendUrl"] = "http://localhost:3000"
            })
            .Build();

    private static AuthService CreateAuthService(AppDbContext db) =>
        new(db, new TokenService(CreateConfig()), new Sha256PasswordHasher());

    private static PasswordResetService CreateResetService(AppDbContext db, RecordingEmailService emailService) =>
        new(
            db,
            new Sha256PasswordHasher(),
            emailService,
            CreateConfig(),
            NullLogger<PasswordResetService>.Instance);

    private static async Task<User> SeedUserAsync(
        AppDbContext db,
        string email = "nimali@example.com",
        string password = "old-password-123",
        bool isActive = true,
        string role = AppRoles.Client)
    {
        Guid? orgId = null;
        if (role == AppRoles.Client)
        {
            var org = new ClientOrganisation
            {
                Id = Guid.NewGuid(),
                Name = "Ceylon Exports",
                Category = "Enterprise"
            };
            db.ClientOrganisations.Add(org);
            orgId = org.Id;
        }

        var user = new User
        {
            Id = Guid.NewGuid(),
            Email = email,
            FullName = "Nimali Perera",
            Role = role,
            ClientOrganisationId = orgId,
            PasswordHash = new Sha256PasswordHasher().Hash(password),
            IsActive = isActive
        };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user;
    }

    private static string ExtractTokenFromEmail(EmailMessage message)
    {
        var marker = "/reset-password?token=";
        var start = message.TextContent!.IndexOf(marker, StringComparison.Ordinal);
        Assert.True(start >= 0, "Reset URL should be present in email text content.");
        var urlPart = message.TextContent[(start + marker.Length)..];
        var end = urlPart.IndexOfAny(['\r', '\n', ' ']);
        var encodedToken = end >= 0 ? urlPart[..end] : urlPart;
        return HttpUtility.UrlDecode(encodedToken);
    }

    // ── BrevoEmailService tests ───────────────────────────────────────────────

    [Fact]
    public async Task BrevoEmailService_SendsExpectedRequest_WhenApiKeyIsConfigured()
    {
        var handler = new StubHttpMessageHandler(new HttpResponseMessage(HttpStatusCode.Created));
        var httpClient = new HttpClient(handler);
        var options = Options.Create(new BrevoOptions
        {
            ApiKey = "test-brevo-key",
            SenderEmail = "noreply@onboardflow.app",
            SenderName = "OnboardFlow",
            ApiBaseUrl = "https://api.brevo.com/v3/"
        });

        var service = new BrevoEmailService(httpClient, options, NullLogger<BrevoEmailService>.Instance);

        await service.SendEmailAsync(new EmailMessage(
            "user@example.com",
            "Test User",
            "Reset your password",
            "<p>Reset</p>",
            "Reset"));

        Assert.Single(handler.Requests);
        var req = handler.Requests[0];
        Assert.Equal(HttpMethod.Post, req.Method);
        Assert.Equal("https://api.brevo.com/v3/smtp/email", req.RequestUri?.ToString());
        Assert.Equal("test-brevo-key", req.Headers.GetValues("api-key").Single());

        using var doc = JsonDocument.Parse(handler.RequestBodies[0]);
        Assert.Equal("noreply@onboardflow.app", doc.RootElement.GetProperty("sender").GetProperty("email").GetString());
        Assert.Equal("user@example.com", doc.RootElement.GetProperty("to")[0].GetProperty("email").GetString());
        Assert.Equal("Reset your password", doc.RootElement.GetProperty("subject").GetString());
    }

    [Fact]
    public async Task BrevoEmailService_Throws_WhenBrevoReturnsNonSuccessStatus()
    {
        var handler = new StubHttpMessageHandler(new HttpResponseMessage(HttpStatusCode.Unauthorized));
        var httpClient = new HttpClient(handler);
        var options = Options.Create(new BrevoOptions { ApiKey = "bad-key" });

        var service = new BrevoEmailService(httpClient, options, NullLogger<BrevoEmailService>.Instance);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.SendEmailAsync(new EmailMessage("user@example.com", "User", "Subj", "<p>Hi</p>")));
    }

    [Fact]
    public async Task BrevoEmailService_SkipsHttpCall_WhenApiKeyIsMissing()
    {
        var handler = new StubHttpMessageHandler(new HttpResponseMessage(HttpStatusCode.OK));
        var httpClient = new HttpClient(handler);
        var options = Options.Create(new BrevoOptions { ApiKey = "" });

        var service = new BrevoEmailService(httpClient, options, NullLogger<BrevoEmailService>.Instance);

        await service.SendEmailAsync(new EmailMessage("user@example.com", "User", "Subj", "<p>Hi</p>"));

        Assert.Empty(handler.Requests);
    }

    // ── Forgot Password anti-enumeration & token issuance ─────────────────────

    [Fact]
    public async Task ForgotPassword_ReturnsSameGenericOk_ForActiveNonExistentAndDeactivatedUsers()
    {
        await using var db = CreateDbContext();
        await SeedUserAsync(db, email: "active@example.com", isActive: true);
        await SeedUserAsync(db, email: "inactive@example.com", isActive: false);

        var emailService = new RecordingEmailService();
        var resetService = CreateResetService(db, emailService);
        var controller = new AuthController(CreateAuthService(db));
        var validator = new ForgotPasswordRequestValidator();

        var activeRes = await controller.ForgotPassword(
            new ForgotPasswordRequest { Email = "ACTIVE@example.com" }, validator, resetService, CancellationToken.None);
        var missingRes = await controller.ForgotPassword(
            new ForgotPasswordRequest { Email = "nobody@example.com" }, validator, resetService, CancellationToken.None);
        var inactiveRes = await controller.ForgotPassword(
            new ForgotPasswordRequest { Email = "inactive@example.com" }, validator, resetService, CancellationToken.None);

        var activeOk = Assert.IsType<OkObjectResult>(activeRes);
        var missingOk = Assert.IsType<OkObjectResult>(missingRes);
        var inactiveOk = Assert.IsType<OkObjectResult>(inactiveRes);

        var activeMsg = JsonSerializer.Serialize(activeOk.Value);
        Assert.Equal(activeMsg, JsonSerializer.Serialize(missingOk.Value));
        Assert.Equal(activeMsg, JsonSerializer.Serialize(inactiveOk.Value));

        // Only active user receives an email and gets a hashed token
        Assert.Single(emailService.SentMessages);
        Assert.Equal("active@example.com", emailService.SentMessages[0].ToEmail);

        var tokens = await db.PasswordResetTokens.ToListAsync();
        Assert.Single(tokens);
        var rawToken = ExtractTokenFromEmail(emailService.SentMessages[0]);
        Assert.NotEqual(rawToken, tokens[0].TokenHash);
        Assert.Equal(PasswordResetService.HashToken(rawToken), tokens[0].TokenHash);
    }

    [Fact]
    public async Task ForgotPassword_InvalidatesPreviousUnusedTokens_AndRejectsInvalidEmail()
    {
        await using var db = CreateDbContext();
        var user = await SeedUserAsync(db, email: "nimali@example.com", isActive: true);

        var emailService = new RecordingEmailService();
        var resetService = CreateResetService(db, emailService);
        var controller = new AuthController(CreateAuthService(db));
        var validator = new ForgotPasswordRequestValidator();

        var badRes = await controller.ForgotPassword(
            new ForgotPasswordRequest { Email = "not-an-email" }, validator, resetService, CancellationToken.None);
        Assert.IsType<BadRequestObjectResult>(badRes);

        await controller.ForgotPassword(
            new ForgotPasswordRequest { Email = "nimali@example.com" }, validator, resetService, CancellationToken.None);
        await controller.ForgotPassword(
            new ForgotPasswordRequest { Email = "nimali@example.com" }, validator, resetService, CancellationToken.None);

        var tokens = await db.PasswordResetTokens
            .Where(t => t.UserId == user.Id)
            .OrderBy(t => t.CreatedAtUtc)
            .ToListAsync();

        Assert.Equal(2, tokens.Count);
        Assert.NotNull(tokens[0].UsedAtUtc);
        Assert.Null(tokens[1].UsedAtUtc);
    }

    // ── Reset Password, single-use, expiration & login verification ───────────

    [Fact]
    public async Task ResetPassword_UpdatesPasswordHash_EnforcesSingleUse_AndAllowsLoginWithNewPassword()
    {
        await using var db = CreateDbContext();
        await SeedUserAsync(db, email: "nimali@example.com", password: "old-password-123", isActive: true);

        var emailService = new RecordingEmailService();
        var resetService = CreateResetService(db, emailService);
        var authService = CreateAuthService(db);
        var controller = new AuthController(authService);

        await resetService.RequestPasswordResetAsync("nimali@example.com");
        var rawToken = ExtractTokenFromEmail(emailService.SentMessages[0]);

        var validateOk = await controller.ValidateResetToken(rawToken, resetService, CancellationToken.None);
        Assert.IsType<OkObjectResult>(validateOk);

        var resetValidator = new ResetPasswordRequestValidator();
        var resetRes = await controller.ResetPassword(
            new ResetPasswordRequest
            {
                Token = rawToken,
                NewPassword = "new-secure-password-456",
                ConfirmPassword = "new-secure-password-456"
            },
            resetValidator,
            resetService,
            CancellationToken.None);
        Assert.IsType<OkObjectResult>(resetRes);

        // Old password fails, new password succeeds
        var oldLogin = await authService.LoginAsync(new LoginRequest
        {
            Email = "nimali@example.com",
            Password = "old-password-123"
        });
        Assert.False(oldLogin.Succeeded);

        var newLogin = await authService.LoginAsync(new LoginRequest
        {
            Email = "nimali@example.com",
            Password = "new-secure-password-456"
        });
        Assert.True(newLogin.Succeeded);

        // Second use of the same token is rejected
        var secondUse = await controller.ResetPassword(
            new ResetPasswordRequest
            {
                Token = rawToken,
                NewPassword = "another-password-789",
                ConfirmPassword = "another-password-789"
            },
            resetValidator,
            resetService,
            CancellationToken.None);
        Assert.IsType<BadRequestObjectResult>(secondUse);
    }

    [Fact]
    public async Task ResetPassword_RejectsExpiredToken_AndShortPasswords()
    {
        await using var db = CreateDbContext();
        var user = await SeedUserAsync(db, email: "nimali@example.com", isActive: true);

        var rawToken = PasswordResetService.GenerateSecureToken();
        db.PasswordResetTokens.Add(new PasswordResetToken
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            TokenHash = PasswordResetService.HashToken(rawToken),
            CreatedAtUtc = DateTime.UtcNow.AddMinutes(-31),
            ExpiresAtUtc = DateTime.UtcNow.AddMinutes(-1)
        });
        await db.SaveChangesAsync();

        var emailService = new RecordingEmailService();
        var resetService = CreateResetService(db, emailService);
        var controller = new AuthController(CreateAuthService(db));
        var validator = new ResetPasswordRequestValidator();

        var shortPasswordRes = await controller.ResetPassword(
            new ResetPasswordRequest { Token = rawToken, NewPassword = "short" },
            validator,
            resetService,
            CancellationToken.None);
        Assert.IsType<BadRequestObjectResult>(shortPasswordRes);

        var expiredRes = await controller.ResetPassword(
            new ResetPasswordRequest { Token = rawToken, NewPassword = "valid-password-123" },
            validator,
            resetService,
            CancellationToken.None);
        Assert.IsType<BadRequestObjectResult>(expiredRes);
    }

    // ── Admin Triggered Password Reset ────────────────────────────────────────

    [Fact]
    public async Task AdminResetPassword_SendsEmailForActiveUser_AndRejectsDeactivatedOrMissingUsers()
    {
        await using var db = CreateDbContext();
        var activeUser = await SeedUserAsync(db, email: "staff@example.com", isActive: true, role: AppRoles.Reviewer);
        var inactiveUser = await SeedUserAsync(db, email: "deactivated@example.com", isActive: false, role: AppRoles.Reviewer);

        var emailService = new RecordingEmailService();
        var resetService = CreateResetService(db, emailService);
        var usersController = new UsersController(db)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity(
                    [
                        new Claim("userId", Guid.NewGuid().ToString()),
                        new Claim(ClaimTypes.Email, "admin@example.com"),
                        new Claim(ClaimTypes.Role, AppRoles.Administrator)
                    ], "Test"))
                }
            }
        };

        var notFoundRes = await usersController.SendPasswordReset(Guid.NewGuid(), resetService, CancellationToken.None);
        Assert.IsType<NotFoundObjectResult>(notFoundRes);

        var deactivatedRes = await usersController.SendPasswordReset(inactiveUser.Id, resetService, CancellationToken.None);
        Assert.IsType<BadRequestObjectResult>(deactivatedRes);
        Assert.Empty(emailService.SentMessages);

        var okRes = await usersController.SendPasswordReset(activeUser.Id, resetService, CancellationToken.None);
        Assert.IsType<OkObjectResult>(okRes);
        Assert.Single(emailService.SentMessages);
        Assert.Equal("staff@example.com", emailService.SentMessages[0].ToEmail);

        var token = await db.PasswordResetTokens.SingleAsync(t => t.UserId == activeUser.Id);
        Assert.True(token.RequestedByAdmin);
        Assert.Contains(db.AuditLogs, a => a.Action == "ADMIN_PASSWORD_RESET_SENT" && a.TargetId == activeUser.Id.ToString());
    }

    private sealed class RecordingEmailService : IEmailService
    {
        public List<EmailMessage> SentMessages { get; } = [];

        public Task SendEmailAsync(EmailMessage message, CancellationToken cancellationToken = default)
        {
            SentMessages.Add(message);
            return Task.CompletedTask;
        }
    }

    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        private readonly HttpResponseMessage _response;
        public List<HttpRequestMessage> Requests { get; } = [];
        public List<string> RequestBodies { get; } = [];

        public StubHttpMessageHandler(HttpResponseMessage response)
        {
            _response = response;
        }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Requests.Add(request);
            RequestBodies.Add(request.Content != null
                ? await request.Content.ReadAsStringAsync(cancellationToken)
                : string.Empty);
            return _response;
        }
    }
}
