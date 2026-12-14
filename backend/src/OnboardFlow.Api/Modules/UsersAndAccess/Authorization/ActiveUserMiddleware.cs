using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using OnboardFlow.Api.Data;

namespace OnboardFlow.Api.Modules.UsersAndAccess.Authorization;

public class ActiveUserMiddleware
{
    private readonly RequestDelegate _next;

    public ActiveUserMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public async Task InvokeAsync(HttpContext context, AppDbContext dbContext)
    {
        if (context.User.Identity?.IsAuthenticated == true)
        {
            var userIdString = context.User.FindFirstValue("userId") 
                            ?? context.User.FindFirstValue(ClaimTypes.NameIdentifier);

            if (!Guid.TryParse(userIdString, out var userId))
            {
                await RejectAccountAsync(context);
                return;
            }

            var user = await dbContext.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId);
            if (user is null || !user.IsActive)
            {
                await RejectAccountAsync(context);
                return;
            }

            if (user.PasswordChangedAtUtc.HasValue)
            {
                var tokenStamp = context.User.FindFirstValue("securityStamp");
                if (!string.IsNullOrEmpty(user.SecurityStamp) &&
                    !string.Equals(tokenStamp, user.SecurityStamp, StringComparison.Ordinal))
                {
                    await RejectSessionInvalidatedAsync(context);
                    return;
                }

                if (string.IsNullOrEmpty(user.SecurityStamp))
                {
                    var iatClaim = context.User.FindFirstValue(JwtRegisteredClaimNames.Iat);
                    if (!long.TryParse(iatClaim, out var iatSeconds) ||
                        DateTimeOffset.FromUnixTimeSeconds(iatSeconds).UtcDateTime < user.PasswordChangedAtUtc.Value)
                    {
                        await RejectSessionInvalidatedAsync(context);
                        return;
                    }
                }
            }
        }

        await _next(context);
    }

    private static async Task RejectAccountAsync(HttpContext context)
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        context.Response.ContentType = "application/json";
        await context.Response.WriteAsJsonAsync(new
        {
            message = "Your account is no longer active. Please contact your administrator."
        });
    }

    private static async Task RejectSessionInvalidatedAsync(HttpContext context)
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        context.Response.ContentType = "application/json";
        await context.Response.WriteAsJsonAsync(new
        {
            message = "Your session has expired because your password was changed. Please sign in again."
        });
    }
}

