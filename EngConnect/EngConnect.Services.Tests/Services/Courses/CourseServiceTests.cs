using EngConnect.Entities.Entities;
using EngConnect.Repositories.Common;
using EngConnect.Repositories.Repositories.Courses;
using EngConnect.Services.DTOs.Courses;
using EngConnect.Services.Services.Courses;
using EngConnect.Services.Services.Courses.Filters;
using EngConnect.Services.Services.UserContext;
using NSubstitute;

namespace EngConnect.Services.Tests.Services.Courses;

public class CourseServiceTests
{
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly ICourseRepository _courses = Substitute.For<ICourseRepository>();
    private readonly IUserContextService _user = Substitute.For<IUserContextService>();
    private readonly CourseService _sut;

    public CourseServiceTests()
    {
        _unitOfWork.SaveChangesAsync().Returns(Task.FromResult(1));
        _sut = new CourseService(_unitOfWork, _courses, _user);
    }

    [Fact]
    public async Task CreateCourseAsync_RequiresAuthentication()
    {
        _user.IsAuthenticated.Returns(false);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _sut.CreateCourseAsync(ValidCourse()));
        await _courses.DidNotReceiveWithAnyArgs().AddAsync(default!);
    }

    [Theory]
    [InlineData(" ", 3, 10)]
    [InlineData("Course", 0, 10)]
    [InlineData("Course", 3, -1)]
    public async Task CreateCourseAsync_RejectsInvalidRequest(string title, int sessions, decimal price)
    {
        _user.IsAuthenticated.Returns(true);
        var request = new CreateCourseRequest { Title = title, TotalSessions = sessions, Price = price };

        await Assert.ThrowsAsync<ArgumentException>(() => _sut.CreateCourseAsync(request));
    }

    [Fact]
    public async Task CreateCourseAsync_CreatesPendingCourseForCurrentTutor()
    {
        _user.IsAuthenticated.Returns(true);
        _user.GetCurrentUserId().Returns("tutor-1");
        Course? added = null;
        _courses.AddAsync(Arg.Do<Course>(course => added = course), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult(call.Arg<Course>()));

        await _sut.CreateCourseAsync(ValidCourse());

        Assert.NotNull(added);
        Assert.Equal("tutor-1", added.TutorId);
        Assert.Equal("Course", added.Title);
        Assert.Equal("pending", added.Status);
        await _unitOfWork.Received(1).SaveChangesAsync();
    }

    [Fact]
    public async Task GetCourseByIdAsync_ReturnsNullWhenMissing()
    {
        _courses.GetByIdAsync(42, Arg.Any<CancellationToken>()).Returns(Task.FromResult<Course?>(null));

        Assert.Null(await _sut.GetCourseByIdAsync(42));
    }

    [Fact]
    public async Task GetCoursesAsync_MapsRepositoryResults()
    {
        _courses.QueryAsync(Arg.Any<EngConnect.Repositories.Repositories.Courses.Filters.CourseQueryParameters>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(((IReadOnlyList<Course>)new[] { new Course { CourseId = 7, TutorId = "tutor", Title = "Course", TotalSessions = 4, Price = 25 } }, 1)));

        var result = await _sut.GetCoursesAsync(new CourseSearchFilter());

        Assert.Equal(1, result.TotalCount);
        Assert.Equal(7, Assert.Single(result.Items).CourseId);
    }

    private static CreateCourseRequest ValidCourse() => new()
    {
        Title = " Course ",
        TotalSessions = 3,
        Price = 10
    };
}
