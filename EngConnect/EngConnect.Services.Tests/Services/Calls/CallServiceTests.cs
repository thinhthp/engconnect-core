using EngConnect.Entities.Entities;
using EngConnect.Repositories.Common;
using EngConnect.Repositories.Repositories.Calls;
using EngConnect.Services.DTOs.Calls;
using EngConnect.Services.Services.Calls;
using EngConnect.Repositories.Data;
using Microsoft.EntityFrameworkCore;
using NSubstitute;

namespace EngConnect.Services.Tests.Services.Calls;

public class CallServiceTests
{
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly ICallSessionRepository _sessions = Substitute.For<ICallSessionRepository>();
    private readonly CallService _sut;

    public CallServiceTests()
    {
        _unitOfWork.SaveChangesAsync().Returns(Task.FromResult(1));
        _sut = new CallService(_unitOfWork, null!, Substitute.For<ICallParticipantRepository>(), _sessions, Substitute.For<ICallSignalRepository>());
    }

    [Fact]
    public async Task ChangeCallStatusAsync_RejectsMissingSession()
    {
        _sessions.GetByIdAsync(7, Arg.Any<CancellationToken>()).Returns(Task.FromResult<CallSession?>(null));

        await Assert.ThrowsAsync<KeyNotFoundException>(() => _sut.ChangeCallStatusAsync("caller", new CallStatusChangeRequest { CallSessionId = 7, NewStatus = "accepted" }));
    }

    [Fact]
    public async Task ChangeCallStatusAsync_RejectsNonParticipant()
    {
        _sessions.GetByIdAsync(7, Arg.Any<CancellationToken>()).Returns(Task.FromResult<CallSession?>(new CallSession { CallerId = "caller", CalleeId = "callee" }));

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _sut.ChangeCallStatusAsync("other", new CallStatusChangeRequest { CallSessionId = 7, NewStatus = "accepted" }));
    }

    [Theory]
    [InlineData("accepted", "active", true)]
    [InlineData("rejected", "rejected", false)]
    [InlineData("missed", "missed", false)]
    [InlineData("ended", "ended", false)]
    public async Task ChangeCallStatusAsync_UpdatesCallState(string newStatus, string expectedStatus, bool expectedActive)
    {
        var session = new CallSession { CallSessionId = 7, CallerId = "caller", CalleeId = "callee", IsActive = true };
        _sessions.GetByIdAsync(7, Arg.Any<CancellationToken>()).Returns(Task.FromResult<CallSession?>(session));

        var result = await _sut.ChangeCallStatusAsync("caller", new CallStatusChangeRequest { CallSessionId = 7, NewStatus = newStatus });

        Assert.Equal(expectedStatus, result);
        Assert.Equal(expectedActive, session.IsActive);
        await _sessions.Received(1).UpdateAsync(session, Arg.Any<CancellationToken>());
        await _unitOfWork.Received(1).SaveChangesAsync();
    }

    [Fact]
    public async Task ChangeCallStatusAsync_RejectsUnsupportedStatus()
    {
        _sessions.GetByIdAsync(7, Arg.Any<CancellationToken>()).Returns(Task.FromResult<CallSession?>(new CallSession { CallerId = "caller", CalleeId = "callee" }));

        await Assert.ThrowsAsync<InvalidOperationException>(() => _sut.ChangeCallStatusAsync("caller", new CallStatusChangeRequest { CallSessionId = 7, NewStatus = "unknown" }));
    }

    [Fact]
    public async Task StartCallAsync_RejectsCallingSelfBeforeDatabaseAccess()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => _sut.StartCallAsync("same-user", new StartCallRequest { CalleeId = "same-user" }));
    }

    [Fact]
    public async Task StartCallAsync_ThrowsWhenCalleeDoesNotExist()
    {
        using var context = CreateContext();
        var sessions = Substitute.For<ICallSessionRepository>();
        var sut = new CallService(_unitOfWork, context, Substitute.For<ICallParticipantRepository>(), sessions, Substitute.For<ICallSignalRepository>());

        await Assert.ThrowsAsync<KeyNotFoundException>(() => sut.StartCallAsync("caller", new StartCallRequest { CalleeId = "missing" }));
        await sessions.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
    }

    [Fact]
    public async Task StartCallAsync_CreatesCallAndParticipantsForExistingCallee()
    {
        using var context = CreateContext();
        context.Users.Add(new ApplicationUser
        {
            Id = "callee",
            UserName = "callee",
            NormalizedUserName = "CALLEE",
            Email = "callee@example.com",
            NormalizedEmail = "CALLEE@EXAMPLE.COM",
            SecurityStamp = "security"
        });
        await context.SaveChangesAsync();
        var sessions = Substitute.For<ICallSessionRepository>();
        var participants = Substitute.For<ICallParticipantRepository>();
        CallSession? created = null;
        sessions.AddAsync(Arg.Do<CallSession>(session => created = session), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult(call.Arg<CallSession>()));
        participants.AddRangeAsync(Arg.Any<IEnumerable<CallParticipant>>(), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
        var sut = new CallService(_unitOfWork, context, participants, sessions, Substitute.For<ICallSignalRepository>());

        await sut.StartCallAsync("caller", new StartCallRequest { CalleeId = "callee" });

        Assert.Equal("pending", created!.Status);
        Assert.Equal(2, created.Participants.Count);
        await participants.Received(1).AddRangeAsync(Arg.Is<IEnumerable<CallParticipant>>(items => items.Count() == 2), Arg.Any<CancellationToken>());
        await _unitOfWork.Received(1).SaveChangesAsync();
    }

    [Fact]
    public async Task AddSignalAsync_RejectsNonParticipant()
    {
        _sessions.GetByIdAsync(7, Arg.Any<CancellationToken>()).Returns(Task.FromResult<CallSession?>(new CallSession { CallerId = "caller", CalleeId = "callee" }));

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _sut.AddSignalAsync("other", new CallSignalRequest { CallSessionId = 7 }));
    }

    [Fact]
    public async Task AddSignalAsync_AddsSignalForParticipant()
    {
        _sessions.GetByIdAsync(7, Arg.Any<CancellationToken>()).Returns(Task.FromResult<CallSession?>(new CallSession { CallerId = "caller", CalleeId = "callee" }));
        var signals = (ICallSignalRepository)Substitute.For<ICallSignalRepository>();
        var sut = new CallService(_unitOfWork, null!, Substitute.For<ICallParticipantRepository>(), _sessions, signals);
        signals.AddAsync(Arg.Any<CallSignal>(), Arg.Any<CancellationToken>()).Returns(call => Task.FromResult(call.Arg<CallSignal>()));
        var request = new CallSignalRequest { CallSessionId = 7, ReceiverId = "callee", Type = "offer", Payload = "{}" };

        var result = await sut.AddSignalAsync("caller", request);

        Assert.Equal(7, result.CallSessionId);
        Assert.Equal("offer", result.Type);
        await _unitOfWork.Received(1).SaveChangesAsync();
    }

    [Fact]
    public async Task GetByIdAsync_ReturnsRepositorySession()
    {
        var session = new CallSession { CallSessionId = 7 };
        _sessions.GetByIdAsync(7, Arg.Any<CancellationToken>()).Returns(Task.FromResult<CallSession?>(session));

        Assert.Same(session, await _sut.GetByIdAsync(7));
    }

    private static EngConnectContext CreateContext() => new(new DbContextOptionsBuilder<EngConnectContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString())
        .Options);
}
