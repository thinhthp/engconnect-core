using EngConnect.Entities.Entities;
using EngConnect.Repositories.Common;
using EngConnect.Repositories.Repositories.Modules;
using EngConnect.Services.DTOs.Modules;
using EngConnect.Services.Services.Modules;
using NSubstitute;

namespace EngConnect.Services.Tests.Services.Modules;

public class CourseModuleServiceTests
{
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly ICourseModuleRepository _modules = Substitute.For<ICourseModuleRepository>();
    private readonly CourseModuleService _sut;

    public CourseModuleServiceTests()
    {
        _unitOfWork.SaveChangesAsync().Returns(Task.FromResult(1));
        _sut = new CourseModuleService(_unitOfWork, _modules);
    }

    [Fact]
    public async Task CreateAsync_RejectsBlankTitle()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => _sut.CreateAsync(new CreateCourseModuleRequest { Title = " " }, "user"));
    }

    [Fact]
    public async Task CreateAsync_UsesNextPositionWhenNotSpecified()
    {
        _modules.GetNextPositionAsync(4).Returns(Task.FromResult(2));
        _modules.AddAsync(Arg.Any<CourseModule>(), Arg.Any<CancellationToken>()).Returns(call => Task.FromResult(call.Arg<CourseModule>()));

        var dto = await _sut.CreateAsync(new CreateCourseModuleRequest { CourseId = 4, Title = " Module " }, "author");

        Assert.Equal(2, dto.Position);
        Assert.Equal("Module", dto.Title);
        await _modules.DidNotReceive().ShiftPositionsUpFromAsync(Arg.Any<int>(), Arg.Any<int>());
        await _unitOfWork.Received(1).SaveChangesAsync();
    }

    [Fact]
    public async Task CreateAsync_ShiftsModulesForRequestedPosition()
    {
        _modules.ShiftPositionsUpFromAsync(4, 1).Returns(Task.CompletedTask);
        _modules.AddAsync(Arg.Any<CourseModule>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult(call.Arg<CourseModule>()));

        var result = await _sut.CreateAsync(new CreateCourseModuleRequest { CourseId = 4, Title = "First", Position = 1 }, "author");

        Assert.Equal(1, result.Position);
        await _modules.Received(1).ShiftPositionsUpFromAsync(4, 1);
    }

    [Fact]
    public async Task UpdateAsync_ReturnsNullWhenModuleIsMissing()
    {
        _modules.GetByIdAsync(10).Returns(Task.FromResult<CourseModule?>(null));

        Assert.Null(await _sut.UpdateAsync(10, new UpdateCourseModuleRequest(), "user"));
    }

    [Fact]
    public async Task GetByIdAsync_MapsExistingModule()
    {
        _modules.GetByIdAsync(10).Returns(Task.FromResult<CourseModule?>(new CourseModule { ModuleId = 10, CourseId = 4, Title = "Module" }));

        var result = await _sut.GetByIdAsync(10);

        Assert.Equal("Module", result!.Title);
    }

    [Fact]
    public async Task GetByCourseAsync_MapsRepositoryItems()
    {
        _modules.GetByCourseIdAsync(4).Returns(Task.FromResult<IReadOnlyList<CourseModule>>(new[]
        {
            new CourseModule { ModuleId = 10, CourseId = 4, Title = "Module" }
        }));

        var result = await _sut.GetByCourseAsync(4);

        Assert.Equal("Module", Assert.Single(result).Title);
    }

    [Fact]
    public async Task UpdateAsync_ReordersWhenPositionChanges()
    {
        var module = new CourseModule { ModuleId = 10, CourseId = 4, Position = 1, Title = "Old" };
        _modules.GetByIdAsync(10).Returns(Task.FromResult<CourseModule?>(module));
        _modules.GetByCourseIdAsync(4).Returns(Task.FromResult<IReadOnlyList<CourseModule>>(new[] { module, new CourseModule() }));

        var result = await _sut.UpdateAsync(10, new UpdateCourseModuleRequest { Title = "New", Position = 2 }, "editor");

        Assert.Equal(2, result!.Position);
        Assert.Equal("New", result.Title);
        await _modules.Received(1).ApplyReorderOnMoveAsync(4, 1, 2);
    }

    [Fact]
    public async Task UpdateAsync_UpdatesOptionalFieldsWhenProvided()
    {
        var module = new CourseModule { ModuleId = 10, CourseId = 4, Position = 1, Title = "Old", IsActive = true };
        _modules.GetByIdAsync(10).Returns(Task.FromResult<CourseModule?>(module));

        var result = await _sut.UpdateAsync(10, new UpdateCourseModuleRequest
        {
            Description = "Description",
            Note = "Note",
            IsActive = false
        }, "editor");

        Assert.Equal("Description", result!.Description);
        Assert.Equal("Note", result.Note);
        Assert.False(result.IsActive);
    }

    [Fact]
    public async Task DeleteAsync_RemovesAndPersistsExistingModule()
    {
        var module = new CourseModule { ModuleId = 6, CourseId = 3, Position = 2 };
        _modules.GetByIdAsync(6).Returns(Task.FromResult<CourseModule?>(module));

        Assert.True(await _sut.DeleteAsync(6, "user"));

        _modules.Received(1).Remove(module);
        await _modules.Received(1).ReorderAfterDeletionAsync(3, 2);
        await _unitOfWork.Received(1).SaveChangesAsync();
    }
}
