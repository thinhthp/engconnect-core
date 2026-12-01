using EngConnect.Entities.Entities;
using EngConnect.Repositories.Common;
using EngConnect.Repositories.Repositories.Reviews;
using EngConnect.Repositories.Repositories.Sessions;
using EngConnect.Services.DTOs.Reviews;
using EngConnect.Services.Services.Reviews;
using EngConnect.Services.Services.UserContext;
using NSubstitute;

namespace EngConnect.Services.Tests.Services.Reviews;

public class ReviewServiceTests
{
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly IReviewRepository _reviews = Substitute.For<IReviewRepository>();
    private readonly ISessionRepository _sessions = Substitute.For<ISessionRepository>();
    private readonly IUserContextService _user = Substitute.For<IUserContextService>();
    private readonly ReviewService _sut;

    public ReviewServiceTests()
    {
        _unitOfWork.SaveChangesAsync().Returns(Task.FromResult(1));
        _sut = new ReviewService(_unitOfWork, _reviews, _sessions, _user);
    }

    [Fact]
    public async Task CreateAsync_RejectsUnauthenticatedUser()
    {
        _user.GetCurrentUserAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<ApplicationUser?>(null));

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _sut.CreateAsync(new CreateReviewRequest { SessionId = 1 }));
    }

    [Fact]
    public async Task CreateAsync_ThrowsWhenSessionDoesNotExist()
    {
        _user.GetCurrentUserAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<ApplicationUser?>(new ApplicationUser { Id = "learner" }));
        _sessions.GetById(8, Arg.Any<CancellationToken>()).Returns(Task.FromResult<Session>(null!));

        await Assert.ThrowsAsync<KeyNotFoundException>(() => _sut.CreateAsync(new CreateReviewRequest { SessionId = 8 }));
    }

    [Fact]
    public async Task CreateAsync_AddsReviewForCurrentUser()
    {
        _user.GetCurrentUserAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<ApplicationUser?>(new ApplicationUser { Id = "learner", UserName = "learner-name" }));
        _sessions.GetById(8, Arg.Any<CancellationToken>()).Returns(Task.FromResult(new Session { SessionId = 8 }));
        Review? saved = null;
        _reviews.AddAsync(Arg.Do<Review>(review => saved = review), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult(call.Arg<Review>()));

        var result = await _sut.CreateAsync(new CreateReviewRequest { SessionId = 8, Rating = 5, Comment = "Great" });

        Assert.Equal("learner", saved!.LearnerId);
        Assert.Equal(5, result.Rating);
        Assert.Equal("Great", result.Comment);
        await _unitOfWork.Received(1).SaveChangesAsync();
    }

    [Fact]
    public async Task DeleteAsync_SoftDeletesReview()
    {
        var review = new Review { ReviewId = 4, IsActive = true };
        _reviews.GetById(4, Arg.Any<CancellationToken>()).Returns(Task.FromResult<Review?>(review));

        await _sut.DeleteAsync(4);

        Assert.False(review.IsActive);
        await _reviews.Received(1).UpdateAsync(review, Arg.Any<CancellationToken>());
        await _unitOfWork.Received(1).SaveChangesAsync();
    }

    [Fact]
    public async Task GetByIdAsync_MapsReview()
    {
        _reviews.GetById(4, Arg.Any<CancellationToken>()).Returns(Task.FromResult<Review?>(new Review
        {
            ReviewId = 4,
            SessionId = 2,
            LearnerId = "learner",
            Rating = 5,
            Comment = "Good"
        }));

        var result = await _sut.GetByIdAsync(4);

        Assert.Equal(4, result.ReviewId);
        Assert.Equal("Good", result.Comment);
    }

    [Fact]
    public async Task UpdateAsync_UpdatesReviewAndPersists()
    {
        var review = new Review { ReviewId = 4, Rating = 2, Comment = "Old" };
        _reviews.GetById(4, Arg.Any<CancellationToken>()).Returns(Task.FromResult<Review?>(review));
        _user.GetCurrentUserAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<ApplicationUser?>(new ApplicationUser { UserName = "moderator" }));

        var result = await _sut.UpdateAsync(new UpdateReviewRequest { ReviewId = 4, Rating = 5, Comment = "Updated" });

        Assert.Equal(5, result.Rating);
        Assert.Equal("moderator", review.UpdateBy);
        await _reviews.Received(1).UpdateAsync(review, Arg.Any<CancellationToken>());
        await _unitOfWork.Received(1).SaveChangesAsync();
    }

    [Fact]
    public async Task GetByIdAsync_ThrowsWhenReviewDoesNotExist()
    {
        _reviews.GetById(4, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<Review?>(null));

        await Assert.ThrowsAsync<KeyNotFoundException>(() => _sut.GetByIdAsync(4));
    }

    [Fact]
    public async Task UpdateAsync_ThrowsWhenReviewDoesNotExist()
    {
        _reviews.GetById(4, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<Review?>(null));

        await Assert.ThrowsAsync<KeyNotFoundException>(
            () => _sut.UpdateAsync(new UpdateReviewRequest { ReviewId = 4, Rating = 5, Comment = "Updated" }));
    }

    [Fact]
    public async Task DeleteAsync_ThrowsWhenReviewDoesNotExist()
    {
        _reviews.GetById(4, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<Review?>(null));

        await Assert.ThrowsAsync<KeyNotFoundException>(() => _sut.DeleteAsync(4));
    }
}
