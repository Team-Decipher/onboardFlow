using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using OnboardFlow.Api.Common.Email;
using OnboardFlow.Api.Data;
using OnboardFlow.Api.Modules.UsersAndAccess.Domain;

namespace OnboardFlow.Api.Modules.UsersAndAccess.Services;

public sealed class PasswordResetService : IPasswordResetService
{
    public static readonly TimeSpan TokenLifetime = TimeSpan.FromMinutes(30);
    private const string InvalidOrExpiredMessage =
        "This password reset link is invalid or has expired. Please request a new one.";

    private readonly AppDbContext _db;
    private readonly IPasswordHasher _passwordHasher;
    private readonly IEmailService _emailService;
    private readonly IConfiguration _configuration;
    private readonly ILogger<PasswordResetService> _logger;

    public PasswordResetService(
        AppDbContext db,
        IPasswordHasher passwordHasher,
        IEmailService emailService,
        IConfiguration configuration,
        ILogger<PasswordResetService> logger)
    {
        _db = db;
        _passwordHasher = passwordHasher;
        _emailService = emailService;
        _configuration = configuration;
        _logger = logger;
    }

    public async Task RequestPasswordResetAsync(string email, CancellationToken cancellationToken = default)
    {
        var normalizedEmail = email.Trim().ToLowerInvariant();
        var user = await _db.Users
            .FirstOrDefaultAsync(u => u.Email.ToLower() == normalizedEmail, cancellationToken);

        if (user == null || !user.IsActive)
        {
            _logger.LogInformation(
                "Password reset requested for non-existent or inactive account; skipping email dispatch.");
            return;
        }

        try
        {
            await IssueAndSendResetTokenAsync(
                user,
                requestedByAdmin: false,
                adminId: null,
                actorId: user.Id.ToString(),
                actorEmail: user.Email,
                actorRole: user.Role,
                auditAction: "PASSWORD_RESET_REQUESTED",
                auditDetails: $"Password reset link requested for '{user.Email}'.",
                cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Never expose email delivery failures as a 500 oracle on the anonymous forgot-password endpoint.
            _logger.LogError(ex, "Password reset email dispatch failed for user {UserId}.", user.Id);
        }
    }

    public async Task<PasswordResetValidationResult> ValidateTokenAsync(
        string token,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return new PasswordResetValidationResult(false, InvalidOrExpiredMessage);
        }

        var tokenHash = HashToken(token.Trim());
        var now = DateTime.UtcNow;

        var resetToken = await _db.PasswordResetTokens
            .Include(t => t.User)
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.TokenHash == tokenHash, cancellationToken);

        if (resetToken == null ||
            resetToken.UsedAtUtc != null ||
            resetToken.ExpiresAtUtc <= now ||
            resetToken.User == null ||
            !resetToken.User.IsActive)
        {
            return new PasswordResetValidationResult(false, InvalidOrExpiredMessage);
        }

        return new PasswordResetValidationResult(true);
    }

    public async Task<PasswordResetResult> ResetPasswordAsync(
        string token,
        string newPassword,
        CancellationToken cancellationToken = default)
    {
        var tokenHash = HashToken(token.Trim());
        var now = DateTime.UtcNow;

        var resetToken = await _db.PasswordResetTokens
            .Include(t => t.User)
            .FirstOrDefaultAsync(t => t.TokenHash == tokenHash, cancellationToken);

        if (resetToken == null || resetToken.User == null)
        {
            // Log unmatched tokens via ILogger instead of writing to AuditLogs to prevent table flooding.
            _logger.LogWarning("Password reset attempt rejected: unknown token.");
            return PasswordResetResult.Fail(InvalidOrExpiredMessage);
        }

        if (resetToken.UsedAtUtc != null ||
            resetToken.ExpiresAtUtc <= now ||
            !resetToken.User.IsActive)
        {
            _db.AuditLogs.Add(new AuditEntry
            {
                Action = "PASSWORD_RESET_FAILED",
                ActorId = resetToken.UserId.ToString(),
                ActorEmail = resetToken.User.Email,
                ActorRole = resetToken.User.Role,
                TargetEntity = "User",
                TargetId = resetToken.UserId.ToString(),
                Details = "Password reset attempt failed due to expired, used, or inactive-user token.",
                TimestampUtc = now
            });
            await _db.SaveChangesAsync(cancellationToken);

            return PasswordResetResult.Fail(InvalidOrExpiredMessage);
        }

        var newPasswordHash = _passwordHasher.Hash(newPassword);
        var newSecurityStamp = Guid.NewGuid().ToString("N");
        var user = resetToken.User;

        if (_db.Database.IsRelational())
        {
            await using var tx = await _db.Database.BeginTransactionAsync(cancellationToken);

            // Atomically claim the single-use token so concurrent requests cannot both succeed.
            var claimedRows = await _db.PasswordResetTokens
                .Where(t => t.Id == resetToken.Id && t.UsedAtUtc == null && t.ExpiresAtUtc > now)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.UsedAtUtc, now), cancellationToken);

            if (claimedRows != 1)
            {
                await tx.RollbackAsync(cancellationToken);
                return PasswordResetResult.Fail(InvalidOrExpiredMessage);
            }

            // Invalidate any other unused tokens for the same user in the same transaction.
            await _db.PasswordResetTokens
                .Where(t => t.UserId == user.Id && t.UsedAtUtc == null)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.UsedAtUtc, now), cancellationToken);

            var updatedUsers = await _db.Users
                .Where(u => u.Id == user.Id && u.IsActive)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(u => u.PasswordHash, newPasswordHash)
                    .SetProperty(u => u.UpdatedAtUtc, now)
                    .SetProperty(u => u.PasswordChangedAtUtc, now)
                    .SetProperty(u => u.SecurityStamp, newSecurityStamp),
                    cancellationToken);

            if (updatedUsers != 1)
            {
                await tx.RollbackAsync(cancellationToken);
                return PasswordResetResult.Fail(InvalidOrExpiredMessage);
            }

            _db.AuditLogs.Add(new AuditEntry
            {
                Action = "PASSWORD_RESET_COMPLETED",
                ActorId = user.Id.ToString(),
                ActorEmail = user.Email,
                ActorRole = user.Role,
                TargetEntity = "User",
                TargetId = user.Id.ToString(),
                Details = $"Password reset completed for '{user.Email}'.",
                TimestampUtc = now
            });

            await _db.SaveChangesAsync(cancellationToken);
            await tx.CommitAsync(cancellationToken);
        }
        else
        {
            user.PasswordHash = newPasswordHash;
            user.UpdatedAtUtc = now;
            user.PasswordChangedAtUtc = now;
            user.SecurityStamp = newSecurityStamp;
            resetToken.UsedAtUtc = now;

            var otherUnused = await _db.PasswordResetTokens
                .Where(t => t.UserId == user.Id && t.Id != resetToken.Id && t.UsedAtUtc == null)
                .ToListAsync(cancellationToken);

            foreach (var other in otherUnused)
            {
                other.UsedAtUtc = now;
            }

            _db.AuditLogs.Add(new AuditEntry
            {
                Action = "PASSWORD_RESET_COMPLETED",
                ActorId = user.Id.ToString(),
                ActorEmail = user.Email,
                ActorRole = user.Role,
                TargetEntity = "User",
                TargetId = user.Id.ToString(),
                Details = $"Password reset completed for '{user.Email}'.",
                TimestampUtc = now
            });

            await _db.SaveChangesAsync(cancellationToken);
        }

        _logger.LogInformation("Password reset completed for user {UserId}.", user.Id);
        return PasswordResetResult.Ok();
    }

    public async Task<AdminPasswordResetResult> SendAdminPasswordResetAsync(
        Guid userId,
        string? adminId,
        string? adminEmail,
        string? adminRole,
        CancellationToken cancellationToken = default)
    {
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);
        if (user == null)
        {
            return AdminPasswordResetResult.NotFound($"User with ID '{userId}' was not found.");
        }

        if (!user.IsActive)
        {
            return AdminPasswordResetResult.Deactivated(
                "Cannot send password reset instructions to a deactivated user account.");
        }

        try
        {
            await IssueAndSendResetTokenAsync(
                user,
                requestedByAdmin: true,
                adminId: adminId,
                actorId: adminId,
                actorEmail: adminEmail,
                actorRole: adminRole,
                auditAction: "ADMIN_PASSWORD_RESET_SENT",
                auditDetails: $"Administrator triggered password reset email for '{user.Email}'.",
                cancellationToken);

            return AdminPasswordResetResult.Ok();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Admin-triggered password reset email failed for user {UserId}.", user.Id);
            return AdminPasswordResetResult.DeliveryFailed(
                "Email delivery service is unavailable. Password reset instructions could not be sent.");
        }
    }

    private async Task IssueAndSendResetTokenAsync(
        User user,
        bool requestedByAdmin,
        string? adminId,
        string? actorId,
        string? actorEmail,
        string? actorRole,
        string auditAction,
        string auditDetails,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var rawToken = GenerateSecureToken();
        var tokenHash = HashToken(rawToken);

        var tokenEntity = new PasswordResetToken
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            TokenHash = tokenHash,
            CreatedAtUtc = now,
            ExpiresAtUtc = now.Add(TokenLifetime),
            RequestedByAdmin = requestedByAdmin,
            RequestedByAdminId = adminId
        };

        var auditEntity = new AuditEntry
        {
            Action = auditAction,
            ActorId = actorId,
            ActorEmail = actorEmail,
            ActorRole = actorRole,
            TargetEntity = "User",
            TargetId = user.Id.ToString(),
            Details = auditDetails,
            TimestampUtc = now
        };

        if (_db.Database.IsRelational())
        {
            await using var tx = await _db.Database.BeginTransactionAsync(cancellationToken);

            await _db.PasswordResetTokens
                .Where(t => t.UserId == user.Id && t.UsedAtUtc == null)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.UsedAtUtc, now), cancellationToken);

            _db.PasswordResetTokens.Add(tokenEntity);
            _db.AuditLogs.Add(auditEntity);
            await _db.SaveChangesAsync(cancellationToken);

            try
            {
                var resetUrl = BuildResetUrl(rawToken);
                var emailMessage = BuildResetEmail(user, resetUrl);
                await _emailService.SendEmailAsync(emailMessage, cancellationToken);
            }
            catch
            {
                await tx.RollbackAsync(CancellationToken.None);
                throw;
            }

            await tx.CommitAsync(cancellationToken);
        }
        else
        {
            var priorTokens = await _db.PasswordResetTokens
                .Where(t => t.UserId == user.Id && t.UsedAtUtc == null)
                .ToListAsync(cancellationToken);

            var priorSnapshots = priorTokens.Select(t => (Token: t, t.UsedAtUtc)).ToList();
            foreach (var existing in priorTokens)
            {
                existing.UsedAtUtc = now;
            }

            _db.PasswordResetTokens.Add(tokenEntity);
            _db.AuditLogs.Add(auditEntity);
            await _db.SaveChangesAsync(cancellationToken);

            try
            {
                var resetUrl = BuildResetUrl(rawToken);
                var emailMessage = BuildResetEmail(user, resetUrl);
                await _emailService.SendEmailAsync(emailMessage, cancellationToken);
            }
            catch
            {
                // Roll back InMemory state so prior valid tokens remain intact when email dispatch fails.
                _db.PasswordResetTokens.Remove(tokenEntity);
                _db.AuditLogs.Remove(auditEntity);
                foreach (var snap in priorSnapshots)
                {
                    snap.Token.UsedAtUtc = snap.UsedAtUtc;
                }
                await _db.SaveChangesAsync(CancellationToken.None);
                throw;
            }
        }
    }

    private string BuildResetUrl(string rawToken)
    {
        var frontendBaseUrl = _configuration["App:FrontendUrl"]
            ?? _configuration.GetSection("Cors:AllowedOrigins").Get<string[]>()?.FirstOrDefault()
            ?? "http://localhost:3000";

        return $"{frontendBaseUrl.TrimEnd('/')}/reset-password?token={Uri.EscapeDataString(rawToken)}";
    }

    private static EmailMessage BuildResetEmail(User user, string resetUrl)
    {
        var encodedName = WebUtility.HtmlEncode(user.FullName);
        var encodedUrl = WebUtility.HtmlEncode(resetUrl);

        var htmlContent = $"""
            <div style="font-family: -apple-system, BlinkMacSystemFont, 'Segoe UI', Roboto, sans-serif; max-width: 560px; margin: 0 auto; color: #0f172a; line-height: 1.6;">
              <div style="background-color: #0F292E; padding: 24px 28px; border-radius: 12px 12px 0 0;">
                <span style="color: #ffffff; font-size: 18px; font-weight: 700;">OnboardFlow</span>
              </div>
              <div style="border: 1px solid #e2e8f0; border-top: none; padding: 28px; border-radius: 0 0 12px 12px; background-color: #ffffff;">
                <h2 style="margin: 0 0 12px; font-size: 20px; color: #0f172a;">Reset your password</h2>
                <p style="margin: 0 0 16px; font-size: 14px; color: #475569;">
                  Hi {encodedName},
                </p>
                <p style="margin: 0 0 24px; font-size: 14px; color: #475569;">
                  We received a request to reset the password for your OnboardFlow account. Click the button below to choose a new password. This link will expire in 30 minutes and can only be used once.
                </p>
                <p style="margin: 0 0 24px;">
                  <a href="{encodedUrl}" style="display: inline-block; background-color: #0D7A78; color: #ffffff; text-decoration: none; font-weight: 600; font-size: 14px; padding: 12px 24px; border-radius: 8px;">
                    Reset password
                  </a>
                </p>
                <p style="margin: 0; font-size: 12px; color: #64748b;">
                  If you did not request a password reset, you can safely ignore this email.
                </p>
              </div>
            </div>
            """;

        var textContent = $"""
            Reset your OnboardFlow password

            Hi {user.FullName},

            We received a request to reset the password for your OnboardFlow account.
            Open the link below to choose a new password (valid for 30 minutes, single use):

            {resetUrl}

            If you did not request a password reset, you can safely ignore this email.
            """;

        return new EmailMessage(
            ToEmail: user.Email,
            ToName: user.FullName,
            Subject: "Reset your OnboardFlow password",
            HtmlContent: htmlContent,
            TextContent: textContent);
    }

    public static string GenerateSecureToken()
    {
        var bytes = RandomNumberGenerator.GetBytes(32);
        return Convert.ToBase64String(bytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }

    public static string HashToken(string rawToken)
    {
        var hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes(rawToken));
        return Convert.ToHexString(hashBytes).ToLowerInvariant();
    }
}
