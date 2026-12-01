using EngConnect.Entities.Entities;
using EngConnect.Repositories.Common;
using EngConnect.Repositories.Repositories.Courses;
using EngConnect.Repositories.Repositories.Enrollments;
using EngConnect.Services.DTOs.Enrollments;
using EngConnect.Services.Services.Enrollments;
using EngConnect.Services.Services.UserContext;
using NSubstitute;

namespace EngConnect.Services.Tests.Services.Enrollments;

public class EnrollmentServiceTests
{
    private readonly IUserContextService _user = Substitute.For<IUserContextService>();
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly IEnrolmentRepository _enrollments = Substitute.For<IEnrolmentRepository>();
    private readonly ICourseRepository _courses = Substitute.For<ICourseRepository>();
    private readonly EnrollmentService _sut;

    public EnrollmentServiceTests()
    {
        _unitOfWork.SaveChangesAsync().Returns(Task.FromResult(1));
        _sut = new EnrollmentService(_user, _unitOfWork, _enrollments, _courses);
    }

    [Fact]
    public async Task GetEnrollmentByLearnerId_RejectsUnauthenticatedUser()
    {
        _user.GetCurrentUserId().Returns((string?)null);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _sut.GetEnrollmentByLearnerId(10, 1));
    }

    [Fact]
    public async Task GetEnrollmentByLearnerId_ReturnsRequestedPage()
    {
        _user.GetCurrentUserId().Returns("learner");
        _enrollments.GetEnrollmentByLearnerId("learner", Arg.Any<CancellationToken>()).Returns(Task.FromResult(new List<Enrollment>
        {
            new() { Id = 1, CourseId = 10, Note = "first" },
            new() { Id = 2, CourseId = 11, Note = "second" }
        }));

        var result = await _sut.GetEnrollmentByLearnerId(1, 2);

        Assert.Equal(1, result.TotalCount);
        Assert.Equal(2, Assert.Single(result.Items).Id);
    }

    [Fact]
    public async Task CreateEnrollment_ThrowsWhenCourseDoesNotExist()
    {
        _courses.GetByIdAsync(3, Arg.Any<CancellationToken>()).Returns(Task.FromResult<Course?>(null));

        await Assert.ThrowsAsync<KeyNotFoundException>(() => _sut.CreateEnrollment(new CreateEnrollmentRequest { CourseId = 3 }));
        _user.DidNotReceive().GetCurrentUserId();
    }

    [Fact]
    public async Task CreateEnrollment_CreatesEnrollmentForCurrentLearner()
    {
        _courses.GetByIdAsync(3, Arg.Any<CancellationToken>()).Returns(Task.FromResult<Course?>(new Course { CourseId = 3, TotalSessions = 8 }));
        _user.GetCurrentUserId().Returns("learner");
        Enrollment? saved = null;
        _enrollments.CreateEnrollment(Arg.Do<Enrollment>(enrollment => saved = enrollment), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult(call.Arg<Enrollment>()));

        var result = await _sut.CreateEnrollment(new CreateEnrollmentRequest { CourseId = 3, Status = "Active", Note = "note" });

        Assert.Equal("learner", saved!.LearnerId);
        Assert.Equal(8, saved.SessionsPurchased);
        Assert.Equal(8, saved.SessionsRemaining);
        Assert.Equal("Active", result.Status);
        await _unitOfWork.Received(1).SaveChangesAsync();
    }

    [Fact]
    public async Task CreateEnrollment_RejectsUnauthenticatedUserAfterCourseLookup()
    {
        _courses.GetByIdAsync(3, Arg.Any<CancellationToken>()).Returns(Task.FromResult<Course?>(new Course { CourseId = 3 }));
        _user.GetCurrentUserId().Returns((string?)null);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _sut.CreateEnrollment(new CreateEnrollmentRequest { CourseId = 3 }));
        await _enrollments.DidNotReceiveWithAnyArgs().CreateEnrollment(default!, default);
    }
}
