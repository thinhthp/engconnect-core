using EngConnect.Entities.Entities;
using EngConnect.Services.Services.UserContext;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;
using System.Security.Claims;

namespace EngConnect.Services.Tests.Services.UserContext;

public class UserContextServiceTests
{
    [Fact]
    public void IsAuthenticated_ReflectsHttpPrincipalIdentity()
    {
        var accessor = Substitute.For<IHttpContextAccessor>();
        var context = Substitute.For<HttpContext>();
        context.User.Returns(new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, "user-1") }, "test")));
        accessor.HttpContext.Returns(context);
        var sut = new UserContextService(accessor, CreateUserManager());

        Assert.True(sut.IsAuthenticated);
        Assert.Equal("user-1", sut.GetCurrentUserId());
    }

    [Fact]
    public async Task GetCurrentUserAsync_ReturnsNullWhenNoUserIdClaim()
    {
        var accessor = Substitute.For<IHttpContextAccessor>();
        var context = Substitute.For<HttpContext>();
        context.User.Returns(new ClaimsPrincipal(new ClaimsIdentity()));
        accessor.HttpContext.Returns(context);
        var userManager = CreateUserManager();
        var sut = new UserContextService(accessor, userManager);

        Assert.Null(await sut.GetCurrentUserAsync());
        await userManager.DidNotReceive().FindByIdAsync(Arg.Any<string>());
    }

    [Fact]
    public async Task GetCurrentUserRolesAsync_ReturnsEmptyForMissingUser()
    {
        var accessor = Substitute.For<IHttpContextAccessor>();
        var context = Substitute.For<HttpContext>();
        context.User.Returns(new ClaimsPrincipal(new ClaimsIdentity()));
        accessor.HttpContext.Returns(context);
        var sut = new UserContextService(accessor, CreateUserManager());

        Assert.Empty(await sut.GetCurrentUserRolesAsync());
    }

    [Fact]
    public async Task GetCurrentUserRolesAsync_ReturnsRolesForAuthenticatedUser()
    {
        var user = new ApplicationUser { Id = "user-1" };
        var userManager = CreateUserManager();
        userManager.FindByIdAsync("user-1").Returns(Task.FromResult<ApplicationUser?>(user));
        userManager.GetRolesAsync(user).Returns(Task.FromResult<IList<string>>(new List<string> { "Tutor" }));
        var context = Substitute.For<HttpContext>();
        context.User.Returns(new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, "user-1") }, "test")));
        var accessor = Substitute.For<IHttpContextAccessor>();
        accessor.HttpContext.Returns(context);
        var sut = new UserContextService(accessor, userManager);

        Assert.Equal("Tutor", Assert.Single(await sut.GetCurrentUserRolesAsync()));
    }

    [Fact]
    public void IsAuthenticated_ReturnsFalseWhenHttpContextIsNull()
    {
        var accessor = Substitute.For<IHttpContextAccessor>();
        accessor.HttpContext.Returns((HttpContext?)null);
        var sut = new UserContextService(accessor, CreateUserManager());

        Assert.False(sut.IsAuthenticated);
    }

    [Fact]
    public void GetCurrentUserId_ReturnsNullWhenHttpContextIsNull()
    {
        var accessor = Substitute.For<IHttpContextAccessor>();
        accessor.HttpContext.Returns((HttpContext?)null);
        var sut = new UserContextService(accessor, CreateUserManager());

        Assert.Null(sut.GetCurrentUserId());
    }

    private static UserManager<ApplicationUser> CreateUserManager()
    {
        return Substitute.For<UserManager<ApplicationUser>>(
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
}
