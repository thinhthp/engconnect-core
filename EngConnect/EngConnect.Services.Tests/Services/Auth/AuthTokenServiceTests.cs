using EngConnect.Entities.Entities;
using EngConnect.Repositories.Data;
using EngConnect.Services.Services.Auth;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;

namespace EngConnect.Services.Tests.Services.Auth;

public class AuthTokenServiceTests
{
    [Fact]
    public async Task GenerateToken_IncludesIdentityAndRoleClaims()
    {
        const string secret = "0123456789abcdef0123456789abcdef";
        var user = new ApplicationUser { Id = "user-7", UserName = "test-user" };
        var userManager = CreateUserManager();
        userManager.GetRolesAsync(user).Returns(Task.FromResult<IList<string>>(new List<string> { "Tutor" }));
        var configuration = Substitute.For<IConfiguration>();
        configuration["JwtSettings:Secret"].Returns(secret);
        using var context = CreateContext();
        var sut = new AuthTokenService(context, userManager, configuration);

        var (tokenText, jwtId, expires) = await sut.GenerateToken(user);
        var token = new JwtSecurityTokenHandler().ReadJwtToken(tokenText);

        Assert.Equal(jwtId, token.Id);
        Assert.Contains(token.Claims, claim => claim.Value == "user-7");
        Assert.Contains(token.Claims, claim => claim.Value == "Tutor");
        Assert.True(expires > DateTime.UtcNow);
    }

    [Fact]
    public async Task CreateRefreshTokenAsync_PersistsTokenForUser()
    {
        using var context = CreateContext();
        var sut = new AuthTokenService(context, CreateUserManager(), Substitute.For<IConfiguration>());
        var user = new ApplicationUser { Id = "user-9" };

        var token = await sut.CreateRefreshTokenAsync(user, "jwt-id", DateTime.UtcNow.AddHours(1));

        var saved = await context.RefreshTokens.SingleAsync();
        Assert.Equal(token, saved.Token);
        Assert.Equal("user-9", saved.UserId);
        Assert.Equal("jwt-id", saved.JwtId);
        Assert.False(saved.IsRevoked);
        Assert.False(saved.IsUsed);
    }

    [Fact]
    public async Task GetAndMarkRefreshTokenAsync_FindsAndMarksMatchingTokenUsed()
    {
        using var context = CreateContext();
        var token = new RefreshToken { UserId = "user-1", Token = "refresh", JwtId = "jwt", ExpiresAt = DateTime.UtcNow.AddDays(1) };
        context.RefreshTokens.Add(token);
        await context.SaveChangesAsync();
        var sut = new AuthTokenService(context, CreateUserManager(), Substitute.For<IConfiguration>());

        var found = await sut.GetRefreshTokenAsync("user-1", "refresh");
        await sut.MarkRefreshTokenUsedAsync(found!);

        Assert.True(token.IsUsed);
        Assert.Null(await sut.GetRefreshTokenAsync("user-2", "refresh"));
    }

    [Fact]
    public async Task RevokeAllUserRefreshTokensAsync_OnlyRevokesUnusedActiveTokensForThatUser()
    {
        using var context = CreateContext();
        var eligible = new RefreshToken { UserId = "user-1", Token = "eligible", JwtId = "jwt-1", ExpiresAt = DateTime.UtcNow.AddDays(1) };
        var alreadyUsed = new RefreshToken { UserId = "user-1", Token = "used", JwtId = "jwt-2", ExpiresAt = DateTime.UtcNow.AddDays(1), IsUsed = true };
        var otherUser = new RefreshToken { UserId = "user-2", Token = "other", JwtId = "jwt-3", ExpiresAt = DateTime.UtcNow.AddDays(1) };
        context.RefreshTokens.AddRange(eligible, alreadyUsed, otherUser);
        await context.SaveChangesAsync();
        var sut = new AuthTokenService(context, CreateUserManager(), Substitute.For<IConfiguration>());

        await sut.RevokeAllUserRefreshTokensAsync("user-1");

        Assert.True(eligible.IsRevoked);
        Assert.NotNull(eligible.RevokedAt);
        Assert.False(alreadyUsed.IsRevoked);
        Assert.False(otherUser.IsRevoked);
    }

    private static EngConnectContext CreateContext() => new(new DbContextOptionsBuilder<EngConnectContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString())
        .Options);

    private static UserManager<ApplicationUser> CreateUserManager() => Substitute.For<UserManager<ApplicationUser>>(
        Substitute.For<IUserStore<ApplicationUser>>(),
        Options.Create(new IdentityOptions()),
        Substitute.For<IPasswordHasher<ApplicationUser>>(),
        Array.Empty<IUserValidator<ApplicationUser>>(),
        Array.Empty<IPasswordValidator<ApplicationUser>>(),
        Substitute.For<ILookupNormalizer>(),
        new IdentityErrorDescriber(),
        Substitute.For<IServiceProvider>(),
        Substitute.For<ILogger<UserManager<ApplicationUser>>>());
}
