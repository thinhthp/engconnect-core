using EngConnect.Entities.Entities;
using EngConnect.Repositories.Common;
using EngConnect.Repositories.Repositories.Calls;
using EngConnect.Services.DTOs.Calls;
using EngConnect.Services.Services.Calls;
using Microsoft.AspNetCore.Http;
using NSubstitute;
using System.Reflection;
using System.Text;

namespace EngConnect.Services.Tests.Services.Calls;

public class CallRecordingServiceTests
{
    private readonly ICallSessionRepository _sessions = Substitute.For<ICallSessionRepository>();
    private readonly CallRecordingService _sut;

    public CallRecordingServiceTests()
    {
        _sut = new CallRecordingService(Substitute.For<IUnitOfWork>(), _sessions);
    }

    [Fact]
    public async Task UploadChunkAsync_ThrowsWhenSessionIsMissing()
    {
        _sessions.GetByIdAsync(2, Arg.Any<CancellationToken>()).Returns(Task.FromResult<CallSession?>(null));

        await Assert.ThrowsAsync<KeyNotFoundException>(() => _sut.UploadChunkAsync("user", new UploadCallChunkRequest { CallSessionId = 2 }));
    }

    [Fact]
    public async Task UploadChunkAsync_RejectsNonParticipantBeforeAccessingFile()
    {
        _sessions.GetByIdAsync(2, Arg.Any<CancellationToken>()).Returns(Task.FromResult<CallSession?>(new CallSession { CallerId = "caller", CalleeId = "callee" }));

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _sut.UploadChunkAsync("other", new UploadCallChunkRequest { CallSessionId = 2 }));
    }

    [Fact]
    public async Task CompleteRecordingAsync_RejectsNonParticipant()
    {
        _sessions.GetByIdAsync(2, Arg.Any<CancellationToken>()).Returns(Task.FromResult<CallSession?>(new CallSession { CallerId = "caller", CalleeId = "callee" }));

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _sut.CompleteRecordingAsync("other", new CompleteRecordingRequest { CallSessionId = 2 }));
    }

    [Fact]
    public async Task CompleteRecordingAsync_ThrowsWhenSessionIsMissing()
    {
        _sessions.GetByIdAsync(2, Arg.Any<CancellationToken>()).Returns(Task.FromResult<CallSession?>(null));

        await Assert.ThrowsAsync<KeyNotFoundException>(() => _sut.CompleteRecordingAsync("caller", new CompleteRecordingRequest { CallSessionId = 2 }));
    }

    [Fact]
    public async Task UploadChunkAndCompleteRecording_MergesChunksInFilenameOrder()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        SetStorageRoot(root);
        var session = new CallSession { CallSessionId = 2, CallerId = "caller", CalleeId = "callee" };
        _sessions.GetByIdAsync(2, Arg.Any<CancellationToken>()).Returns(Task.FromResult<CallSession?>(session));
        try
        {
            var firstFile = CreateFile("chunk", "first");
            await _sut.UploadChunkAsync("caller", new UploadCallChunkRequest { CallSessionId = 2, ChunkIndex = 2, File = firstFile });

            var secondFile = CreateFile("chunk.webm", "second");
            await _sut.UploadChunkAsync("caller", new UploadCallChunkRequest { CallSessionId = 2, ChunkIndex = 1, File = secondFile });

            var recordingPath = await _sut.CompleteRecordingAsync("caller", new CompleteRecordingRequest { CallSessionId = 2 });

            Assert.Equal("secondfirst", await File.ReadAllTextAsync(recordingPath));
            Assert.True(session.RecordingCompleted);
            await _sessions.Received(1).UpdateAsync(session, Arg.Any<CancellationToken>());
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task CompleteRecordingAsync_RejectsEmptyChunkDirectory()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "calls", "2", "chunks"));
        SetStorageRoot(root);
        _sessions.GetByIdAsync(2, Arg.Any<CancellationToken>()).Returns(Task.FromResult<CallSession?>(new CallSession { CallerId = "caller", CalleeId = "callee" }));
        try
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => _sut.CompleteRecordingAsync("caller", new CompleteRecordingRequest { CallSessionId = 2 }));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private void SetStorageRoot(string path) =>
        typeof(CallRecordingService).GetField("_rootStoragePath", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(_sut, path);

    private static IFormFile CreateFile(string fileName, string content)
    {
        var file = Substitute.For<IFormFile>();
        var bytes = Encoding.UTF8.GetBytes(content);
        file.FileName.Returns(fileName);
        file.CopyToAsync(Arg.Any<Stream>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            call.Arg<Stream>().Write(bytes);
            return Task.CompletedTask;
        });
        return file;
    }
}
