using EngConnect.Entities.Entities;
using EngConnect.Repositories.Common;
using EngConnect.Repositories.Repositories.TutorSchedules;
using EngConnect.Services.Services.TutorSchedules;
using NSubstitute;

namespace EngConnect.Services.Tests.Services.TutorSchedules;

public class TutorScheduleServiceTests
{
    private readonly ITutorScheduleRepository _schedules = Substitute.For<ITutorScheduleRepository>();
    private readonly TutorScheduleService _sut;

    public TutorScheduleServiceTests()
    {
        _sut = new TutorScheduleService(Substitute.For<IUnitOfWork>(), _schedules);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public async Task GetByTutorAsync_RejectsMissingTutorId(string tutorId)
    {
        await Assert.ThrowsAsync<ArgumentException>(() => _sut.GetByTutorAsync(tutorId));
    }

    [Fact]
    public async Task GetByTutorAsync_RejectsInvalidDateRange()
    {
        var date = DateTime.UtcNow;

        await Assert.ThrowsAsync<ArgumentException>(() => _sut.GetByTutorAsync("tutor", date, date));
    }

    [Fact]
    public async Task GetByTutorAsync_MapsActiveSchedulesInStartOrder()
    {
        var from = DateTime.UtcNow;
        var first = new TutorSchedule { ScheduleId = 2, StartTime = from.AddHours(2), EndTime = from.AddHours(3), IsActive = true };
        var second = new TutorSchedule { ScheduleId = 1, StartTime = from.AddHours(1), EndTime = from.AddHours(2), IsActive = true };
        var inactive = new TutorSchedule { ScheduleId = 3, StartTime = from, EndTime = from.AddHours(1), IsActive = false };
        _schedules.GetRangeByTutorAsync("tutor", Arg.Any<DateTime>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new List<TutorSchedule> { first, inactive, second }));

        var result = await _sut.GetByTutorAsync("tutor", from, from.AddDays(1));

        Assert.Equal(new[] { 1, 2 }, result.Select(slot => slot.ScheduleId));
    }

    [Fact]
    public async Task GetByTutorAsync_DefaultsFromAndToWhenOmitted()
    {
        _schedules.GetRangeByTutorAsync("tutor", Arg.Any<DateTime>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new List<TutorSchedule>()));

        await _sut.GetByTutorAsync("tutor");
    }
}
