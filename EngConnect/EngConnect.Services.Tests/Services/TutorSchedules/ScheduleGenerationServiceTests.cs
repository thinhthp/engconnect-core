using EngConnect.Entities.Entities;
using EngConnect.Repositories.Common;
using EngConnect.Repositories.Repositories.TutorSchedules;
using EngConnect.Repositories.Repositories.TutorWeeklyAvailabilities;
using EngConnect.Services.Services.TutorSchedules;
using NSubstitute;

namespace EngConnect.Services.Tests.Services.TutorSchedules;

public class ScheduleGenerationServiceTests
{
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly ITutorWeeklyAvailabilityRepository _availability = Substitute.For<ITutorWeeklyAvailabilityRepository>();
    private readonly ITutorScheduleRepository _schedules = Substitute.For<ITutorScheduleRepository>();
    private readonly ScheduleGenerationService _sut;

    public ScheduleGenerationServiceTests()
    {
        _unitOfWork.SaveChangesAsync().Returns(Task.FromResult(1));
        _sut = new ScheduleGenerationService(_unitOfWork, _availability, _schedules);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task GenerateForTutorAsync_ReturnsZeroWhenWeeksAreNotPositive(int weeks)
    {
        Assert.Equal(0, await _sut.GenerateForTutorAsync("tutor", weeks));
        await _availability.DidNotReceiveWithAnyArgs().GetByTutorAsync(default!, default);
    }

    [Fact]
    public async Task GenerateForTutorAsync_ReturnsZeroWithoutAvailability()
    {
        _availability.GetByTutorAsync("tutor", Arg.Any<CancellationToken>()).Returns(Task.FromResult(new List<TutorWeeklyAvailability>()));

        Assert.Equal(0, await _sut.GenerateForTutorAsync("tutor", 1));
        await _unitOfWork.DidNotReceive().SaveChangesAsync();
    }

    [Fact]
    public async Task GenerateForTutorAsync_CreatesUnbookedSlotsForFutureAvailability()
    {
        var nextDay = DateTime.UtcNow.Date.AddDays(1);
        var weekday = (int)nextDay.DayOfWeek;
        _availability.GetByTutorAsync("tutor", Arg.Any<CancellationToken>()).Returns(Task.FromResult(new List<TutorWeeklyAvailability>
        {
            new() { AvailabilityId = 3, TutorId = "tutor", DayOfWeek = weekday, StartTime = new TimeOnly(9, 0), EndTime = new TimeOnly(10, 0) }
        }));
        _schedules.ExistsAsync("tutor", Arg.Any<DateTime>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(false));
        List<TutorSchedule>? added = null;
        _schedules.AddRangeAsync(Arg.Do<IEnumerable<TutorSchedule>>(slots => added = slots.ToList()), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);

        var count = await _sut.GenerateForTutorAsync("tutor", 1);

        Assert.Equal(1, count);
        var schedule = Assert.Single(added!);
        Assert.Equal("System", schedule.CreateBy);
        Assert.False(schedule.IsBooked);
        await _unitOfWork.Received(1).SaveChangesAsync();
    }

    [Fact]
    public async Task GenerateForAllTutorsAsync_ProcessesEveryTutorAndTotalsCreatedSlots()
    {
        _availability.GetDistinctTutorIdsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(new List<string> { "tutor-1", "tutor-2" }));
        _availability.GetByTutorAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(new List<TutorWeeklyAvailability>()));

        var result = await _sut.GenerateForAllTutorsAsync(2);

        Assert.Equal(0, result);
        await _availability.Received(1).GetByTutorAsync("tutor-1", Arg.Any<CancellationToken>());
        await _availability.Received(1).GetByTutorAsync("tutor-2", Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(2024, 1, 3, 10, 0, 2024, 1, 7, 23, 59)]   // Before Sunday 23:59 -> same Sunday
    [InlineData(2024, 1, 7, 23, 58, 2024, 1, 7, 23, 59)]  // Sunday 23:58 -> same Sunday
    [InlineData(2024, 1, 7, 23, 59, 2024, 1, 14, 23, 59)] // Exact Sunday 23:59 -> next Sunday (+7 days)
    [InlineData(2024, 1, 8, 0, 0, 2024, 1, 14, 23, 59)]   // After Sunday 23:59 -> next Sunday
    public void NextSundayAtUtc2359_ReturnsExpectedUtcSunday(
        int fromYear, int fromMonth, int fromDay, int fromHour, int fromMinute,
        int expectedYear, int expectedMonth, int expectedDay, int expectedHour, int expectedMinute)
    {
        var fromUtc = new DateTime(fromYear, fromMonth, fromDay, fromHour, fromMinute, 0, DateTimeKind.Utc);
        var expected = new DateTime(expectedYear, expectedMonth, expectedDay, expectedHour, expectedMinute, 0, DateTimeKind.Utc);

        var actual = WeeklyScheduleGenerationHostedService.NextSundayAtUtc2359(fromUtc);

        Assert.Equal(expected, actual);
        Assert.Equal(DateTimeKind.Utc, actual.Kind);
    }
}
