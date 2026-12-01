using EngConnect.Entities.Entities;
using EngConnect.Repositories.Common;
using EngConnect.Repositories.Repositories.Courses;
using EngConnect.Repositories.Repositories.Enrollments;
using EngConnect.Repositories.Repositories.Orders;
using EngConnect.Repositories.Repositories.Payments;
using EngConnect.Services.DTOs.Payments;
using EngConnect.Services.Integrations.Payment;
using EngConnect.Services.Services.Outbox.Common;
using EngConnect.Services.Services.Payments;
using EngConnect.Services.Services.UserContext;
using Microsoft.Extensions.Logging;
using NSubstitute;

namespace EngConnect.Services.Tests.Services.Payments;

public class PaymentLinkFailureTests
{
    [Theory]
    [InlineData(0, 4)]
    [InlineData(10, 0)]
    [InlineData(0.1, 4)]
    public async Task CreatePaymentLinkAsync_RejectsInvalidPriceOrSessions(decimal price, int sessions)
    {
        var fixture = new Fixture(new Course { CourseId = 3, IsActive = true, Status = "approved", Price = price, TotalSessions = sessions });

        await Assert.ThrowsAsync<ArgumentException>(() => fixture.Service.CreatePaymentLinkAsync(fixture.Request));
    }

    [Fact]
    public async Task CreatePaymentLinkAsync_MarksEntitiesFailedWhenGatewayThrows()
    {
        var fixture = new Fixture(new Course { CourseId = 3, IsActive = true, Status = "approved", Price = 10, TotalSessions = 4 });
        fixture.Gateway.CreatePaymentLinkAsync(Arg.Any<PaymentLinkRequest>(), Arg.Any<CancellationToken>())
            .Returns<Task<PaymentLinkResult>>(_ => throw new InvalidOperationException("gateway unavailable"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Service.CreatePaymentLinkAsync(fixture.Request));

        Assert.Equal(PaymentStatuses.Failed, fixture.Order!.Status);
        Assert.Equal(PaymentStatuses.Failed, fixture.Payment!.Status);
        fixture.Orders.Received(1).Update(fixture.Order);
        fixture.Payments.Received(2).Update(fixture.Payment);
    }

    [Fact]
    public async Task CreatePaymentLinkAsync_MarksEntitiesFailedWhenGatewayReturnsIncompleteLink()
    {
        var fixture = new Fixture(new Course { CourseId = 3, IsActive = true, Status = "approved", Price = 10, TotalSessions = 4 });
        fixture.Gateway.CreatePaymentLinkAsync(Arg.Any<PaymentLinkRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new PaymentLinkResult(" ", "transaction")));

        await Assert.ThrowsAsync<PaymentGatewayException>(() => fixture.Service.CreatePaymentLinkAsync(fixture.Request));

        Assert.Equal(PaymentStatuses.Failed, fixture.Order!.Status);
        Assert.Equal(PaymentStatuses.Failed, fixture.Payment!.Status);
    }

    [Fact]
    public async Task CreatePaymentLinkAsync_PropagatesCreationFailureEvenIfRollbackFails()
    {
        var fixture = new Fixture(new Course { CourseId = 3, IsActive = true, Status = "approved", Price = 10, TotalSessions = 4 });
        fixture.Orders.AddAsync(Arg.Any<Orders>(), Arg.Any<CancellationToken>())
            .Returns<Task<Orders>>(_ => throw new InvalidOperationException("database failure"));
        fixture.UnitOfWork.RollbackAsync().Returns<Task>(_ => throw new InvalidOperationException("rollback failure"));

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Service.CreatePaymentLinkAsync(fixture.Request));

        Assert.Equal("database failure", exception.Message);
        await fixture.UnitOfWork.Received(1).RollbackAsync();
    }

    private sealed class Fixture
    {
        public readonly IUnitOfWork UnitOfWork = Substitute.For<IUnitOfWork>();
        public readonly IOrderRepository Orders = Substitute.For<IOrderRepository>();
        public readonly IPaymentRepository Payments = Substitute.For<IPaymentRepository>();
        public readonly IPaymentGateway Gateway = Substitute.For<IPaymentGateway>();
        public Orders? Order;
        public Payment? Payment;
        public CreatePaymentLinkRequest Request { get; } = new() { Gateway = "PAYOS", Items = new() { new() { CourseId = 3 } } };
        public PaymentService Service { get; }

        public Fixture(Course course)
        {
            var resolver = Substitute.For<IPaymentGatewayResolver>();
            var user = Substitute.For<IUserContextService>();
            var courses = Substitute.For<ICourseRepository>();
            var enrollments = Substitute.For<IEnrolmentRepository>();
            user.GetCurrentUserId().Returns("learner");
            Gateway.Name.Returns("PAYOS");
            resolver.Resolve("PAYOS").Returns(Gateway);
            courses.GetByIdsAsync(Arg.Any<IReadOnlyCollection<int>>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult<IReadOnlyList<Course>>(new[] { course }));
            Orders.AddAsync(Arg.Any<Orders>(), Arg.Any<CancellationToken>()).Returns(call =>
            {
                Order = call.Arg<Orders>();
                Order.OrderId = 20;
                return Task.FromResult(Order);
            });
            Payments.AddAsync(Arg.Any<Payment>(), Arg.Any<CancellationToken>()).Returns(call =>
            {
                Payment = call.Arg<Payment>();
                Payment.PaymentId = 10;
                return Task.FromResult(Payment);
            });
            UnitOfWork.SaveChangesAsync().Returns(Task.FromResult(1));
            Service = new PaymentService(UnitOfWork, resolver, user, Orders, Payments, enrollments, courses,
                Substitute.For<IOutboxService>(), Substitute.For<ILogger<PaymentService>>());
        }
    }
}
