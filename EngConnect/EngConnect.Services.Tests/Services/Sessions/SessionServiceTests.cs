using EngConnect.Entities.Entities;
using EngConnect.Repositories.Common;
using EngConnect.Repositories.Repositories.Enrollments;
using EngConnect.Repositories.Repositories.Sessions;
using EngConnect.Repositories.Repositories.TutorSchedules;
using EngConnect.Services.DTOs.Sessions;
using EngConnect.Services.Services.Sessions;
using NSubstitute;

namespace EngConnect.Services.Tests.Services.Sessions;

public class SessionServiceTests
{
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly ISessionRepository _sessions = Substitute.For<ISessionRepository>();
    private readonly IEnrolmentRepository _enrollments = Substitute.For<IEnrolmentRepository>();
    private readonly ITutorScheduleRepository _schedules = Substitute.For<ITutorScheduleRepository>();
    private readonly SessionService _sut;

    public SessionServiceTests()
    {
        _unitOfWork.SaveChangesAsync().Returns(Task.FromResult(1));
        _sut = new SessionService(_unitOfWork, _sessions, _enrollments, _schedules);
    }

    [Fact]
    public async Task GetSessionById_ThrowsWhenSessionDoesNotExist()
    {
        _sessions.GetById(12, Arg.Any<CancellationToken>()).Returns(Task.FromResult<Session>(null!));

        await Assert.ThrowsAsync<KeyNotFoundException>(() => _sut.GetSessionById(12));
    }

    [Fact]
    public async Task GetSessionById_MapsExistingSession()
    {
        _sessions.GetById(12, Arg.Any<CancellationToken>()).Returns(Task.FromResult(new Session
        {
            SessionId = 12,
            EnrollmentId = 3,
            ScheduleId = 7,
            SessionNumber = 2,
            Status = "Booked"
        }));

        var result = await _sut.GetSessionById(12);

        Assert.Equal(12, result.SessionId);
        Assert.Equal(2, result.SessionNumber);
        Assert.Equal("Booked", result.Status);
    }

    [Fact]
    public async Task CreateSession_BooksValidScheduleAndDecrementsEnrollmentBalance()
    {
        var enrollment = new Enrollment { Id = 4, CourseId = 9, SessionsRemaining = 3 };
        var schedule = new TutorSchedule { ScheduleId = 6, StartTime = DateTime.UtcNow.AddHours(24), EndTime = DateTime.UtcNow.AddHours(25) };
        _enrollments.GetById(4, Arg.Any<CancellationToken>()).Returns(Task.FromResult<Enrollment?>(enrollment));
        _sessions.GetLastSessionByEnrollmentId(4, Arg.Any<CancellationToken>()).Returns(Task.FromResult<Session>(null!));
        _schedules.CheckValidSchedule(4, 6, Arg.Any<CancellationToken>()).Returns(Task.FromResult<TutorSchedule?>(schedule));
        _sessions.ExistsByScheduleId(6, Arg.Any<CancellationToken>()).Returns(Task.FromResult(false));
        _sessions.CountBookedSessionsByEnrollmentIdAndCourseIdInPeriod(4, 9, Arg.Any<DateTime>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(0));
        _sessions.CreateSession(Arg.Any<Session>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult(call.Arg<Session>()));

        var result = await _sut.CreateSession(new CreateSessionRequest { EnrollmentId = 4, ScheduleId = 6, MeetingLink = "link" });

        Assert.Equal(1, result.SessionNumber);
        Assert.Equal(2, enrollment.SessionsRemaining);
        Assert.True(schedule.IsBooked);
        await _unitOfWork.Received(1).SaveChangesAsync();
    }

    [Fact]
    public async Task CreateSession_RejectsInvalidSchedule()
    {
        _enrollments.GetById(4, Arg.Any<CancellationToken>()).Returns(Task.FromResult<Enrollment?>(new Enrollment { CourseId = 9 }));
        _sessions.GetLastSessionByEnrollmentId(4, Arg.Any<CancellationToken>()).Returns(Task.FromResult<Session>(null!));
        _schedules.CheckValidSchedule(4, 6, Arg.Any<CancellationToken>()).Returns(Task.FromResult<TutorSchedule?>(null));

        await Assert.ThrowsAsync<InvalidOperationException>(() => _sut.CreateSession(new CreateSessionRequest { EnrollmentId = 4, ScheduleId = 6 }));
    }

    [Fact]
    public async Task CreateSession_RejectsAlreadyBookedSchedule()
    {
        _enrollments.GetById(4, Arg.Any<CancellationToken>()).Returns(Task.FromResult<Enrollment?>(new Enrollment { CourseId = 9 }));
        _sessions.GetLastSessionByEnrollmentId(4, Arg.Any<CancellationToken>()).Returns(Task.FromResult<Session>(null!));
        _schedules.CheckValidSchedule(4, 6, Arg.Any<CancellationToken>()).Returns(Task.FromResult<TutorSchedule?>(new TutorSchedule { StartTime = DateTime.UtcNow.AddHours(24) }));
        _sessions.ExistsByScheduleId(6, Arg.Any<CancellationToken>()).Returns(Task.FromResult(true));

        await Assert.ThrowsAsync<InvalidOperationException>(() => _sut.CreateSession(new CreateSessionRequest { EnrollmentId = 4, ScheduleId = 6 }));
        await _sessions.DidNotReceiveWithAnyArgs().CountBookedSessionsByEnrollmentIdAndCourseIdInPeriod(default, default, default, default, default);
    }

    [Fact]
    public async Task CreateSession_RejectsWeeklyLimit()
    {
        _enrollments.GetById(4, Arg.Any<CancellationToken>()).Returns(Task.FromResult<Enrollment?>(new Enrollment { CourseId = 9 }));
        _sessions.GetLastSessionByEnrollmentId(4, Arg.Any<CancellationToken>()).Returns(Task.FromResult<Session>(null!));
        _schedules.CheckValidSchedule(4, 6, Arg.Any<CancellationToken>()).Returns(Task.FromResult<TutorSchedule?>(new TutorSchedule { StartTime = DateTime.UtcNow.AddHours(24) }));
        _sessions.ExistsByScheduleId(6, Arg.Any<CancellationToken>()).Returns(Task.FromResult(false));
        _sessions.CountBookedSessionsByEnrollmentIdAndCourseIdInPeriod(4, 9, Arg.Any<DateTime>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(2));

        await Assert.ThrowsAsync<InvalidOperationException>(() => _sut.CreateSession(new CreateSessionRequest { EnrollmentId = 4, ScheduleId = 6 }));
    }

    [Fact]
    public async Task CreateSession_RejectsStartLessThanTwelveHoursAway()
    {
        _enrollments.GetById(4, Arg.Any<CancellationToken>()).Returns(Task.FromResult<Enrollment?>(new Enrollment { CourseId = 9 }));
        _sessions.GetLastSessionByEnrollmentId(4, Arg.Any<CancellationToken>()).Returns(Task.FromResult<Session>(null!));
        _schedules.CheckValidSchedule(4, 6, Arg.Any<CancellationToken>()).Returns(Task.FromResult<TutorSchedule?>(new TutorSchedule { StartTime = DateTime.UtcNow.AddHours(2) }));
        _sessions.ExistsByScheduleId(6, Arg.Any<CancellationToken>()).Returns(Task.FromResult(false));
        _sessions.CountBookedSessionsByEnrollmentIdAndCourseIdInPeriod(4, 9, Arg.Any<DateTime>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(0));

        await Assert.ThrowsAsync<InvalidOperationException>(() => _sut.CreateSession(new CreateSessionRequest { EnrollmentId = 4, ScheduleId = 6 }));
    }

    [Fact]
    public async Task CancelSession_RefundsOnlyWhenMoreThanTwelveHoursAndNoPriorCancellation()
    {
        var session = new Session { SessionId = 3, EnrollmentId = 4, StartTime = DateTime.UtcNow.AddHours(24) };
        var enrollment = new Enrollment { Id = 4, SessionsRemaining = 1 };
        _sessions.GetById(3, Arg.Any<CancellationToken>()).Returns(Task.FromResult(session));
        _enrollments.GetById(4, Arg.Any<CancellationToken>()).Returns(Task.FromResult<Enrollment?>(enrollment));
        _sessions.CountCancelledSessionByEnrollmentId(4, Arg.Any<CancellationToken>()).Returns(Task.FromResult(0));

        var result = await _sut.CancelSession(3);

        Assert.Equal("Cancelled", result.Status);
        Assert.Equal(2, enrollment.SessionsRemaining);
        _sessions.Received(1).UpdateSession(session, Arg.Any<CancellationToken>());
        await _unitOfWork.Received(1).SaveChangesAsync();
    }

    [Fact]
    public async Task CancelSession_RejectsMissingOrAlreadyStartedSession()
    {
        _sessions.GetById(3, Arg.Any<CancellationToken>()).Returns(Task.FromResult<Session>(null!));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => _sut.CancelSession(3));

        _sessions.GetById(4, Arg.Any<CancellationToken>()).Returns(Task.FromResult(new Session { SessionId = 4, EnrollmentId = 5, StartTime = DateTime.UtcNow.AddHours(-1) }));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _sut.CancelSession(4));
    }

    [Fact]
    public async Task CancelSession_DoesNotRefundWithinTwelveHours()
    {
        var session = new Session { SessionId = 3, EnrollmentId = 4, StartTime = DateTime.UtcNow.AddHours(2) };
        var enrollment = new Enrollment { Id = 4, SessionsRemaining = 1 };
        _sessions.GetById(3, Arg.Any<CancellationToken>()).Returns(Task.FromResult(session));
        _enrollments.GetById(4, Arg.Any<CancellationToken>()).Returns(Task.FromResult<Enrollment?>(enrollment));
        _sessions.CountCancelledSessionByEnrollmentId(4, Arg.Any<CancellationToken>()).Returns(Task.FromResult(0));

        await _sut.CancelSession(3);

        Assert.Equal(1, enrollment.SessionsRemaining);
        Assert.Equal("Cancelled", session.Status);
    }

    [Fact]
    public async Task GetAllSessions_MapsRepositorySessions()
    {
        _sessions.GetAllSession(Arg.Any<CancellationToken>()).Returns(Task.FromResult(new List<Session>
        {
            new() { SessionId = 3, Status = "Booked", MeetingLink = "https://meeting" }
        }));

        var result = await _sut.GetAllSessions();

        Assert.Equal("Booked", Assert.Single(result).Status);
    }

    [Fact]
    public async Task UpdateMeetingLink_RejectsEmptyLink()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => _sut.UpdateMeetingLink(1, new UpdateMeetingLinkRequest { MeetingLink = " " }));
    }

    [Fact]
    public async Task UpdateMeetingLink_RejectsCancelledSession()
    {
        _sessions.GetById(1, Arg.Any<CancellationToken>()).Returns(Task.FromResult(new Session { SessionId = 1, Status = "cancelled" }));

        await Assert.ThrowsAsync<InvalidOperationException>(() => _sut.UpdateMeetingLink(1, new UpdateMeetingLinkRequest { MeetingLink = "https://new" }));
    }

    [Fact]
    public async Task UpdateMeetingLink_TrimsAndPersistsLink()
    {
        var session = new Session { SessionId = 1, Status = "Booked" };
        _sessions.GetById(1, Arg.Any<CancellationToken>()).Returns(Task.FromResult(session));

        var result = await _sut.UpdateMeetingLink(1, new UpdateMeetingLinkRequest { MeetingLink = " https://meeting " });

        Assert.Equal("https://meeting", result.MeetingLink);
        _sessions.Received(1).UpdateSession(session, Arg.Any<CancellationToken>());
        await _unitOfWork.Received(1).SaveChangesAsync();
    }
}
