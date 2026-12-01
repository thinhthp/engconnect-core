using EngConnect.Entities.Entities;
using EngConnect.Repositories.Common;
using EngConnect.Repositories.Repositories.Assignments;
using EngConnect.Repositories.Repositories.Courses;
using EngConnect.Repositories.Repositories.Sessions;
using EngConnect.Services.DTOs.Assignments;
using EngConnect.Services.Services.Assignments;
using EngConnect.Services.Services.UserContext;
using NSubstitute;

namespace EngConnect.Services.Tests.Services.Assignments;

public class AssignmentServiceTests
{
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly IAssignmentRepository _assignments = Substitute.For<IAssignmentRepository>();
    private readonly ISessionRepository _sessions = Substitute.For<ISessionRepository>();
    private readonly ICourseRepository _courses = Substitute.For<ICourseRepository>();
    private readonly IUserContextService _user = Substitute.For<IUserContextService>();
    private readonly AssignmentService _sut;

    public AssignmentServiceTests()
    {
        _unitOfWork.SaveChangesAsync().Returns(Task.FromResult(1));
        _user.GetCurrentUserId().Returns("teacher");
        _sut = new AssignmentService(_unitOfWork, _assignments, _sessions, _courses, _user);
    }

    [Theory]
    [InlineData("", "description", "note")]
    [InlineData("title", " ", "note")]
    [InlineData("title", "description", " ")]
    public async Task CreateAssignment_RejectsMissingRequiredText(string title, string description, string note)
    {
        var request = new CreateAssignmentRequest { Title = title, Description = description, Note = note, DueDate = DateTime.UtcNow.AddDays(1) };

        await Assert.ThrowsAsync<ArgumentException>(() => _sut.CreateAssignment(request));
    }

    [Fact]
    public async Task CreateAssignment_RejectsPastDueDate()
    {
        var request = ValidAssignment();
        request.DueDate = DateTime.UtcNow.AddMinutes(-1);

        await Assert.ThrowsAsync<ArgumentException>(() => _sut.CreateAssignment(request));
    }

    [Fact]
    public async Task CreateAssignment_ThrowsWhenSessionDoesNotExist()
    {
        _sessions.GetById(2, Arg.Any<CancellationToken>()).Returns(Task.FromResult<Session>(null!));

        await Assert.ThrowsAsync<ArgumentException>(() => _sut.CreateAssignment(ValidAssignment()));
    }

    [Fact]
    public async Task CreateAssignment_SavesAssignmentWhenDependenciesExist()
    {
        _sessions.GetById(2, Arg.Any<CancellationToken>()).Returns(Task.FromResult(new Session()));
        _courses.GetByIdAsync(4, Arg.Any<CancellationToken>()).Returns(Task.FromResult<Course?>(new Course { CourseId = 4 }));
        Assignment? saved = null;
        _assignments.AddAsync(Arg.Do<Assignment>(assignment => saved = assignment), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult(call.Arg<Assignment>()));

        var result = await _sut.CreateAssignment(ValidAssignment());

        Assert.Equal("teacher", saved!.CreateBy);
        Assert.Equal("Assignment", result.Title);
        await _unitOfWork.Received(1).SaveChangesAsync();
    }

    [Theory]
    [InlineData("", "description", "note")]
    [InlineData("title", " ", "note")]
    [InlineData("title", "description", " ")]
    public async Task UpdateAssignment_RejectsMissingRequiredText(string title, string description, string note)
    {
        _assignments.GetByIdAsync(8, Arg.Any<CancellationToken>()).Returns(Task.FromResult<Assignment?>(new Assignment { AssignmentId = 8 }));

        await Assert.ThrowsAsync<ArgumentException>(() => _sut.UpdateAssignment(new UpdateAssignmentRequest
        {
            AssignmentId = 8,
            Title = title,
            Description = description,
            Note = note
        }));
    }

    [Fact]
    public async Task UpdateAssignment_ThrowsWhenAssignmentIsMissing()
    {
        _assignments.GetByIdAsync(8, Arg.Any<CancellationToken>()).Returns(Task.FromResult<Assignment?>(null));

        await Assert.ThrowsAsync<KeyNotFoundException>(() => _sut.UpdateAssignment(new UpdateAssignmentRequest { AssignmentId = 8 }));
    }

    [Fact]
    public async Task DeleteAssignment_ThrowsWhenAssignmentIsMissing()
    {
        _assignments.GetByIdAsync(8, Arg.Any<CancellationToken>()).Returns(Task.FromResult<Assignment?>(null));

        await Assert.ThrowsAsync<KeyNotFoundException>(() => _sut.DeleteAssignment(8));
    }

    [Fact]
    public async Task GetAssignmentById_ThrowsWhenMissing()
    {
        _assignments.GetByIdAsync(55, Arg.Any<CancellationToken>()).Returns(Task.FromResult<Assignment?>(null));

        await Assert.ThrowsAsync<KeyNotFoundException>(() => _sut.GetAssignmentById(55));
    }

    [Fact]
    public async Task GetAssignmentById_MapsExistingAssignment()
    {
        _assignments.GetByIdAsync(55, Arg.Any<CancellationToken>()).Returns(Task.FromResult<Assignment?>(new Assignment
        {
            AssignmentId = 55,
            Title = "Assignment",
            Description = "Details"
        }));

        var result = await _sut.GetAssignmentById(55);

        Assert.Equal(55, result.AssignmentId);
        Assert.Equal("Assignment", result.Title);
    }

    [Fact]
    public async Task UpdateAssignment_UpdatesAndPersistsExistingAssignment()
    {
        var assignment = new Assignment { AssignmentId = 8, Title = "Old", Description = "Old details" };
        _assignments.GetByIdAsync(8, Arg.Any<CancellationToken>()).Returns(Task.FromResult<Assignment?>(assignment));
        var request = new UpdateAssignmentRequest
        {
            AssignmentId = 8,
            Title = "Updated",
            Description = "Updated details",
            DueDate = DateTime.UtcNow.AddDays(2),
            Note = "Updated note"
        };

        var result = await _sut.UpdateAssignment(request);

        Assert.Equal("Updated", result.Title);
        Assert.Equal("Updated details", assignment.Description);
        Assert.Equal("teacher", assignment.UpdateBy);
        _assignments.Received(1).Update(assignment);
        await _unitOfWork.Received(1).SaveChangesAsync();
    }

    [Fact]
    public async Task DeleteAssignment_SoftDeletesAndPersists()
    {
        var assignment = new Assignment { AssignmentId = 8, IsActive = true };
        _assignments.GetByIdAsync(8, Arg.Any<CancellationToken>()).Returns(Task.FromResult<Assignment?>(assignment));

        await _sut.DeleteAssignment(8);

        Assert.False(assignment.IsActive);
        Assert.Equal("teacher", assignment.UpdateBy);
        _assignments.Received(1).Update(assignment);
        await _unitOfWork.Received(1).SaveChangesAsync();
    }

    private static CreateAssignmentRequest ValidAssignment() => new()
    {
        SessionId = 2,
        CourseId = 4,
        Title = "Assignment",
        Description = "Details",
        DueDate = DateTime.UtcNow.AddDays(1),
        Note = "Required"
    };
}
