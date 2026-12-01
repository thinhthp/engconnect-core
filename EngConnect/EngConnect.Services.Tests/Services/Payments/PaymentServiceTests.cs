using EngConnect.Repositories.Common;
using EngConnect.Repositories.Repositories.Courses;
using EngConnect.Repositories.Repositories.Enrollments;
using EngConnect.Repositories.Repositories.Orders;
using EngConnect.Repositories.Repositories.Payments;
using EngConnect.Entities.Entities;
using EngConnect.Services.DTOs.Payments;
using EngConnect.Services.Integrations.Payment;
using EngConnect.Services.Services.Outbox.Common;
using EngConnect.Services.Services.Payments;
using EngConnect.Services.Services.UserContext;
using Microsoft.Extensions.Logging;
using NSubstitute;

namespace EngConnect.Services.Tests.Services.Payments;

public class PaymentServiceTests
{
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly IPaymentGatewayResolver _gatewayResolver = Substitute.For<IPaymentGatewayResolver>();
    private readonly IUserContextService _user = Substitute.For<IUserContextService>();
    private readonly ICourseRepository _courses = Substitute.For<ICourseRepository>();
    private readonly IPaymentRepository _payments = Substitute.For<IPaymentRepository>();
    private readonly IOrderRepository _orders = Substitute.For<IOrderRepository>();
    private readonly IEnrolmentRepository _enrollments = Substitute.For<IEnrolmentRepository>();
    private readonly IOutboxService _outbox = Substitute.For<IOutboxService>();
    private readonly PaymentService _sut;

    public PaymentServiceTests()
    {
        _sut = new PaymentService(
            _unitOfWork,
            _gatewayResolver,
            _user,
            _orders,
            _payments,
            _enrollments,
            _courses,
            _outbox,
            Substitute.For<ILogger<PaymentService>>());
    }

    [Fact]
    public async Task CreatePaymentLinkAsync_RejectsEmptyItems()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => _sut.CreatePaymentLinkAsync(new CreatePaymentLinkRequest()));
    }

    [Fact]
    public async Task CreatePaymentLinkAsync_RejectsItemsWithoutPositiveCourseIds()
    {
        var request = new CreatePaymentLinkRequest { Items = new() { new() { CourseId = 0 } } };

        await Assert.ThrowsAsync<ArgumentException>(() => _sut.CreatePaymentLinkAsync(request));
    }

    [Fact]
    public async Task CreatePaymentLinkAsync_RequiresCurrentUser()
    {
        _user.GetCurrentUserId().Returns((string?)null);
        var request = new CreatePaymentLinkRequest { Items = new() { new() { CourseId = 5 } } };

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _sut.CreatePaymentLinkAsync(request));
    }

    [Fact]
    public async Task CreatePaymentLinkAsync_RejectsMissingCourse()
    {
        _user.GetCurrentUserId().Returns("learner");
        var gateway = Substitute.For<IPaymentGateway>();
        _gatewayResolver.Resolve("PAYOS").Returns(gateway);
        _courses.GetByIdsAsync(Arg.Any<IReadOnlyCollection<int>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<Course>>(Array.Empty<Course>()));

        await Assert.ThrowsAsync<KeyNotFoundException>(() => _sut.CreatePaymentLinkAsync(new CreatePaymentLinkRequest
        {
            Gateway = "PAYOS",
            Items = new() { new() { CourseId = 5 } }
        }));
    }

    [Fact]
    public async Task CreatePaymentLinkAsync_RejectsInactiveCourse()
    {
        _user.GetCurrentUserId().Returns("learner");
        _gatewayResolver.Resolve("PAYOS").Returns(Substitute.For<IPaymentGateway>());
        _courses.GetByIdsAsync(Arg.Any<IReadOnlyCollection<int>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<Course>>(new[] { new Course { CourseId = 5, IsActive = false, Status = "approved", Price = 10, TotalSessions = 1 } }));

        await Assert.ThrowsAsync<ArgumentException>(() => _sut.CreatePaymentLinkAsync(new CreatePaymentLinkRequest
        {
            Gateway = "PAYOS",
            Items = new() { new() { CourseId = 5 } }
        }));
    }

    [Fact]
    public async Task CreatePaymentLinkAsync_CreatesPaymentAndReturnsCheckoutLink()
    {
        _user.GetCurrentUserId().Returns("learner");
        var gateway = Substitute.For<IPaymentGateway>();
        gateway.Name.Returns("PAYOS");
        gateway.CreatePaymentLinkAsync(Arg.Any<PaymentLinkRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new PaymentLinkResult("https://checkout", "gateway-reference")));
        _gatewayResolver.Resolve("PAYOS").Returns(gateway);
        _courses.GetByIdsAsync(Arg.Any<IReadOnlyCollection<int>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<Course>>(new[]
            {
                new Course { CourseId = 5, Title = "Course", Price = 12.5m, TotalSessions = 4, Status = "approved", IsActive = true }
            }));
        _orders.AddAsync(Arg.Any<Orders>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            var order = call.Arg<Orders>();
            order.OrderId = 20;
            return Task.FromResult(order);
        });
        _payments.AddAsync(Arg.Any<Payment>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            var payment = call.Arg<Payment>();
            payment.PaymentId = 10;
            return Task.FromResult(payment);
        });

        var result = await _sut.CreatePaymentLinkAsync(new CreatePaymentLinkRequest
        {
            Gateway = "PAYOS",
            Items = new() { new() { CourseId = 5, Price = 1, Sessions = 1 } }
        });

        Assert.Equal(20, result.OrderId);
        Assert.Equal(10, result.PaymentId);
        Assert.Equal("10", result.TransactionCode);
        Assert.Equal("https://checkout", result.CheckoutUrl);
        await _unitOfWork.Received(1).CommitAsync();
    }

    [Fact]
    public async Task HandleWebhookAsync_AddsSessionsToExistingEnrollmentAndSkipsZeroSessionItem()
    {
        var gateway = CreateWebhookGateway(new PaymentWebhookResult("transaction", PaymentStatuses.Success, Amount: 10));
        _gatewayResolver.Resolve("PAYOS").Returns(gateway);
        var payment = new Payment { PaymentId = 12, OrderId = 20, Amount = 10, Status = PaymentStatuses.Pending };
        var existing = new Enrollment { LearnerId = "learner", CourseId = 3, SessionsPurchased = 2, SessionsRemaining = 1 };
        var order = new Orders
        {
            OrderId = 20,
            LearnerId = "learner",
            Orderitems = new List<OrderItem>
            {
                new() { CourseId = 3, Sessions = 4 },
                new() { CourseId = 4, Sessions = 0, Course = new Course { TotalSessions = 0 } }
            }
        };
        _payments.GetByTransactionCodeForUpdateAsync("transaction", Arg.Any<CancellationToken>()).Returns(Task.FromResult<Payment?>(payment));
        _orders.GetByIdWithItemsAndCoursesAsync(20).Returns(Task.FromResult<Orders?>(order));
        _enrollments.GetByLearnerAndCourseAsync("learner", 3, Arg.Any<CancellationToken>()).Returns(Task.FromResult<Enrollment?>(existing));

        Assert.True(await _sut.HandleWebhookAsync("PAYOS", "valid"));

        Assert.Equal(6, existing.SessionsPurchased);
        Assert.Equal(5, existing.SessionsRemaining);
        Assert.Equal("active", existing.Status);
        _enrollments.Received(1).Update(existing);
        await _enrollments.DidNotReceiveWithAnyArgs().CreateEnrollment(default!, default);
        await _unitOfWork.Received(1).CommitAsync();
    }

    [Fact]
    public async Task HandleWebhookAsync_RollsBackWhenSuccessfulPaymentHasNoOrder()
    {
        var gateway = CreateWebhookGateway(new PaymentWebhookResult("transaction", PaymentStatuses.Success, Amount: 10));
        _gatewayResolver.Resolve("PAYOS").Returns(gateway);
        _payments.GetByTransactionCodeForUpdateAsync("transaction", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<Payment?>(new Payment { PaymentId = 12, OrderId = 20, Amount = 10, Status = PaymentStatuses.Pending }));
        _orders.GetByIdWithItemsAndCoursesAsync(20).Returns(Task.FromResult<Orders?>(null));

        await Assert.ThrowsAsync<InvalidOperationException>(() => _sut.HandleWebhookAsync("PAYOS", "valid"));

        await _unitOfWork.Received(1).RollbackAsync();
    }

    [Fact]
    public async Task HandleWebhookAsync_ReturnsFalseWhenGatewayCannotParsePayload()
    {
        var gateway = Substitute.For<IPaymentGateway>();
        gateway.Name.Returns("PAYOS");
        gateway.VerifyAndParseWebhookAsync("invalid", Arg.Any<CancellationToken>())
            .Returns<Task<PaymentWebhookResult?>>(_ => throw new FormatException("invalid payload"));
        _gatewayResolver.Resolve("PAYOS").Returns(gateway);

        Assert.False(await _sut.HandleWebhookAsync("PAYOS", "invalid"));
    }

    [Fact]
    public async Task HandleWebhookAsync_FulfillsSuccessfulPaymentAndEnqueuesEmail()
    {
        var gateway = CreateWebhookGateway(new PaymentWebhookResult("transaction", PaymentStatuses.Success, Amount: 10, GatewayReference: "ref-1"));
        _gatewayResolver.Resolve("PAYOS").Returns(gateway);
        var payment = new Payment { PaymentId = 12, OrderId = 20, TransactionCode = "transaction", Amount = 10, Status = PaymentStatuses.Pending };
        var order = new Orders
        {
            OrderId = 20,
            LearnerId = "learner",
            Learner = new ApplicationUser { Email = "learner@example.com" },
            Orderitems = new List<OrderItem> { new() { CourseId = 3, Sessions = 5 } }
        };
        _payments.GetByTransactionCodeForUpdateAsync("transaction", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<Payment?>(payment));
        _orders.GetByIdWithItemsAndCoursesAsync(20).Returns(Task.FromResult<Orders?>(order));
        _enrollments.GetByLearnerAndCourseAsync("learner", 3, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<Enrollment?>(null));
        _enrollments.CreateEnrollment(Arg.Any<Enrollment>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult(call.Arg<Enrollment>()));
        _outbox.EnqueueEmailAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);

        Assert.True(await _sut.HandleWebhookAsync("PAYOS", "valid"));

        Assert.Equal(PaymentStatuses.Success, payment.Status);
        Assert.Contains("ref=ref-1", payment.Note);
        await _enrollments.Received(1).CreateEnrollment(Arg.Is<Enrollment>(item => item.SessionsPurchased == 5 && item.SessionsRemaining == 5), Arg.Any<CancellationToken>());
        await _outbox.Received(1).EnqueueEmailAsync("learner@example.com", "Payment confirmed", Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _unitOfWork.Received(1).CommitAsync();
    }

    [Fact]
    public async Task HandleWebhookAsync_ReturnsFalseForEmptyPayload()
    {
        Assert.False(await _sut.HandleWebhookAsync("gateway", " "));
    }

    [Fact]
    public async Task HandleWebhookAsync_ReturnsFalseForUnknownGateway()
    {
        _gatewayResolver.Resolve("missing").Returns<IPaymentGateway>(_ => throw new PaymentGatewayException("missing", "Unknown gateway"));

        Assert.False(await _sut.HandleWebhookAsync("missing", "payload"));
    }

    [Fact]
    public async Task GetForAdminAsync_NormalizesPagingAndMapsPaymentOrder()
    {
        _payments.GetForAdminAsync(Arg.Any<EngConnect.Repositories.Repositories.Payments.Filters.PaymentQueryParameters>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(((IReadOnlyList<EngConnect.Entities.Entities.Payment>)new List<EngConnect.Entities.Entities.Payment>
            {
                new()
                {
                    PaymentId = 4,
                    OrderId = 8,
                    Amount = 25,
                    Order = new EngConnect.Entities.Entities.Orders { OrderId = 8, LearnerId = "learner", TotalAmount = 25 }
                }
            }, 1)));

        var result = await _sut.GetForAdminAsync(new EngConnect.Services.Services.Payments.Filters.PaymentSearchFilter { PageNumber = 0, PageSize = 0 });

        Assert.Equal(1, result.PageNumber);
        Assert.Equal(10, result.PageSize);
        Assert.Equal(4, Assert.Single(result.Items).PaymentId);
    }

    [Fact]
    public async Task HandleWebhookAsync_CommitsUnknownTransactionWithoutFailing()
    {
        var gateway = Substitute.For<IPaymentGateway>();
        gateway.Name.Returns("PAYOS");
        gateway.VerifyAndParseWebhookAsync("valid", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<PaymentWebhookResult?>(new PaymentWebhookResult("transaction", "success", Amount: 100)));
        _gatewayResolver.Resolve("PAYOS").Returns(gateway);
        var payments = (IPaymentRepository)_payments;

        var result = await _sut.HandleWebhookAsync("PAYOS", "valid");

        Assert.True(result);
        await payments.Received(1).GetByTransactionCodeForUpdateAsync("transaction", Arg.Any<CancellationToken>());
        await _unitOfWork.Received(1).CommitAsync();
    }

    [Fact]
    public async Task HandleWebhookAsync_CommitsSuccessfulPaymentWhenAlreadyFulfilled()
    {
        var gateway = CreateWebhookGateway(new PaymentWebhookResult("transaction", "success", Amount: 100));
        _gatewayResolver.Resolve("PAYOS").Returns(gateway);
        _payments.GetByTransactionCodeForUpdateAsync("transaction", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<Payment?>(new Payment { PaymentId = 12, Status = "SUCCESS", Amount = 10 }));

        Assert.True(await _sut.HandleWebhookAsync("PAYOS", "valid"));

        await _orders.DidNotReceiveWithAnyArgs().GetByIdWithItemsAndCoursesAsync(default);
        await _unitOfWork.Received(1).CommitAsync();
    }

    [Fact]
    public async Task HandleWebhookAsync_LeavesPaymentPendingWhenAmountDoesNotMatch()
    {
        var gateway = CreateWebhookGateway(new PaymentWebhookResult("transaction", "success", Amount: 99));
        _gatewayResolver.Resolve("PAYOS").Returns(gateway);
        var payment = new Payment { PaymentId = 12, OrderId = 20, Status = "pending", Amount = 10 };
        _payments.GetByTransactionCodeForUpdateAsync("transaction", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<Payment?>(payment));

        Assert.True(await _sut.HandleWebhookAsync("PAYOS", "valid"));

        Assert.Equal("pending", payment.Status);
        _payments.DidNotReceive().Update(Arg.Any<Payment>());
        await _unitOfWork.Received(1).CommitAsync();
    }

    [Fact]
    public async Task HandleWebhookAsync_UpdatesPaymentAndOrderForFailedWebhook()
    {
        var gateway = CreateWebhookGateway(new PaymentWebhookResult("transaction", PaymentStatuses.Failed));
        _gatewayResolver.Resolve("PAYOS").Returns(gateway);
        var payment = new Payment { PaymentId = 12, OrderId = 20, Status = PaymentStatuses.Pending };
        var order = new Orders { OrderId = 20, Status = PaymentStatuses.Pending };
        _payments.GetByTransactionCodeForUpdateAsync("transaction", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<Payment?>(payment));
        _orders.GetByIdWithItemsAndCoursesAsync(20).Returns(Task.FromResult<Orders?>(order));

        Assert.True(await _sut.HandleWebhookAsync("PAYOS", "valid"));

        Assert.Equal(PaymentStatuses.Failed, payment.Status);
        Assert.Equal(PaymentStatuses.Failed, order.Status);
        _payments.Received(1).Update(payment);
        _orders.Received(1).Update(order);
        await _unitOfWork.Received(1).CommitAsync();
    }

    private static IPaymentGateway CreateWebhookGateway(PaymentWebhookResult result)
    {
        var gateway = Substitute.For<IPaymentGateway>();
        gateway.Name.Returns("PAYOS");
        gateway.VerifyAndParseWebhookAsync("valid", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<PaymentWebhookResult?>(result));
        return gateway;
    }
}
