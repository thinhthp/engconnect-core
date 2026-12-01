using EngConnect.Entities.Entities;
using EngConnect.Repositories.Repositories.Outbox;
using EngConnect.Services.Services.Outbox.Common;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace EngConnect.Services.Tests.Services.Outbox;

public class OutboxProcessorServiceTests
{
    private readonly IOutboxMessageRepository _messages = Substitute.For<IOutboxMessageRepository>();
    private readonly IOutboxMessageHandler _handler = Substitute.For<IOutboxMessageHandler>();
    private readonly OutboxProcessorService _sut;

    public OutboxProcessorServiceTests()
    {
        _handler.EventType.Returns("email");
        _sut = new OutboxProcessorService(_messages, new[] { _handler }, Options.Create(new OutboxOptions
        {
            BatchSize = 0,
            ProcessingTimeoutSeconds = 0
        }), Substitute.For<ILogger<OutboxProcessorService>>());
    }

    [Fact]
    public async Task ProcessPendingAsync_ClaimsWithMinimumBatchAndTimeout()
    {
        _messages.ClaimPendingAsync(1, TimeSpan.FromSeconds(1), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<OutboxMessage>>(Array.Empty<OutboxMessage>()));

        await _sut.ProcessPendingAsync();

        await _messages.Received(1).ClaimPendingAsync(1, TimeSpan.FromSeconds(1), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ProcessPendingAsync_MarksHandledMessageProcessed()
    {
        var message = new OutboxMessage { Type = "EMAIL", Payload = "payload", AttemptCount = 1, MaxAttempts = 3 };
        _messages.ClaimPendingAsync(1, TimeSpan.FromSeconds(1), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<OutboxMessage>>(new[] { message }));
        _handler.HandleAsync("payload", Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);

        await _sut.ProcessPendingAsync();

        await _handler.Received(1).HandleAsync("payload", Arg.Any<CancellationToken>());
        await _messages.Received(1).MarkProcessedAsync(message, CancellationToken.None);
    }

    [Fact]
    public async Task ProcessPendingAsync_DeadLettersMessageWithoutHandler()
    {
        var message = new OutboxMessage { Type = "unknown", Payload = "payload" };
        _messages.ClaimPendingAsync(1, TimeSpan.FromSeconds(1), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<OutboxMessage>>(new[] { message }));

        await _sut.ProcessPendingAsync();

        await _messages.Received(1).MarkDeadLetteredAsync(message, Arg.Is<string>(error => error.Contains("No outbox handler")), CancellationToken.None);
    }

    [Fact]
    public async Task ProcessPendingAsync_SchedulesRetryAfterHandlerFailure()
    {
        var message = new OutboxMessage { Type = "email", Payload = "payload", AttemptCount = 1, MaxAttempts = 3 };
        _messages.ClaimPendingAsync(1, TimeSpan.FromSeconds(1), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<OutboxMessage>>(new[] { message }));
        _handler.HandleAsync("payload", Arg.Any<CancellationToken>()).Returns<Task>(_ => throw new InvalidOperationException("temporary failure"));

        await _sut.ProcessPendingAsync();

        await _messages.Received(1).MarkRetryAsync(message, Arg.Any<DateTime>(), "temporary failure", CancellationToken.None);
    }

    [Fact]
    public async Task ProcessPendingAsync_DeadLettersAfterMaximumAttempts()
    {
        var message = new OutboxMessage { Type = "email", Payload = "payload", AttemptCount = 3, MaxAttempts = 3 };
        _messages.ClaimPendingAsync(1, TimeSpan.FromSeconds(1), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<OutboxMessage>>(new[] { message }));
        _handler.HandleAsync("payload", Arg.Any<CancellationToken>()).Returns<Task>(_ => throw new InvalidOperationException("permanent failure"));

        await _sut.ProcessPendingAsync();

        await _messages.Received(1).MarkDeadLetteredAsync(message, "permanent failure", CancellationToken.None);
        await _messages.DidNotReceiveWithAnyArgs().MarkRetryAsync(default!, default, default, default);
    }

    [Fact]
    public async Task ProcessPendingAsync_PropagatesClaimFailures()
    {
        _messages.ClaimPendingAsync(1, TimeSpan.FromSeconds(1), Arg.Any<CancellationToken>())
            .Returns<Task<IReadOnlyList<OutboxMessage>>>(_ => throw new InvalidOperationException("claim failed"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => _sut.ProcessPendingAsync());
    }

    [Fact]
    public async Task ProcessPendingAsync_RetriesMessageWhenHandlerIsCancelled()
    {
        using var cancellation = new CancellationTokenSource();
        var message = new OutboxMessage { Type = "email", Payload = "payload", AttemptCount = 1, MaxAttempts = 3 };
        _messages.ClaimPendingAsync(1, TimeSpan.FromSeconds(1), cancellation.Token)
            .Returns(Task.FromResult<IReadOnlyList<OutboxMessage>>(new[] { message }));
        _handler.HandleAsync("payload", cancellation.Token).Returns<Task>(_ =>
        {
            cancellation.Cancel();
            throw new OperationCanceledException(cancellation.Token);
        });

        await _sut.ProcessPendingAsync(cancellation.Token);

        await _messages.Received(1).MarkRetryAsync(message, Arg.Any<DateTime>(), "Processing cancelled.", CancellationToken.None);
    }

    [Fact]
    public async Task ProcessPendingAsync_DoesNotProcessClaimedMessagesWhenAlreadyCancelled()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        var message = new OutboxMessage { Type = "email", Payload = "payload" };
        _messages.ClaimPendingAsync(1, TimeSpan.FromSeconds(1), cancellation.Token)
            .Returns(Task.FromResult<IReadOnlyList<OutboxMessage>>(new[] { message }));

        await _sut.ProcessPendingAsync(cancellation.Token);

        await _handler.DidNotReceiveWithAnyArgs().HandleAsync(default!, default);
    }
}
