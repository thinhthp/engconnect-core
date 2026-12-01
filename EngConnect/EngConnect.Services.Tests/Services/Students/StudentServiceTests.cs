using EngConnect.Entities.Entities;
using EngConnect.Services.Services.Students;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace EngConnect.Services.Tests.Services.Students;

public class StudentServiceTests
{
    [Fact]
    public async Task GetStudentsAsync_FiltersUnconfirmedUsersAndMapsConfirmedUsers()
    {
        var userManager = CreateUserManager();
        userManager.GetUsersInRoleAsync("Student").Returns(new List<ApplicationUser>
        {
            new() { Id = "confirmed", UserName = "Student", Email = "student@example.com", EmailConfirmed = true },
            new() { Id = "unconfirmed", EmailConfirmed = false }
        });
        var sut = new StudentService(userManager);

        var result = await sut.GetStudentsAsync(pageNumber: 1, pageSize: 10);

        Assert.Equal(1, result.TotalCount);
        Assert.Equal("confirmed", Assert.Single(result.Items).Id);
    }

    [Fact]
    public async Task GetStudentsAsync_NormalizesInvalidPagingValues()
    {
        var userManager = CreateUserManager();
        userManager.GetUsersInRoleAsync("Student").Returns(new List<ApplicationUser>());
        var sut = new StudentService(userManager);

        var result = await sut.GetStudentsAsync(pageNumber: 0, pageSize: 0);

        Assert.Equal(1, result.PageNumber);
        Assert.Equal(10, result.PageSize);
    }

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
