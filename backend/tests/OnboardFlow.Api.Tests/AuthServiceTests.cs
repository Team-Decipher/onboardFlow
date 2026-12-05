using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OnboardFlow.Api.Common.Authorization;
using OnboardFlow.Api.Controllers;
using OnboardFlow.Api.Data;
using OnboardFlow.Api.Models;
using OnboardFlow.Api.Modules.UsersAndAccess.Domain;
using OnboardFlow.Api.Modules.UsersAndAccess.Services;
using ClientOrganisation = OnboardFlow.Api.Modules.UsersAndAccess.Domain.ClientOrganisation;
using Xunit;

namespace OnboardFlow.Api.Tests;

public class AuthServiceTests
{
    private const string CorrectPassword = "correct-client-password";
    private const string SignInError = "Unable to sign in. Check your email and password, then try again.";

    private static AppDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new AppDbContext(options);
    }

    private static AuthService CreateAuthService(AppDbContext db)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:Key"] = "unit-test-secret-key-at-least-32-characters-long-123456",
                ["Jwt:Issuer"] = "OnboardFlowTest",
                ["Jwt:Audience"] = "OnboardFlowTestAudience"
            })
            .Build();

        return new AuthService(db, new TokenService(configuration), new Sha256PasswordHasher());
    }

    private static async Task<(User User, Guid? OrganisationId)> AddClientAsync(
        AppDbContext db,
        bool isActive = true,
        bool linkOrganisation = true)
    {
        ClientOrganisation? organisation = null;
        if (linkOrganisation)
        {
            var linkedOrganisation = new ClientOrganisation
            {
                Id = Guid.NewGuid(),
                Name = "Client Test Organisation"
            };
            organisation = linkedOrganisation;
            db.ClientOrganisations.Add(linkedOrganisation);
        }

        var user = new User
        {
            Id = Guid.NewGuid(),
            Email = "client@example.com",
            PasswordHash = DbSeeder.HashPassword(CorrectPassword),
            FullName = "Client User",
            Role = AppRoles.Client,
            ClientOrganisationId = organisation?.Id,
            ClientOrganisation = organisation,
            IsActive = isActive
        };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return (user, organisation?.Id);
    }

    [Fact]
    public async Task ClientLogin_Returns200AndIssuesClientIdentityClaims()
    {
        using var db = CreateDbContext();
        var (user, organisationId) = await AddClientAsync(db);
        var controller = new AuthController(CreateAuthService(db));

        var action = await controller.Login(new LoginRequest
        {
            Email = user.Email,
            Password = CorrectPassword,
            Role = AppRoles.Client
        });

        var ok = Assert.IsType<OkObjectResult>(action.Result);
        Assert.Equal(200, ok.StatusCode);
        var response = Assert.IsType<LoginResponse>(ok.Value);
        Assert.Equal(AppRoles.Client, response.User.Role);
        Assert.Equal(organisationId, response.User.ClientOrganisationId);

        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(response.Token);
        Assert.Contains(jwt.Claims, claim =>
            claim.Type == JwtRegisteredClaimNames.Sub && claim.Value == user.Id.ToString());
        Assert.Contains(jwt.Claims, claim =>
            claim.Type == "userId" && claim.Value == user.Id.ToString());
        Assert.Contains(jwt.Claims, claim =>
            (claim.Type == "role" || claim.Type == ClaimTypes.Role) &&
            claim.Value == AppRoles.Client);
        Assert.Contains(jwt.Claims, claim =>
            claim.Type == "clientOrganisationId" &&
            claim.Value == organisationId.ToString());
    }

    [Fact]
    public async Task StaffLogin_ContinuesToReturnTheStoredStaffRole()
    {
        using var db = CreateDbContext();
        var staff = new User
        {
            Id = Guid.NewGuid(),
            Email = "manager@example.com",
            PasswordHash = DbSeeder.HashPassword(CorrectPassword),
            FullName = "Manager User",
            Role = AppRoles.OnboardingManager,
            IsActive = true
        };
        db.Users.Add(staff);
        await db.SaveChangesAsync();
        var service = CreateAuthService(db);

        var result = await service.LoginAsync(new LoginRequest
        {
            Email = staff.Email,
            Password = CorrectPassword,
            Role = AppRoles.OnboardingManager
        });

        Assert.True(result.Succeeded);
        Assert.Equal(AppRoles.OnboardingManager, result.User?.Role);
    }

    [Fact]
    public async Task InvalidEmail_ReturnsGenericSignInError()
    {
        using var db = CreateDbContext();
        var result = await CreateAuthService(db).LoginAsync(new LoginRequest
        {
            Email = "unknown@example.com",
            Password = CorrectPassword,
            Role = AppRoles.Client
        });

        Assert.False(result.Succeeded);
        Assert.Equal(SignInError, result.ErrorMessage);
    }

    [Fact]
    public async Task InvalidPassword_ReturnsGenericSignInError()
    {
        using var db = CreateDbContext();
        var (user, _) = await AddClientAsync(db);

        var result = await CreateAuthService(db).LoginAsync(new LoginRequest
        {
            Email = user.Email,
            Password = "incorrect-password",
            Role = AppRoles.Client
        });

        Assert.False(result.Succeeded);
        Assert.Equal(SignInError, result.ErrorMessage);
    }

    [Fact]
    public async Task InactiveClient_IsRejected()
    {
        using var db = CreateDbContext();
        var (user, _) = await AddClientAsync(db, isActive: false);

        var result = await CreateAuthService(db).LoginAsync(new LoginRequest
        {
            Email = user.Email,
            Password = CorrectPassword,
            Role = AppRoles.Client
        });

        Assert.False(result.Succeeded);
        Assert.Equal(SignInError, result.ErrorMessage);
    }

    [Fact]
    public async Task ClientWithoutOrganisation_IsRejected()
    {
        using var db = CreateDbContext();
        var (user, _) = await AddClientAsync(db, linkOrganisation: false);

        var result = await CreateAuthService(db).LoginAsync(new LoginRequest
        {
            Email = user.Email,
            Password = CorrectPassword,
            Role = AppRoles.Client
        });

        Assert.False(result.Succeeded);
        Assert.Equal(SignInError, result.ErrorMessage);
    }

    [Fact]
    public async Task RoleMismatch_IsRejected()
    {
        using var db = CreateDbContext();
        var (user, _) = await AddClientAsync(db);

        var result = await CreateAuthService(db).LoginAsync(new LoginRequest
        {
            Email = user.Email,
            Password = CorrectPassword,
            Role = AppRoles.Reviewer
        });

        Assert.False(result.Succeeded);
        Assert.Equal(SignInError, result.ErrorMessage);
    }

    [Fact]
    public void PasswordVerification_DoesNotAcceptTheDemoPasswordForAnUnrelatedHash()
    {
        var unrelatedHash = DbSeeder.HashPassword("different-password");

        Assert.True(DbSeeder.VerifyPassword("password123", DbSeeder.HashPassword("password123")));
        Assert.False(DbSeeder.VerifyPassword("password123", unrelatedHash));
    }

    [Fact]
    public async Task ClientPrincipal_IsDeniedByAdministratorEndpointPolicy()
    {
        var authorizeAttribute = typeof(UsersController)
            .GetCustomAttributes(typeof(AuthorizeAttribute), inherit: true)
            .OfType<AuthorizeAttribute>()
            .First();
        var requiredRoles = authorizeAttribute.Roles!.Split(',');
        var policy = new AuthorizationPolicyBuilder().RequireRole(requiredRoles).Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAuthorization();
        using var provider = services.BuildServiceProvider();
        var authorization = provider.GetRequiredService<IAuthorizationService>();

        var clientPrincipal = new ClaimsPrincipal(new ClaimsIdentity(
            new[] { new Claim(ClaimTypes.Role, AppRoles.Client) },
            authenticationType: "Bearer"));
        var administratorPrincipal = new ClaimsPrincipal(new ClaimsIdentity(
            new[] { new Claim(ClaimTypes.Role, AppRoles.Administrator) },
            authenticationType: "Bearer"));

        Assert.False((await authorization.AuthorizeAsync(clientPrincipal, policy)).Succeeded);
        Assert.True((await authorization.AuthorizeAsync(administratorPrincipal, policy)).Succeeded);
    }
}
