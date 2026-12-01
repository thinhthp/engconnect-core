using EngConnect.Entities.Entities;
using EngConnect.Repositories.Common;
using EngConnect.Repositories.Repositories.Courses;
using EngConnect.Repositories.Repositories.TutorProfile;
using EngConnect.Services.Services.Admin;
using EngConnect.Services.Services.UserContext;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace EngConnect.Services.Tests.Services.Admin;

public class AdminServiceTests
{
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly IUserContextService _user = Substitute.For<IUserContextService>();
    private readonly ICourseRepository _courses = Substitute.For<ICourseRepository>();
    private readonly ITutorProfileRepository _profiles = Substitute.For<ITutorProfileRepository>();
    private readonly UserManager<ApplicationUser> _userManager = CreateUserManager();
    private readonly AdminService _sut;

    public AdminServiceTests()
    {
        _unitOfWork.SaveChangesAsync().Returns(Task.FromResult(1));
        _user.GetCurrentUserAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<ApplicationUser?>(null));
        _sut = new AdminService(_unitOfWork, _user, _userManager, _courses, _profiles);
    }

    [Fact]
    public async Task ApproveCourseAsync_ThrowsWhenCourseIsMissing()
    {
        _courses.GetByIdAsync(5, Arg.Any<CancellationToken>()).Returns(Task.FromResult<Course?>(null));

        await Assert.ThrowsAsync<KeyNotFoundException>(() => _sut.ApproveCourseAsync(5));
    }

    [Fact]
    public async Task ApproveCourseAsync_IsNoOpForAlreadyApprovedCourse()
    {
        _courses.GetByIdAsync(5, Arg.Any<CancellationToken>()).Returns(Task.FromResult<Course?>(new Course { Status = "APPROVED" }));

        Assert.True(await _sut.ApproveCourseAsync(5));
        await _unitOfWork.DidNotReceive().SaveChangesAsync();
    }

    [Fact]
    public async Task RejectCourseAsync_UpdatesStatusAndNote()
    {
        var course = new Course { Status = "pending" };
        _courses.GetByIdAsync(5, Arg.Any<CancellationToken>()).Returns(Task.FromResult<Course?>(course));

        Assert.True(await _sut.RejectCourseAsync(5));

        Assert.Equal("rejected", course.Status);
        Assert.Contains("Rejected by admin", course.Note);
        await _unitOfWork.Received(1).SaveChangesAsync();
    }

    [Fact]
    public async Task ApproveTutorAsync_RejectsEmptyIdAndMissingTutor()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => _sut.ApproveTutorAsync(" "));
        _profiles.GetByTutorIdAsync("missing", Arg.Any<CancellationToken>()).Returns(Task.FromResult<EngConnect.Entities.Entities.TutorProfile?>(null));

        await Assert.ThrowsAsync<KeyNotFoundException>(() => _sut.ApproveTutorAsync("missing"));
    }

    [Fact]
    public async Task ApproveTutorAsync_ApprovesAndPersistsTutor()
    {
        var profile = new EngConnect.Entities.Entities.TutorProfile { TutorId = "tutor", Approved = false };
        _profiles.GetByTutorIdAsync("tutor", Arg.Any<CancellationToken>()).Returns(Task.FromResult<EngConnect.Entities.Entities.TutorProfile?>(profile));

        Assert.True(await _sut.ApproveTutorAsync("tutor"));

        Assert.True(profile.Approved);
        await _unitOfWork.Received(1).SaveChangesAsync();
    }

    [Fact]
    public async Task RejectTutorAsync_ResetsApprovalAndSetsRejectionNote()
    {
        var profile = new EngConnect.Entities.Entities.TutorProfile { TutorId = "tutor", Approved = true };
        _profiles.GetByTutorIdAsync("tutor", Arg.Any<CancellationToken>()).Returns(Task.FromResult<EngConnect.Entities.Entities.TutorProfile?>(profile));

        Assert.True(await _sut.RejectTutorAsync("tutor"));

        Assert.False(profile.Approved);
        Assert.Contains("Rejected by admin", profile.Note);
        await _unitOfWork.Received(1).SaveChangesAsync();
    }

    [Fact]
    public async Task BanUserAsync_DeactivatesAndUpdatesExistingUser()
    {
        var user = new ApplicationUser { Id = "user", IsActive = true };
        _userManager.FindByIdAsync("user").Returns(Task.FromResult<ApplicationUser?>(user));
        _userManager.UpdateAsync(user).Returns(IdentityResult.Success);

        Assert.True(await _sut.BanUserAsync("user"));

        Assert.False(user.IsActive);
        await _userManager.Received(1).UpdateAsync(user);
    }

    [Fact]
    public async Task UnbanUserAsync_ActivatesExistingUser()
    {
        var user = new ApplicationUser { Id = "user", IsActive = false };
        _userManager.FindByIdAsync("user").Returns(Task.FromResult<ApplicationUser?>(user));
        _userManager.UpdateAsync(user).Returns(IdentityResult.Success);

        Assert.True(await _sut.UnbanUserAsync("user"));

        Assert.True(user.IsActive);
        await _userManager.Received(1).UpdateAsync(user);
    }

    [Fact]
    public async Task ApproveCourseAsync_ReturnsFalseWhenSaveChangesAffectsNoRows()
    {
        _unitOfWork.SaveChangesAsync().Returns(Task.FromResult(0));
        _courses.GetByIdAsync(6, Arg.Any<CancellationToken>()).Returns(Task.FromResult<Course?>(new Course { Status = "pending" }));

        Assert.False(await _sut.ApproveCourseAsync(6));
    }

    [Fact]
    public async Task RejectTutorAsync_IsNoOpWhenTutorAlreadyHasRejectedState()
    {
        var profile = new EngConnect.Entities.Entities.TutorProfile
        {
            TutorId = "tutor",
            Approved = false,
            Note = "Rejected by admin, please check your mail for detail."
        };
        _profiles.GetByTutorIdAsync("tutor", Arg.Any<CancellationToken>()).Returns(Task.FromResult<EngConnect.Entities.Entities.TutorProfile?>(profile));

        Assert.True(await _sut.RejectTutorAsync("tutor"));
        await _unitOfWork.DidNotReceive().SaveChangesAsync();
    }

    [Fact]
    public async Task BanUserAsync_ThrowsWhenIdentityUpdateFails()
    {
        var user = new ApplicationUser { Id = "user", IsActive = true };
        _userManager.FindByIdAsync("user").Returns(Task.FromResult<ApplicationUser?>(user));
        _userManager.UpdateAsync(user).Returns(IdentityResult.Failed(new IdentityError { Description = "update failed" }));

        var exception = await Assert.ThrowsAsync<Exception>(() => _sut.BanUserAsync("user"));

        Assert.Contains("update failed", exception.Message);
    }

    [Fact]
    public async Task ApproveTutorAsync_IsNoOpForAlreadyApprovedProfile()
    {
        _profiles.GetByTutorIdAsync("tutor", Arg.Any<CancellationToken>()).Returns(Task.FromResult<EngConnect.Entities.Entities.TutorProfile?>(new EngConnect.Entities.Entities.TutorProfile { TutorId = "tutor", Approved = true }));

        Assert.True(await _sut.ApproveTutorAsync("tutor"));
        await _unitOfWork.DidNotReceive().SaveChangesAsync();
    }

    [Fact]
    public async Task BanAndUnbanUserAsync_AreNoOpsWhenAlreadyInRequestedState()
    {
        var activeUser = new ApplicationUser { Id = "active", IsActive = true };
        var bannedUser = new ApplicationUser { Id = "banned", IsActive = false };
        _userManager.FindByIdAsync("active").Returns(Task.FromResult<ApplicationUser?>(activeUser));
        _userManager.FindByIdAsync("banned").Returns(Task.FromResult<ApplicationUser?>(bannedUser));

        Assert.True(await _sut.UnbanUserAsync("active"));
        Assert.True(await _sut.BanUserAsync("banned"));
        await _userManager.DidNotReceive().UpdateAsync(activeUser);
        await _userManager.DidNotReceive().UpdateAsync(bannedUser);
    }

    [Fact]
    public async Task ApprovalAndRejectionMethods_RecordAdminAsUpdater()
    {
        var admin = new ApplicationUser { UserName = "admin" };
        _user.GetCurrentUserAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<ApplicationUser?>(admin));
        var courseToApprove = new Course { CourseId = 1, Status = "pending" };
        var courseToReject = new Course { CourseId = 2, Status = "pending" };
        var tutorToApprove = new EngConnect.Entities.Entities.TutorProfile { TutorId = "tutor-1" };
        var tutorToReject = new EngConnect.Entities.Entities.TutorProfile { TutorId = "tutor-2", Approved = true };
        _courses.GetByIdAsync(1, Arg.Any<CancellationToken>()).Returns(Task.FromResult<Course?>(courseToApprove));
        _courses.GetByIdAsync(2, Arg.Any<CancellationToken>()).Returns(Task.FromResult<Course?>(courseToReject));
        _profiles.GetByTutorIdAsync("tutor-1", Arg.Any<CancellationToken>()).Returns(Task.FromResult<EngConnect.Entities.Entities.TutorProfile?>(tutorToApprove));
        _profiles.GetByTutorIdAsync("tutor-2", Arg.Any<CancellationToken>()).Returns(Task.FromResult<EngConnect.Entities.Entities.TutorProfile?>(tutorToReject));

        await _sut.ApproveCourseAsync(1);
        await _sut.RejectCourseAsync(2);
        await _sut.ApproveTutorAsync("tutor-1");
        await _sut.RejectTutorAsync("tutor-2");

        Assert.Equal("admin", courseToApprove.UpdateBy);
        Assert.Equal("admin", courseToReject.UpdateBy);
        Assert.Equal("admin", tutorToApprove.UpdateBy);
        Assert.Equal("admin", tutorToReject.UpdateBy);
    }

    [Fact]
    public async Task BanAndUnbanUserAsync_RecordAdminAsUpdater()
    {
        _user.GetCurrentUserAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<ApplicationUser?>(new ApplicationUser { UserName = "admin" }));
        var activeUser = new ApplicationUser { Id = "ban", IsActive = true };
        var bannedUser = new ApplicationUser { Id = "unban", IsActive = false };
        _userManager.FindByIdAsync("ban").Returns(Task.FromResult<ApplicationUser?>(activeUser));
        _userManager.FindByIdAsync("unban").Returns(Task.FromResult<ApplicationUser?>(bannedUser));
        _userManager.UpdateAsync(activeUser).Returns(IdentityResult.Success);
        _userManager.UpdateAsync(bannedUser).Returns(IdentityResult.Success);

        await _sut.BanUserAsync("ban");
        await _sut.UnbanUserAsync("unban");

        Assert.Equal("admin", activeUser.UpdateBy);
        Assert.Equal("admin", bannedUser.UpdateBy);
    }

    [Fact]
    public async Task UnbanUserAsync_ThrowsWhenIdentityUpdateFails()
    {
        var user = new ApplicationUser { Id = "user", IsActive = false };
        _userManager.FindByIdAsync("user").Returns(Task.FromResult<ApplicationUser?>(user));
        _userManager.UpdateAsync(user).Returns(IdentityResult.Failed(new IdentityError { Description = "unban failed" }));

        var exception = await Assert.ThrowsAsync<Exception>(() => _sut.UnbanUserAsync("user"));

        Assert.Contains("unban failed", exception.Message);
    }

    [Fact]
    public async Task RejectCourseAsync_IsNoOpForAlreadyRejectedCourse()
    {
        _courses.GetByIdAsync(6, Arg.Any<CancellationToken>()).Returns(Task.FromResult<Course?>(new Course { Status = "REJECTED" }));

        Assert.True(await _sut.RejectCourseAsync(6));
        await _unitOfWork.DidNotReceive().SaveChangesAsync();
    }

    [Fact]
    public async Task BanAndUnbanUserAsync_RejectInvalidOrMissingUsers()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => _sut.BanUserAsync(" "));
        await Assert.ThrowsAsync<ArgumentException>(() => _sut.UnbanUserAsync(" "));
        _userManager.FindByIdAsync("missing").Returns(Task.FromResult<ApplicationUser?>(null));

        await Assert.ThrowsAsync<KeyNotFoundException>(() => _sut.BanUserAsync("missing"));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => _sut.UnbanUserAsync("missing"));
    }

    [Fact]
    public async Task RejectCourseAndTutorAsync_ThrowWhenTargetIsMissing()
    {
        _courses.GetByIdAsync(99, Arg.Any<CancellationToken>()).Returns(Task.FromResult<Course?>(null));
        _profiles.GetByTutorIdAsync("missing", Arg.Any<CancellationToken>()).Returns(Task.FromResult<EngConnect.Entities.Entities.TutorProfile?>(null));

        await Assert.ThrowsAsync<KeyNotFoundException>(() => _sut.RejectCourseAsync(99));
        await Assert.ThrowsAsync<ArgumentException>(() => _sut.RejectTutorAsync(" "));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => _sut.RejectTutorAsync("missing"));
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
