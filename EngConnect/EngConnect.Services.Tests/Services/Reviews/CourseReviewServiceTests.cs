using EngConnect.Entities.Entities;
using EngConnect.Repositories.Common;
using EngConnect.Repositories.Repositories.Courses;
using EngConnect.Repositories.Repositories.Reviews;
using EngConnect.Services.DTOs.Reviews;
using EngConnect.Services.Services.Reviews;
using EngConnect.Services.Services.UserContext;
using NSubstitute;

namespace EngConnect.Services.Tests.Services.Reviews;

public class CourseReviewServiceTests
{
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly ICourseReviewRepository _reviews = Substitute.For<ICourseReviewRepository>();
    private readonly ICourseRepository _courses = Substitute.For<ICourseRepository>();
    private readonly IUserContextService _user = Substitute.For<IUserContextService>();
    private readonly CourseReviewService _sut;

    public CourseReviewServiceTests()
    {
        _unitOfWork.SaveChangesAsync().Returns(Task.FromResult(1));
        _sut = new CourseReviewService(_unitOfWork, _reviews, _courses, _user);
    }

    [Fact]
    public async Task CreateAsync_RejectsUnauthenticatedUser()
    {
        _user.GetCurrentUserAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<ApplicationUser?>(null));

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _sut.CreateAsync(new CreateCourseReviewRequest { CourseId = 4 }));
    }

    [Fact]
    public async Task CreateAsync_ThrowsWhenCourseIsMissing()
    {
        _user.GetCurrentUserAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<ApplicationUser?>(new ApplicationUser { Id = "learner" }));
        _courses.GetByIdAsync(4, Arg.Any<CancellationToken>()).Returns(Task.FromResult<Course?>(null));

        await Assert.ThrowsAsync<KeyNotFoundException>(() => _sut.CreateAsync(new CreateCourseReviewRequest { CourseId = 4 }));
    }

    [Fact]
    public async Task GetByCourseAsync_NormalizesInvalidPagingAndReturnsTotal()
    {
        _reviews.GetByCourseId(4, Arg.Any<CancellationToken>()).Returns(Task.FromResult(new List<CourseReview>
        {
            new CourseReview { CourseReviewId = 1, CourseId = 4, Learner = new ApplicationUser() },
            new CourseReview { CourseReviewId = 2, CourseId = 4, Learner = new ApplicationUser() }
        }));

        var result = await _sut.GetByCourseAsync(4, 0, 0);

        Assert.Equal(1, result.PageNumber);
        Assert.Equal(10, result.PageSize);
        Assert.Equal(2, result.TotalCount);
        Assert.Equal(2, result.Items.Count);
    }

    [Fact]
    public async Task DeleteAsync_SoftDeletesCourseReview()
    {
        var review = new CourseReview { CourseReviewId = 7, Learner = new ApplicationUser(), IsActive = true };
        _reviews.GetById(7, Arg.Any<CancellationToken>()).Returns(Task.FromResult<CourseReview?>(review));

        await _sut.DeleteAsync(7);

        Assert.False(review.IsActive);
        await _reviews.Received(1).UpdateAsync(review, Arg.Any<CancellationToken>());
        await _unitOfWork.Received(1).SaveChangesAsync();
    }

    [Fact]
    public async Task GetByIdAsync_MapsReviewAndLearnerName()
    {
        _reviews.GetById(7, Arg.Any<CancellationToken>()).Returns(Task.FromResult<CourseReview?>(new CourseReview
        {
            CourseReviewId = 7,
            LearnerId = "learner",
            Learner = new ApplicationUser { UserName = "learner-name" },
            Comment = "Useful"
        }));

        var result = await _sut.GetByIdAsync(7);

        Assert.Equal(7, result.CourseReviewId);
        Assert.Equal("learner-name", result.LearnerUserName);
    }

    [Fact]
    public async Task GetAllAsync_NormalizesPagingAndReturnsMappedItems()
    {
        _reviews.GetAll(Arg.Any<CancellationToken>()).Returns(Task.FromResult(new List<CourseReview>
        {
            new() { CourseReviewId = 3, Learner = new ApplicationUser() }
        }));

        var result = await _sut.GetAllAsync(0, 0);

        Assert.Equal(1, result.PageNumber);
        Assert.Equal(10, result.PageSize);
        Assert.Equal(3, Assert.Single(result.Items).CourseReviewId);
    }

    [Fact]
    public async Task UpdateAsync_UpdatesReviewAndSaves()
    {
        var review = new CourseReview { CourseReviewId = 8, Learner = new ApplicationUser(), Rating = 2 };
        _reviews.GetById(8, Arg.Any<CancellationToken>()).Returns(Task.FromResult<CourseReview?>(review));
        _user.GetCurrentUserAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<ApplicationUser?>(new ApplicationUser { UserName = "admin" }));

        var result = await _sut.UpdateAsync(new UpdateCourseReviewRequest { CourseReviewId = 8, Rating = 4, Comment = "updated" });

        Assert.Equal(4, result.Rating);
        Assert.Equal("admin", review.UpdateBy);
        await _reviews.Received(1).UpdateAsync(review, Arg.Any<CancellationToken>());
        await _unitOfWork.Received(1).SaveChangesAsync();
    }

    [Fact]
    public async Task CreateAsync_CreatesCourseReviewForCurrentLearner()
    {
        var learner = new ApplicationUser { Id = "learner", UserName = "learner-name" };
        _user.GetCurrentUserAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<ApplicationUser?>(learner));
        _courses.GetByIdAsync(4, Arg.Any<CancellationToken>()).Returns(Task.FromResult<Course?>(new Course { CourseId = 4 }));
        CourseReview? created = null;
        _reviews.AddAsync(Arg.Do<CourseReview>(review =>
        {
            review.Learner = learner;
            created = review;
        }), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult(call.Arg<CourseReview>()));

        var result = await _sut.CreateAsync(new CreateCourseReviewRequest { CourseId = 4, Rating = 5, Comment = "Excellent" });

        Assert.Equal("learner", created!.LearnerId);
        Assert.Equal(5, result.Rating);
        Assert.True(result.IsActive);
        await _unitOfWork.Received(1).SaveChangesAsync();
    }
}
