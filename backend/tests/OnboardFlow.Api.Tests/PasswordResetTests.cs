using System.IdentityModel.Tokens.Jwt;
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
using OnboardFlow.Api.Modules.UsersAndAccess.Authorization;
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

    private static PasswordResetService CreateResetService(AppDbContext db, IEmailService emailService) =>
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
            IsActive = isActive,
            SecurityStamp = Guid.NewGuid().ToString("N")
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
        var httpClient = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://api.brevo.com/v3/")
        };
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
    public async Task BrevoEmailService_Throws_WhenApiKeyIsMissing()
    {
        var handler = new StubHttpMessageHandler(new HttpResponseMessage(HttpStatusCode.OK));
        var httpClient = new HttpClient(handler);
        var options = Options.Create(new BrevoOptions { ApiKey = "" });

        var service = new BrevoEmailService(httpClient, options, NullLogger<BrevoEmailService>.Instance);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.SendEmailAsync(new EmailMessage("user@example.com", "User", "Subj", "<p>Hi</p>")));
        Assert.Empty(handler.Requests);
    }

    // ── Forgot Password anti-enumeration, rollback & token issuance ───────────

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

        Assert.Single(emailService.SentMessages);
        Assert.Equal("active@example.com", emailService.SentMessages[0].ToEmail);

        var tokens = await db.PasswordResetTokens.ToListAsync();
        Assert.Single(tokens);
        var rawToken = ExtractTokenFromEmail(emailService.SentMessages[0]);
        Assert.NotEqual(rawToken, tokens[0].TokenHash);
        Assert.Equal(PasswordResetService.HashToken(rawToken), tokens[0].TokenHash);
    }

    [Fact]
    public async Task ForgotPassword_ReturnsGenericOkAndPreservesPriorToken_WhenEmailDeliveryFails()
    {
        await using var db = CreateDbContext();
        var user = await SeedUserAsync(db, email: "nimali@example.com", isActive: true);

        var recordingEmail = new RecordingEmailService();
        var workingService = CreateResetService(db, recordingEmail);
        await workingService.RequestPasswordResetAsync("nimali@example.com");
        var firstRawToken = ExtractTokenFromEmail(recordingEmail.SentMessages[0]);

        var failingService = CreateResetService(db, new FailingEmailService());
        var controller = new AuthController(CreateAuthService(db));
        var validator = new ForgotPasswordRequestValidator();

        var res = await controller.ForgotPassword(
            new ForgotPasswordRequest { Email = "nimali@example.com" }, validator, failingService, CancellationToken.None);

        Assert.IsType<OkObjectResult>(res);

        // Prior valid token must still be unused and valid because the failed attempt rolled back.
        var validation = await workingService.ValidateTokenAsync(firstRawToken);
        Assert.True(validation.IsValid);
        Assert.Single(await db.PasswordResetTokens.Where(t => t.UserId == user.Id).ToListAsync());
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

    // ── Reset Password, single-use, expiration, audit flood & JWT revocation ─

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

        var validateOk = await controller.ValidateResetToken(
            new ValidateResetTokenRequest { Token = rawToken },
            new ValidateResetTokenRequestValidator(),
            resetService,
            CancellationToken.None);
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
    public async Task ResetPassword_RejectsExpiredToken_ShortPasswords_AndDoesNotFloodAuditLogsForUnknownTokens()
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

        var auditCountBeforeUnknown = await db.AuditLogs.CountAsync();
        var unknownRes = await controller.ResetPassword(
            new ResetPasswordRequest { Token = "completely-unknown-token", NewPassword = "valid-password-123" },
            validator,
            resetService,
            CancellationToken.None);
        Assert.IsType<BadRequestObjectResult>(unknownRes);
        Assert.Equal(auditCountBeforeUnknown, await db.AuditLogs.CountAsync());
    }

    [Fact]
    public async Task ResetPassword_InvalidatesExistingJwtSession_InActiveUserMiddleware()
    {
        await using var db = CreateDbContext();
        var user = await SeedUserAsync(db, email: "nimali@example.com", password: "old-password-123", isActive: true);

        var authService = CreateAuthService(db);
        var initialLogin = await authService.LoginAsync(new LoginRequest
        {
            Email = "nimali@example.com",
            Password = "old-password-123"
        });
        Assert.True(initialLogin.Succeeded);

        var emailService = new RecordingEmailService();
        var resetService = CreateResetService(db, emailService);
        await resetService.RequestPasswordResetAsync("nimali@example.com");
        var rawToken = ExtractTokenFromEmail(emailService.SentMessages[0]);

        var resetResult = await resetService.ResetPasswordAsync(rawToken, "new-password-456");
        Assert.True(resetResult.Succeeded);

        // Old JWT should be rejected by ActiveUserMiddleware (401)
        var oldClaims = new JwtSecurityTokenHandler().ReadJwtToken(initialLogin.Token).Claims;
        var oldContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(oldClaims, "Bearer")),
            Response = { Body = new MemoryStream() }
        };
        var nextCalledForOld = false;
        var middleware = new ActiveUserMiddleware(_ =>
        {
            nextCalledForOld = true;
            return Task.CompletedTask;
        });

        await middleware.InvokeAsync(oldContext, db);
        Assert.False(nextCalledForOld);
        Assert.Equal(StatusCodes.Status401Unauthorized, oldContext.Response.StatusCode);

        // New JWT after password reset should be accepted
        var newLogin = await authService.LoginAsync(new LoginRequest
        {
            Email = "nimali@example.com",
            Password = "new-password-456"
        });
        Assert.True(newLogin.Succeeded);

        var newClaims = new JwtSecurityTokenHandler().ReadJwtToken(newLogin.Token).Claims;
        var newContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(newClaims, "Bearer"))
        };
        var nextCalledForNew = false;
        var middlewareForNew = new ActiveUserMiddleware(_ =>
        {
            nextCalledForNew = true;
            return Task.CompletedTask;
        });

        await middlewareForNew.InvokeAsync(newContext, db);
        Assert.True(nextCalledForNew);
    }

    // ── Admin Triggered Password Reset ────────────────────────────────────────

    [Fact]
    public async Task AdminResetPassword_SendsEmailForActiveUser_RejectsDeactivated_AndReturns503OnEmailFailure()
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

        // When email delivery is unavailable, admin reset must fail explicitly with 503 and roll back token issuance.
        var failingResetService = CreateResetService(db, new FailingEmailService());
        var failedRes = await usersController.SendPasswordReset(activeUser.Id, failingResetService, CancellationToken.None);
        var serviceUnavailable = Assert.IsType<ObjectResult>(failedRes);
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, serviceUnavailable.StatusCode);
        Assert.Empty(await db.PasswordResetTokens.Where(t => t.UserId == activeUser.Id).ToListAsync());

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

    private sealed class FailingEmailService : IEmailService
    {
        public Task SendEmailAsync(EmailMessage message, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Simulated email delivery failure.");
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

[Collection("PostgreSqlSequentialApprovals")]
public sealed class PasswordResetPostgreSqlTests
{
    [Fact]
    public async Task ResetPassword_ConcurrentRequests_OnlyOneSucceedsOnPostgres()
    {
        var connStr = Environment.GetEnvironmentVariable("ConnectionStrings__Default");
        if (string.IsNullOrWhiteSpace(connStr))
        {
            // Skip gracefully when running outside Docker/CI without PostgreSQL configured.
            return;
        }

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(connStr)
            .Options;

        var userId = Guid.NewGuid();
        var uniqueEmail = $"concurrency-{userId:N}@example.com";

        await using (var setupDb = new AppDbContext(options))
        {
            await setupDb.Database.MigrateAsync();
            setupDb.Users.Add(new User
            {
                Id = userId,
                Email = uniqueEmail,
                FullName = "Concurrency Test User",
                Role = AppRoles.Reviewer,
                PasswordHash = new Sha256PasswordHasher().Hash("initial-password-123"),
                IsActive = true,
                SecurityStamp = Guid.NewGuid().ToString("N")
            });
            await setupDb.SaveChangesAsync();
        }

        try
        {
            var emailService = new RecordingEmailService();
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["App:FrontendUrl"] = "http://localhost:3000"
                })
                .Build();

            await using (var issueDb = new AppDbContext(options))
            {
                var issueService = new PasswordResetService(
                    issueDb,
                    new Sha256PasswordHasher(),
                    emailService,
                    config,
                    NullLogger<PasswordResetService>.Instance);
                await issueService.RequestPasswordResetAsync(uniqueEmail);
            }

            var message = Assert.Single(emailService.SentMessages);
            var marker = "/reset-password?token=";
            var start = message.TextContent!.IndexOf(marker, StringComparison.Ordinal);
            var urlPart = message.TextContent[(start + marker.Length)..];
            var end = urlPart.IndexOfAny(['\r', '\n', ' ']);
            var rawToken = HttpUtility.UrlDecode(end >= 0 ? urlPart[..end] : urlPart);

            await using var db1 = new AppDbContext(options);
            await using var db2 = new AppDbContext(options);
            var service1 = new PasswordResetService(
                db1, new Sha256PasswordHasher(), emailService, config, NullLogger<PasswordResetService>.Instance);
            var service2 = new PasswordResetService(
                db2, new Sha256PasswordHasher(), emailService, config, NullLogger<PasswordResetService>.Instance);

            var results = await Task.WhenAll(
                service1.ResetPasswordAsync(rawToken, "concurrent-password-1"),
                service2.ResetPasswordAsync(rawToken, "concurrent-password-2"));

            Assert.Equal(1, results.Count(r => r.Succeeded));
            Assert.Equal(1, results.Count(r => !r.Succeeded));
        }
        finally
        {
            await using var cleanupDb = new AppDbContext(options);
            await cleanupDb.PasswordResetTokens.Where(t => t.UserId == userId).ExecuteDeleteAsync();
            await cleanupDb.AuditLogs.Where(a => a.TargetId == userId.ToString()).ExecuteDeleteAsync();
            await cleanupDb.Users.Where(u => u.Id == userId).ExecuteDeleteAsync();
        }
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
}
