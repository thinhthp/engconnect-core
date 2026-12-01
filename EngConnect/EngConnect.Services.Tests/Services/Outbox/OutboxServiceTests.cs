using EngConnect.Entities.Entities;
using EngConnect.Repositories.Common;
using EngConnect.Repositories.Repositories.Outbox;
using EngConnect.Services.Services.Outbox.Common;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;
using System.Text.Json;

namespace EngConnect.Services.Tests.Services.Outbox;

public class OutboxServiceTests
{
    private readonly IOutboxMessageRepository _messages = Substitute.For<IOutboxMessageRepository>();
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly OutboxService _sut;

    public OutboxServiceTests()
    {
        _unitOfWork.SaveChangesAsync().Returns(Task.FromResult(1));
        _sut = new OutboxService(_messages, _unitOfWork, Options.Create(new OutboxOptions { MaxAttempts = 0 }), Substitute.For<ILogger<OutboxService>>());
    }

    [Theory]
    [InlineData("", "payload")]
    [InlineData("type", " ")]
    public async Task EnqueueAsync_RejectsMissingRequiredValues(string type, string payload)
    {
        await Assert.ThrowsAsync<ArgumentException>(() => _sut.EnqueueAsync(type, payload));
    }

    [Fact]
    public async Task EnqueueAsync_TrimsTypeAndEnforcesAtLeastOneAttempt()
    {
        OutboxMessage? saved = null;
        _messages.AddAsync(Arg.Do<OutboxMessage>(message => saved = message), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult(call.Arg<OutboxMessage>()));

        await _sut.EnqueueAsync(" notification ", "payload");

        Assert.Equal("notification", saved!.Type);
        Assert.Equal(1, saved.MaxAttempts);
        Assert.Equal(OutboxMessageStatuses.Pending, saved.Status);
        await _unitOfWork.Received(1).SaveChangesAsync();
    }

    [Fact]
    public async Task EnqueueEmailAsync_SerializesTrimmedRecipient()
    {
        OutboxMessage? saved = null;
        _messages.AddAsync(Arg.Do<OutboxMessage>(message => saved = message), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult(call.Arg<OutboxMessage>()));

        await _sut.EnqueueEmailAsync(" user@example.com ", "subject", "body");

        using var payload = JsonDocument.Parse(saved!.Payload);
        Assert.Equal("user@example.com", payload.RootElement.GetProperty("ToEmail").GetString());
        Assert.Equal(OutboxMessageTypes.Email, saved.Type);
    }

    [Theory]
    [InlineData(" ", "subject", "body")]
    [InlineData("user@example.com", " ", "body")]
    [InlineData("user@example.com", "subject", " ")]
    public async Task EnqueueEmailAsync_RejectsMissingEmailFields(string to, string subject, string body)
    {
        await Assert.ThrowsAsync<ArgumentException>(() => _sut.EnqueueEmailAsync(to, subject, body));
        await _messages.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
    }
}
