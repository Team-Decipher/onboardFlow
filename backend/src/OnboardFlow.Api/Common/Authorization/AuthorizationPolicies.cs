using Microsoft.AspNetCore.Authorization;

namespace OnboardFlow.Api.Common.Authorization;

public static class AuthorizationPolicies
{
    public const string RequireAdmin = "RequireAdmin";

    public static void Configure(AuthorizationOptions options)
    {
        options.AddPolicy(RequireAdmin, policy =>
            policy.RequireRole(AppRoles.Administrator));
    }
}
