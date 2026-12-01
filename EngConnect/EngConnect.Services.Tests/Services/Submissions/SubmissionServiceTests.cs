using EngConnect.Entities.Entities;
using EngConnect.Repositories.Common;
using EngConnect.Repositories.Repositories.Assignments;
using EngConnect.Repositories.Repositories.Submissions;
using EngConnect.Services.DTOs.Submissions;
using EngConnect.Services.Services.Submissions;
using EngConnect.Services.Services.UserContext;
using NSubstitute;

namespace EngConnect.Services.Tests.Services.Submissions;

public class SubmissionServiceTests
{
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly IAssignmentRepository _assignments = Substitute.For<IAssignmentRepository>();
    private readonly ISubmissionRepository _submissions = Substitute.For<ISubmissionRepository>();
    private readonly IUserContextService _user = Substitute.For<IUserContextService>();
    private readonly SubmissionService _sut;

    public SubmissionServiceTests()
    {
        _unitOfWork.SaveChangesAsync().Returns(Task.FromResult(1));
        _sut = new SubmissionService(_unitOfWork, _assignments, _submissions, _user);
    }

    [Fact]
    public async Task SubmitAsync_RejectsUnauthenticatedUser()
    {
        _user.GetCurrentUserAsync().Returns(Task.FromResult<ApplicationUser?>(null));

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _sut.SubmitAsync(new SubmissionDTO { AssignmentId = 2 }));
    }

    [Fact]
    public async Task SubmitAsync_ThrowsWhenAssignmentIsMissing()
    {
        _user.GetCurrentUserAsync().Returns(Task.FromResult<ApplicationUser?>(new ApplicationUser { Id = "learner" }));
        _assignments.GetByIdAsync(2, Arg.Any<CancellationToken>()).Returns(Task.FromResult<Assignment?>(null));

        await Assert.ThrowsAsync<InvalidOperationException>(() => _sut.SubmitAsync(new SubmissionDTO { AssignmentId = 2 }));
    }

    [Fact]
    public async Task SubmitAsync_RecordsLateStatusForPastDueAssignment()
    {
        _user.GetCurrentUserAsync().Returns(Task.FromResult<ApplicationUser?>(new ApplicationUser { Id = "learner", UserName = "learner" }));
        _assignments.GetByIdAsync(2, Arg.Any<CancellationToken>()).Returns(Task.FromResult<Assignment?>(new Assignment { AssignmentId = 2, DueDate = DateTime.UtcNow.AddDays(-1) }));
        Submission? saved = null;
        _submissions.AddAsync(Arg.Do<Submission>(submission => saved = submission), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult(call.Arg<Submission>()));

        var result = await _sut.SubmitAsync(new SubmissionDTO { AssignmentId = 2, Content = "answer" });

        Assert.Equal("Late", saved!.Status);
        Assert.Equal("learner", result.LearnerId);
        await _unitOfWork.Received(1).SaveChangesAsync();
    }

    [Fact]
    public async Task GetSubmissionByLearner_RequiresAuthenticatedUser()
    {
        _user.GetCurrentUserId().Returns((string?)null);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _sut.GetSubmissionByLearner());
    }

    [Fact]
    public async Task GetSubmissionById_MapsExistingSubmission()
    {
        _submissions.GetSubmissionById(6, Arg.Any<CancellationToken>()).Returns(Task.FromResult<Submission?>(new Submission
        {
            SubmissionId = 6,
            AssignmentId = 3,
            LearnerId = "learner",
            Content = "answer",
            Status = "Submitted"
        }));

        var result = await _sut.GetSubmissionById(6);

        Assert.Equal(6, result.SubmissionId);
        Assert.Equal("answer", result.Content);
    }

    [Fact]
    public async Task GetSubmissionByLearner_MapsCurrentLearnerSubmission()
    {
        _user.GetCurrentUserId().Returns("learner");
        _submissions.GetSubmissionByLearner("learner", Arg.Any<CancellationToken>()).Returns(Task.FromResult<Submission?>(new Submission
        {
            SubmissionId = 6,
            LearnerId = "learner",
            Content = "answer",
            Status = "Submitted"
        }));

        var result = await _sut.GetSubmissionByLearner();

        Assert.Equal("learner", result.LearnerId);
        Assert.Equal("Submitted", result.Status);
    }

    [Fact]
    public async Task SubmitAsync_RecordsSubmittedStatusBeforeDueDate()
    {
        _user.GetCurrentUserAsync().Returns(Task.FromResult<ApplicationUser?>(new ApplicationUser { Id = "learner" }));
        _assignments.GetByIdAsync(2, Arg.Any<CancellationToken>()).Returns(Task.FromResult<Assignment?>(new Assignment { AssignmentId = 2, DueDate = DateTime.UtcNow.AddDays(1) }));
        _submissions.AddAsync(Arg.Any<Submission>(), Arg.Any<CancellationToken>()).Returns(call => Task.FromResult(call.Arg<Submission>()));

        var result = await _sut.SubmitAsync(new SubmissionDTO { AssignmentId = 2, Content = "answer" });

        Assert.Equal("Submitted", result.Status);
    }

    [Fact]
    public async Task GetSubmissionMethods_ThrowWhenSubmissionIsMissing()
    {
        _submissions.GetSubmissionById(99, Arg.Any<CancellationToken>()).Returns(Task.FromResult<Submission?>(null));
        _user.GetCurrentUserId().Returns("learner");
        _submissions.GetSubmissionByLearner("learner", Arg.Any<CancellationToken>()).Returns(Task.FromResult<Submission?>(null));

        await Assert.ThrowsAsync<KeyNotFoundException>(() => _sut.GetSubmissionById(99));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => _sut.GetSubmissionByLearner());
    }
}
