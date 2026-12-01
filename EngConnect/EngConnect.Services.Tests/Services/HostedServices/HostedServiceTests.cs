using EngConnect.Services.Services.Outbox.Common;
using EngConnect.Services.Services.TutorSchedules;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace EngConnect.Services.Tests.Services.HostedServices;

public class HostedServiceTests
{
    [Fact]
    public async Task OutboxProcessorHostedService_StopsImmediatelyWhenCancellationIsRequested()
    {
        var sut = new OutboxProcessorHostedService(
            Substitute.For<IServiceScopeFactory>(),
            Options.Create(new OutboxOptions()),
            Substitute.For<ILogger<OutboxProcessorHostedService>>());
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await sut.StartAsync(cancellation.Token);
        await sut.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task OutboxProcessorHostedService_ResolvesScopedProcessorAndRunsTick()
    {
        var processor = Substitute.For<IOutboxProcessorService>();
        var processed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        processor.ProcessPendingAsync(Arg.Any<CancellationToken>()).Returns(_ =>
        {
            processed.TrySetResult();
            return Task.CompletedTask;
        });
        var provider = Substitute.For<IServiceProvider>();
        provider.GetService(typeof(IOutboxProcessorService)).Returns(processor);
        var scope = Substitute.For<IServiceScope>();
        scope.ServiceProvider.Returns(provider);
        var scopeFactory = Substitute.For<IServiceScopeFactory>();
        scopeFactory.CreateScope().Returns(scope);
        var sut = new OutboxProcessorHostedService(
            scopeFactory,
            Options.Create(new OutboxOptions { PollingIntervalSeconds = 1 }),
            Substitute.For<ILogger<OutboxProcessorHostedService>>());

        await sut.StartAsync(CancellationToken.None);
        await processed.Task.WaitAsync(TimeSpan.FromSeconds(3));
        await sut.StopAsync(CancellationToken.None);

        await processor.Received(1).ProcessPendingAsync(Arg.Any<CancellationToken>());
        scopeFactory.Received().CreateScope();
    }

    [Fact]
    public async Task OutboxProcessorHostedService_ContinuesAfterTickFailureAndStopsOnCancellation()
    {
        using var cancellation = new CancellationTokenSource();
        var processor = Substitute.For<IOutboxProcessorService>();
        var attempted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        processor.ProcessPendingAsync(Arg.Any<CancellationToken>()).Returns(call =>
        {
            attempted.TrySetResult();
            throw new InvalidOperationException("tick failed");
        });
        var scope = Substitute.For<IServiceScope>();
        var provider = Substitute.For<IServiceProvider>();
        provider.GetService(typeof(IOutboxProcessorService)).Returns(processor);
        scope.ServiceProvider.Returns(provider);
        var scopeFactory = Substitute.For<IServiceScopeFactory>();
        scopeFactory.CreateScope().Returns(scope);
        var sut = new OutboxProcessorHostedService(
            scopeFactory,
            Options.Create(new OutboxOptions { PollingIntervalSeconds = 1 }),
            Substitute.For<ILogger<OutboxProcessorHostedService>>());

        await sut.StartAsync(cancellation.Token);
        await attempted.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await Task.Delay(TimeSpan.FromMilliseconds(50));
        await sut.StopAsync(CancellationToken.None);

        await processor.Received(1).ProcessPendingAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task OutboxProcessorHostedService_ExitsWhenProcessorCancelsHostToken()
    {
        using var cancellation = new CancellationTokenSource();
        var processor = Substitute.For<IOutboxProcessorService>();
        processor.ProcessPendingAsync(Arg.Any<CancellationToken>()).Returns(call =>
        {
            cancellation.Cancel();
            throw new OperationCanceledException(call.Arg<CancellationToken>());
        });
        var scope = Substitute.For<IServiceScope>();
        var provider = Substitute.For<IServiceProvider>();
        provider.GetService(typeof(IOutboxProcessorService)).Returns(processor);
        scope.ServiceProvider.Returns(provider);
        var scopeFactory = Substitute.For<IServiceScopeFactory>();
        scopeFactory.CreateScope().Returns(scope);
        var sut = new OutboxProcessorHostedService(
            scopeFactory,
            Options.Create(new OutboxOptions { PollingIntervalSeconds = 1 }),
            Substitute.For<ILogger<OutboxProcessorHostedService>>());

        await sut.StartAsync(cancellation.Token);
        await sut.StopAsync(CancellationToken.None);

        await processor.Received(1).ProcessPendingAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task WeeklyScheduleGenerationHostedService_StopsImmediatelyWhenCancellationIsRequested()
    {
        var sut = new WeeklyScheduleGenerationHostedService(
            Substitute.For<ILogger<WeeklyScheduleGenerationHostedService>>(),
            Substitute.For<IServiceScopeFactory>());
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await sut.StartAsync(cancellation.Token);
        await sut.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task WeeklyScheduleGenerationHostedService_CancelsPendingDelayOnStop()
    {
        var sut = new WeeklyScheduleGenerationHostedService(
            Substitute.For<ILogger<WeeklyScheduleGenerationHostedService>>(),
            Substitute.For<IServiceScopeFactory>());

        await sut.StartAsync(CancellationToken.None);
        await sut.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task WeeklyScheduleGenerationHostedService_RunsGenerationAfterDelay()
    {
        using var cancellation = new CancellationTokenSource();
        var generation = Substitute.For<IScheduleGenerationService>();
        generation.GenerateForAllTutorsAsync(2, Arg.Any<CancellationToken>()).Returns(_ =>
        {
            cancellation.Cancel();
            return Task.FromResult(4);
        });
        var provider = Substitute.For<IServiceProvider>();
        provider.GetService(typeof(IScheduleGenerationService)).Returns(generation);
        var scope = Substitute.For<IServiceScope>();
        scope.ServiceProvider.Returns(provider);
        var scopeFactory = Substitute.For<IServiceScopeFactory>();
        scopeFactory.CreateScope().Returns(scope);
        var delays = 0;
        var sut = new WeeklyScheduleGenerationHostedService(
            Substitute.For<ILogger<WeeklyScheduleGenerationHostedService>>(),
            scopeFactory,
            (_, _) =>
            {
                delays++;
                return Task.CompletedTask;
            });

        await sut.StartAsync(cancellation.Token);
        await sut.StopAsync(CancellationToken.None);

        Assert.Equal(1, delays);
        await generation.Received(1).GenerateForAllTutorsAsync(2, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task WeeklyScheduleGenerationHostedService_ContinuesAfterGenerationFailure()
    {
        using var cancellation = new CancellationTokenSource();
        var generation = Substitute.For<IScheduleGenerationService>();
        var generationCalls = 0;
        generation.GenerateForAllTutorsAsync(2, Arg.Any<CancellationToken>()).Returns(_ =>
        {
            generationCalls++;
            if (generationCalls == 1)
            {
                return Task.FromException<int>(new InvalidOperationException("generation failed"));
            }

            cancellation.Cancel();
            return Task.FromResult(0);
        });
        var provider = Substitute.For<IServiceProvider>();
        provider.GetService(typeof(IScheduleGenerationService)).Returns(generation);
        var scope = Substitute.For<IServiceScope>();
        scope.ServiceProvider.Returns(provider);
        var scopeFactory = Substitute.For<IServiceScopeFactory>();
        scopeFactory.CreateScope().Returns(scope);
        var calls = 0;
        var sut = new WeeklyScheduleGenerationHostedService(
            Substitute.For<ILogger<WeeklyScheduleGenerationHostedService>>(),
            scopeFactory,
            (_, _) =>
            {
                calls++;
                return Task.CompletedTask;
            });

        await sut.StartAsync(cancellation.Token);
        await sut.StopAsync(CancellationToken.None);

        Assert.Equal(2, calls);
        await generation.Received(2).GenerateForAllTutorsAsync(2, Arg.Any<CancellationToken>());
    }
}
