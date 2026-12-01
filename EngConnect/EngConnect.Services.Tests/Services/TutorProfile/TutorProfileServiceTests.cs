using EngConnect.Entities.Entities;
using EngConnect.Repositories.Common;
using EngConnect.Repositories.Repositories.TutorProfile;
using EngConnect.Services.Caching.TutorProfile;
using EngConnect.Services.DTOs.TutorProfile;
using EngConnect.Services.Services.TutorProfile;
using EngConnect.Services.Services.TutorProfile.Filters;
using EngConnect.Services.Services.UserContext;
using NSubstitute;

namespace EngConnect.Services.Tests.Services.TutorProfile;

public class TutorProfileServiceTests
{
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly ITutorProfileRepository _profiles = Substitute.For<ITutorProfileRepository>();
    private readonly IUserContextService _user = Substitute.For<IUserContextService>();
    private readonly ITutorProfileCache _cache = Substitute.For<ITutorProfileCache>();
    private readonly TutorProfileService _sut;

    public TutorProfileServiceTests()
    {
        _unitOfWork.SaveChangesAsync().Returns(Task.FromResult(1));
        _sut = new TutorProfileService(_unitOfWork, _profiles, _user, _cache);
    }

    [Fact]
    public async Task GetCurrentAsync_ReturnsNullWithoutCurrentUser()
    {
        _user.GetCurrentUserId().Returns((string?)null);

        Assert.Null(await _sut.GetCurrentAsync());
        await _cache.DidNotReceiveWithAnyArgs().GetAsync(default!);
    }

    [Fact]
    public async Task GetCurrentAsync_ReturnsCachedProfileWithoutDatabaseLookup()
    {
        var cached = new TutorProfileDTO { TutorId = "tutor" };
        _user.GetCurrentUserId().Returns("tutor");
        _cache.GetAsync("tutor", Arg.Any<CancellationToken>()).Returns(Task.FromResult<TutorProfileDTO?>(cached));

        Assert.Same(cached, await _sut.GetCurrentAsync());
        await _profiles.DidNotReceiveWithAnyArgs().GetByTutorIdAsync(default!, default);
    }

    [Fact]
    public async Task GetCurrentAsync_LoadsAndCachesDatabaseProfile()
    {
        _user.GetCurrentUserId().Returns("tutor");
        _cache.GetAsync("tutor", Arg.Any<CancellationToken>()).Returns(Task.FromResult<TutorProfileDTO?>(null));
        _profiles.GetByTutorIdAsync("tutor", Arg.Any<CancellationToken>()).Returns(Task.FromResult<EngConnect.Entities.Entities.TutorProfile?>(new EngConnect.Entities.Entities.TutorProfile { TutorId = "tutor", Nickname = "Name" }));

        var result = await _sut.GetCurrentAsync();

        Assert.Equal("Name", result!.Nickname);
        await _cache.Received(1).SetAsync(result, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task CreateForCurrentUserAsync_RejectsExistingProfile()
    {
        _user.GetCurrentUserId().Returns("tutor");
        _profiles.ExistsAsync("tutor", Arg.Any<CancellationToken>()).Returns(Task.FromResult(true));

        await Assert.ThrowsAsync<InvalidOperationException>(() => _sut.CreateForCurrentUserAsync(new CreateTutorProfileRequest()));
        await _profiles.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
    }

    [Fact]
    public async Task CreateForCurrentUserAsync_CreatesAndCachesProfile()
    {
        _user.GetCurrentUserId().Returns("tutor");
        _profiles.ExistsAsync("tutor", Arg.Any<CancellationToken>()).Returns(Task.FromResult(false));
        _profiles.AddAsync(Arg.Any<EngConnect.Entities.Entities.TutorProfile>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult(call.Arg<EngConnect.Entities.Entities.TutorProfile>()));

        var result = await _sut.CreateForCurrentUserAsync(new CreateTutorProfileRequest { Nickname = "Tutor name" });

        Assert.Equal("tutor", result.TutorId);
        Assert.False(result.Approved);
        await _unitOfWork.Received(1).SaveChangesAsync();
        await _cache.Received(1).SetAsync(result, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task UpdateForCurrentUserAsync_UpdatesProvidedFieldsAndCache()
    {
        _user.GetCurrentUserId().Returns("tutor");
        var profile = new EngConnect.Entities.Entities.TutorProfile { TutorId = "tutor", Nickname = "Old" };
        _profiles.GetByTutorIdAsync("tutor", Arg.Any<CancellationToken>()).Returns(Task.FromResult<EngConnect.Entities.Entities.TutorProfile?>(profile));

        var result = await _sut.UpdateForCurrentUserAsync(new UpdateTutorProfileRequest { Nickname = "New" });

        Assert.Equal("New", profile.Nickname);
        Assert.Equal("New", result.Nickname);
        await _profiles.Received(1).UpdateAsync(profile, Arg.Any<CancellationToken>());
        await _unitOfWork.Received(1).SaveChangesAsync();
        await _cache.Received(1).SetAsync(result, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task GetForAdminAsync_MapsRepositoryPage()
    {
        _profiles.QueryAsync(Arg.Any<EngConnect.Repositories.Repositories.TutorProfile.Filters.TutorProfileQueryParameters>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((new List<EngConnect.Entities.Entities.TutorProfile>
            {
                new() { TutorId = "tutor", Nickname = "Tutor name" }
            }, 1)));

        var result = await _sut.GetForAdminAsync(new TutorProfileSearchFilter());

        Assert.Equal(1, result.TotalCount);
        Assert.Equal("Tutor name", Assert.Single(result.Items).Nickname);
    }

    [Fact]
    public async Task GetCurrentAsync_ReturnsNullWhenDatabaseProfileIsMissing()
    {
        _user.GetCurrentUserId().Returns("tutor");
        _cache.GetAsync("tutor", Arg.Any<CancellationToken>()).Returns(Task.FromResult<TutorProfileDTO?>(null));
        _profiles.GetByTutorIdAsync("tutor", Arg.Any<CancellationToken>()).Returns(Task.FromResult<EngConnect.Entities.Entities.TutorProfile?>(null));

        Assert.Null(await _sut.GetCurrentAsync());
        await _cache.DidNotReceive().SetAsync(Arg.Any<TutorProfileDTO>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task CreateAndUpdateForCurrentUserAsync_RejectUnauthenticatedUser()
    {
        _user.GetCurrentUserId().Returns((string?)null);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _sut.CreateForCurrentUserAsync(new CreateTutorProfileRequest()));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _sut.UpdateForCurrentUserAsync(new UpdateTutorProfileRequest()));
    }

    [Fact]
    public async Task UpdateForCurrentUserAsync_ThrowsWhenProfileIsMissing()
    {
        _user.GetCurrentUserId().Returns("tutor");
        _profiles.GetByTutorIdAsync("tutor", Arg.Any<CancellationToken>()).Returns(Task.FromResult<EngConnect.Entities.Entities.TutorProfile?>(null));

        await Assert.ThrowsAsync<KeyNotFoundException>(() => _sut.UpdateForCurrentUserAsync(new UpdateTutorProfileRequest()));
    }
}
