using EngConnect.Entities.Entities;
using EngConnect.Repositories.Common;
using EngConnect.Repositories.Repositories.Chat;
using EngConnect.Services.Services.Chat;
using NSubstitute;

namespace EngConnect.Services.Tests.Services.Chat;

public class ChatServiceTests
{
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly IChatThreadRepository _threads = Substitute.For<IChatThreadRepository>();
    private readonly IChatParticipantRepository _participants = Substitute.For<IChatParticipantRepository>();
    private readonly IChatMessageRepository _messages = Substitute.For<IChatMessageRepository>();
    private readonly ChatService _sut;

    public ChatServiceTests()
    {
        _unitOfWork.SaveChangesAsync().Returns(Task.FromResult(1));
        _sut = new ChatService(_unitOfWork, _threads, _participants, _messages);
    }

    [Fact]
    public async Task GetOrCreateDirectThreadAsync_RejectsSelfChat()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => _sut.GetOrCreateDirectThreadAsync("user", "user"));
    }

    [Fact]
    public async Task GetOrCreateDirectThreadAsync_ReturnsExistingThreadWithoutWrites()
    {
        var thread = new ChatThread { ThreadId = 4 };
        _threads.GetDirectThreadForUsersAsync("user-1", "user-2", Arg.Any<CancellationToken>()).Returns(Task.FromResult<ChatThread?>(thread));

        Assert.Same(thread, await _sut.GetOrCreateDirectThreadAsync("user-1", "user-2"));
        await _unitOfWork.DidNotReceive().SaveChangesAsync();
    }

    [Fact]
    public async Task GetOrCreateDirectThreadAsync_CreatesThreadAndParticipantsWhenMissing()
    {
        _threads.GetDirectThreadForUsersAsync("user-1", "user-2", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<ChatThread?>(null));
        _threads.AddAsync(Arg.Any<ChatThread>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult(call.Arg<ChatThread>()));
        _participants.AddRangeAsync(Arg.Any<IEnumerable<ChatParticipant>>(), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);

        var thread = await _sut.GetOrCreateDirectThreadAsync("user-1", "user-2");

        Assert.False(thread.IsGroup);
        Assert.Equal("user-1", thread.CreateBy);
        await _participants.Received(1).AddRangeAsync(
            Arg.Is<IEnumerable<ChatParticipant>>(items => items.Count() == 2),
            Arg.Any<CancellationToken>());
        await _unitOfWork.Received(2).SaveChangesAsync();
    }

    [Fact]
    public async Task SendMessageAsync_RejectsBlankContent()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => _sut.SendMessageAsync(2, "user", " "));
        await _participants.DidNotReceiveWithAnyArgs().IsParticipantAsync(default, default!);
    }

    [Fact]
    public async Task SendMessageAsync_RejectsNonParticipant()
    {
        _participants.IsParticipantAsync(2, "user", Arg.Any<CancellationToken>()).Returns(Task.FromResult(false));

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _sut.SendMessageAsync(2, "user", "hello"));
    }

    [Fact]
    public async Task SendMessageAsync_UsesTextForNullContentTypeAndPersists()
    {
        _participants.IsParticipantAsync(2, "user", Arg.Any<CancellationToken>()).Returns(Task.FromResult(true));
        ChatMessage? saved = null;
        _messages.AddAsync(Arg.Do<ChatMessage>(message => saved = message), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult(call.Arg<ChatMessage>()));

        var result = await _sut.SendMessageAsync(2, "user", "hello", null);

        Assert.Equal("text", result.ContentType);
        Assert.Equal("hello", saved!.Content);
        await _unitOfWork.Received(1).SaveChangesAsync();
    }

    [Fact]
    public async Task SetLastReadAsync_DoesNothingForNonParticipant()
    {
        _participants.GetAsync(1, "user", Arg.Any<CancellationToken>()).Returns(Task.FromResult<ChatParticipant?>(null));

        await _sut.SetLastReadAsync(1, "user", DateTime.UtcNow);

        await _unitOfWork.DidNotReceive().SaveChangesAsync();
    }

    [Fact]
    public async Task SetLastReadAsync_UpdatesParticipantReadTime()
    {
        var participant = new ChatParticipant { ThreadId = 1, UserId = "user" };
        var readAt = DateTime.UtcNow;
        _participants.GetAsync(1, "user", Arg.Any<CancellationToken>()).Returns(Task.FromResult<ChatParticipant?>(participant));
        _participants.UpdateAsync(participant, Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);

        await _sut.SetLastReadAsync(1, "user", readAt);

        Assert.Equal(readAt, participant.LastReadAt);
        await _participants.Received(1).UpdateAsync(participant, Arg.Any<CancellationToken>());
        await _unitOfWork.Received(1).SaveChangesAsync();
    }

    [Fact]
    public async Task GetMessagesAsync_ReturnsRepositoryResults()
    {
        var messages = (IReadOnlyList<ChatMessage>)new[] { new ChatMessage { ThreadId = 3, Content = "message" } };
        _messages.GetMessagesAsync(3, 10, null, Arg.Any<CancellationToken>()).Returns(Task.FromResult(messages));

        Assert.Same(messages, await _sut.GetMessagesAsync(3, 10));
    }

    [Fact]
    public async Task GetUserThreadsAsync_ReturnsRepositoryResults()
    {
        var threads = (IReadOnlyList<ChatThread>)new[] { new ChatThread { ThreadId = 3 } };
        _threads.GetUserThreadsAsync("user", Arg.Any<CancellationToken>()).Returns(Task.FromResult(threads));

        Assert.Same(threads, await _sut.GetUserThreadsAsync("user"));
    }
}
