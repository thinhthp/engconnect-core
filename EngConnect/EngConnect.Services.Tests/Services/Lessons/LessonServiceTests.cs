using EngConnect.Entities.Entities;
using EngConnect.Repositories.Common;
using EngConnect.Repositories.Repositories.Lessons;
using EngConnect.Services.DTOs.Lessons;
using EngConnect.Services.Services.Lessons;
using NSubstitute;

namespace EngConnect.Services.Tests.Services.Lessons;

public class LessonServiceTests
{
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly ILessonRepository _lessons = Substitute.For<ILessonRepository>();
    private readonly LessonService _sut;

    public LessonServiceTests()
    {
        _unitOfWork.SaveChangesAsync().Returns(Task.FromResult(1));
        _sut = new LessonService(_unitOfWork, _lessons);
    }

    [Theory]
    [InlineData(0, "Lesson")]
    [InlineData(1, " ")]
    public async Task CreateAsync_RejectsInvalidRequest(int moduleId, string title)
    {
        await Assert.ThrowsAsync<ArgumentException>(() => _sut.CreateAsync(new CreateLessonRequest { ModuleId = moduleId, Title = title }, "user"));
    }

    [Fact]
    public async Task CreateAsync_UsesRequestedPositionAndShiftsExistingLessons()
    {
        _lessons.ShiftPositionsUpFromAsync(5, 2).Returns(Task.CompletedTask);
        Lesson? added = null;
        _lessons.AddAsync(Arg.Do<Lesson>(lesson => added = lesson), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult(call.Arg<Lesson>()));

        var dto = await _sut.CreateAsync(new CreateLessonRequest { ModuleId = 5, Title = " Lesson ", Position = 2 }, "author");

        Assert.Equal("Lesson", dto.Title);
        Assert.Equal(2, dto.Position);
        Assert.Equal("author", added!.CreateBy);
        await _lessons.Received(1).ShiftPositionsUpFromAsync(5, 2);
        await _unitOfWork.Received(1).SaveChangesAsync();
    }

    [Fact]
    public async Task CreateAsync_UsesNextPositionWhenPositionIsNotPositive()
    {
        _lessons.GetNextPositionAsync(5).Returns(Task.FromResult(4));
        _lessons.AddAsync(Arg.Any<Lesson>(), Arg.Any<CancellationToken>()).Returns(call => Task.FromResult(call.Arg<Lesson>()));

        var dto = await _sut.CreateAsync(new CreateLessonRequest { ModuleId = 5, Title = "Lesson", Position = 0 }, "author");

        Assert.Equal(4, dto.Position);
        await _lessons.DidNotReceive().ShiftPositionsUpFromAsync(Arg.Any<int>(), Arg.Any<int>());
    }

    [Fact]
    public async Task GetByIdAsync_ReturnsNullWhenMissing()
    {
        _lessons.GetByIdAsync(9).Returns(Task.FromResult<Lesson?>(null));

        Assert.Null(await _sut.GetByIdAsync(9));
    }

    [Fact]
    public async Task GetByModuleAsync_MapsLessons()
    {
        _lessons.GetByModuleIdAsync(5).Returns(Task.FromResult<IReadOnlyList<Lesson>>(new[]
        {
            new Lesson { LessonId = 3, ModuleId = 5, Title = "Lesson" }
        }));

        var result = await _sut.GetByModuleAsync(5);

        Assert.Equal("Lesson", Assert.Single(result).Title);
    }

    [Fact]
    public async Task UpdateAsync_ReordersWithinModuleAndUpdatesFields()
    {
        var lesson = new Lesson { LessonId = 3, ModuleId = 2, Position = 1, Title = "Old" };
        _lessons.GetByIdAsync(3).Returns(Task.FromResult<Lesson?>(lesson));
        _lessons.GetByModuleIdAsync(2).Returns(Task.FromResult<IReadOnlyList<Lesson>>(new[] { lesson, new Lesson(), new Lesson() }));

        var updated = await _sut.UpdateAsync(3, new UpdateLessonRequest { Title = " New ", Position = 3 }, "editor");

        Assert.Equal("New", updated!.Title);
        Assert.Equal(3, updated.Position);
        await _lessons.Received(1).ApplyReorderOnMoveAsync(2, 1, 3);
        _lessons.Received(1).Update(lesson);
    }

    [Fact]
    public async Task DeleteAsync_ReturnsFalseWhenLessonDoesNotExist()
    {
        _lessons.GetByIdAsync(9).Returns(Task.FromResult<Lesson?>(null));

        Assert.False(await _sut.DeleteAsync(9, "user"));
        await _unitOfWork.DidNotReceive().SaveChangesAsync();
    }

    [Fact]
    public async Task UpdateAsync_UpdatesFieldsWithoutChangingPosition()
    {
        var lesson = new Lesson { LessonId = 3, ModuleId = 2, Position = 1, Title = "Old" };
        _lessons.GetByIdAsync(3).Returns(Task.FromResult<Lesson?>(lesson));

        var result = await _sut.UpdateAsync(3, new UpdateLessonRequest { ContentUrl = "url", IsActive = false }, "editor");

        Assert.Equal("Old", result!.Title);
        Assert.Equal("url", result.ContentUrl);
        Assert.False(result.IsActive);
        Assert.Equal("editor", lesson.UpdateBy);
        await _lessons.DidNotReceive().ApplyReorderOnMoveAsync(Arg.Any<int>(), Arg.Any<int>(), Arg.Any<int>());
    }

    [Fact]
    public async Task UpdateAsync_UpdatesProvidedLessonMetadata()
    {
        var lesson = new Lesson { LessonId = 3, ModuleId = 2, Position = 1 };
        _lessons.GetByIdAsync(3).Returns(Task.FromResult<Lesson?>(lesson));
        var duration = TimeSpan.FromMinutes(30);

        var result = await _sut.UpdateAsync(3, new UpdateLessonRequest
        {
            LessonType = "video",
            Duration = duration,
            Note = "Updated note"
        }, "editor");

        Assert.Equal("video", result!.LessonType);
        Assert.Equal(duration, result.Duration);
        Assert.Equal("Updated note", result.Note);
    }

    [Fact]
    public async Task DeleteAsync_RemovesAndReordersExistingLesson()
    {
        var lesson = new Lesson { LessonId = 9, ModuleId = 2, Position = 3 };
        _lessons.GetByIdAsync(9).Returns(Task.FromResult<Lesson?>(lesson));

        Assert.True(await _sut.DeleteAsync(9, "editor"));

        _lessons.Received(1).Remove(lesson);
        await _lessons.Received(1).ReorderAfterDeletionAsync(2, 3);
        await _unitOfWork.Received(1).SaveChangesAsync();
    }
}
