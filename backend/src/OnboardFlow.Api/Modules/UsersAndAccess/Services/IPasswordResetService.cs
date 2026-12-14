namespace OnboardFlow.Api.Modules.UsersAndAccess.Services;

public interface IPasswordResetService
{
    Task RequestPasswordResetAsync(string email, CancellationToken cancellationToken = default);
    Task<PasswordResetValidationResult> ValidateTokenAsync(string token, CancellationToken cancellationToken = default);
    Task<PasswordResetResult> ResetPasswordAsync(string token, string newPassword, CancellationToken cancellationToken = default);
    Task<AdminPasswordResetResult> SendAdminPasswordResetAsync(
        Guid userId,
        string? adminId,
        string? adminEmail,
        string? adminRole,
        CancellationToken cancellationToken = default);
}

public sealed record PasswordResetValidationResult(bool IsValid, string? ErrorMessage = null);

public sealed record PasswordResetResult(bool Succeeded, string? ErrorMessage = null)
{
    public static PasswordResetResult Ok() => new(true);
    public static PasswordResetResult Fail(string message) => new(false, message);
}

public enum AdminResetFailureReason
{
    None,
    UserNotFound,
    UserDeactivated,
    EmailDeliveryFailed
}

public sealed record AdminPasswordResetResult(
    bool Succeeded,
    AdminResetFailureReason FailureReason = AdminResetFailureReason.None,
    string? ErrorMessage = null)
{
    public static AdminPasswordResetResult Ok() => new(true);
    public static AdminPasswordResetResult NotFound(string message) =>
        new(false, AdminResetFailureReason.UserNotFound, message);
    public static AdminPasswordResetResult Deactivated(string message) =>
        new(false, AdminResetFailureReason.UserDeactivated, message);
    public static AdminPasswordResetResult DeliveryFailed(string message) =>
        new(false, AdminResetFailureReason.EmailDeliveryFailed, message);
}
