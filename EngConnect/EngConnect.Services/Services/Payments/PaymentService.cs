using EngConnect.Entities.Common;
using EngConnect.Entities.Entities;
using EngConnect.Repositories.Common;
using EngConnect.Repositories.Repositories.Courses;
using EngConnect.Repositories.Repositories.Enrollments;
using EngConnect.Repositories.Repositories.Orders;
using EngConnect.Repositories.Repositories.Payments;
using EngConnect.Repositories.Repositories.Payments.Filters;
using EngConnect.Services.DTOs.Payments;
using EngConnect.Services.Integrations.Payment;
using EngConnect.Services.Services.Outbox.Common;
using EngConnect.Services.Services.Payments.Filters;
using EngConnect.Services.Services.UserContext;
using Microsoft.Extensions.Logging;

namespace EngConnect.Services.Services.Payments
{
    public class PaymentService : IPaymentService
    {
        private readonly IUnitOfWork _context;
        private readonly IPaymentGatewayResolver _gatewayResolver;
        private readonly IUserContextService _userContext;
        private readonly IOrderRepository _orderRepository;
        private readonly IPaymentRepository _paymentRepository;
        private readonly IEnrolmentRepository _enrollmentRepository;
        private readonly ICourseRepository _courseRepository;
        private readonly IOutboxService _outboxService;
        private readonly ILogger<PaymentService> _logger;

        public PaymentService(
            IUnitOfWork context,
            IPaymentGatewayResolver gatewayResolver,
            IUserContextService userContext,
            IOrderRepository orderRepository,
            IPaymentRepository paymentRepository,
            IEnrolmentRepository enrolmentRepository,
            ICourseRepository courseRepository,
            IOutboxService outboxService,
            ILogger<PaymentService> logger)
        {
            _context = context;
            _gatewayResolver = gatewayResolver;
            _userContext = userContext;
            _orderRepository = orderRepository;
            _paymentRepository = paymentRepository;
            _enrollmentRepository = enrolmentRepository;
            _courseRepository = courseRepository;
            _outboxService = outboxService;
            _logger = logger;
        }

        public async Task<CreatePaymentLinkResponse> CreatePaymentLinkAsync(CreatePaymentLinkRequest request, CancellationToken cancellationToken = default)
        {
            if (request.Items == null || request.Items.Count == 0)
                throw new ArgumentException("At least one item is required.", nameof(request.Items));

            var courseIds = request.Items
                .Select(i => i.CourseId)
                .Where(id => id > 0)
                .Distinct()
                .ToList();

            if (courseIds.Count == 0)
                throw new ArgumentException("Each item must have a valid course.", nameof(request.Items));

            var learnerId = _userContext.GetCurrentUserId() ?? throw new UnauthorizedAccessException();
            var gateway = _gatewayResolver.Resolve(request.Gateway);

            var courses = await _courseRepository.GetByIdsAsync(courseIds, cancellationToken);
            var courseById = courses.ToDictionary(c => c.CourseId);
            var missing = courseIds.Where(id => !courseById.ContainsKey(id)).ToList();
            if (missing.Count > 0)
                throw new KeyNotFoundException($"Course(s) not found: {string.Join(", ", missing)}.");

            // Never trust FE price/sessions
            var catalogItems = new List<(Course Course, decimal Price, int Sessions)>();
            foreach (var courseId in courseIds)
            {
                var course = courseById[courseId];
                if (!course.IsActive || !string.Equals(course.Status, "approved", StringComparison.OrdinalIgnoreCase))
                    throw new ArgumentException($"Course {course.CourseId} is not available for purchase.", nameof(request.Items));

                if (course.Price <= 0)
                    throw new ArgumentException($"Course {course.CourseId} has an invalid price.", nameof(request.Items));

                if (course.TotalSessions <= 0)
                    throw new ArgumentException($"Course {course.CourseId} has no sessions.", nameof(request.Items));

                catalogItems.Add((course, course.Price, course.TotalSessions));
            }

            // Course.Price is the package price. Sessions are snapshotted for enrollment, not multiplied into amount.
            var lineItems = catalogItems.Select(i => new PaymentLineItem(
                Name: string.IsNullOrWhiteSpace(i.Course.Title) ? $"Course {i.Course.CourseId}" : i.Course.Title,
                Quantity: 1,
                UnitAmount: ToMinorUnits(i.Price)
            )).ToList();

            var amount = lineItems.Sum(i => i.UnitAmount * i.Quantity);
            if (amount <= 0)
                throw new ArgumentException("Payment amount must be greater than zero.", nameof(request.Items));

            var order = new Orders
            {
                LearnerId = learnerId,
                TotalAmount = catalogItems.Sum(i => i.Price),
                PaymentMethod = gateway.Name,
                Status = PaymentStatuses.Pending,
                Note = request.Note,
                CreatedAt = DateTime.UtcNow,
                CreateBy = learnerId
            };

            foreach (var item in catalogItems)
            {
                order.Orderitems.Add(new OrderItem
                {
                    CourseId = item.Course.CourseId,
                    Price = item.Price,
                    Sessions = item.Sessions
                });
            }

            // Start transaction
            await _context.BeginTransactionAsync();

            Payment payment;
            try
            {
                await _orderRepository.AddAsync(order);
                await _context.SaveChangesAsync();

                payment = new Payment
                {
                    OrderId = order.OrderId,
                    Amount = order.TotalAmount,
                    Status = PaymentStatuses.Pending,
                    Note = gateway.Name,
                    CreatedAt = DateTime.UtcNow,
                    CreateBy = learnerId,
                    IsActive = true
                };
                await _paymentRepository.AddAsync(payment);
                await _context.SaveChangesAsync();

                // Persist PayOS orderCode before the HTTP call
                payment.TransactionCode = payment.PaymentId.ToString();
                _paymentRepository.Update(payment);
                await _context.SaveChangesAsync();

                // End transaction
                await _context.CommitAsync();
            }
            catch
            {
                try
                {
                    await _context.RollbackAsync();
                }
                catch (Exception rollbackEx)
                {
                    _logger.LogError(rollbackEx, "Failed to rollback payment creation transaction. LearnerId={LearnerId}", learnerId);
                }

                throw;
            }
            

            var linkRequest = new PaymentLinkRequest(
                ReferenceId: payment.PaymentId,
                Amount: amount,
                Description: $"Payment for order #{order.OrderId}",
                ReturnUrl: request.ReturnUrlOverride,
                CancelUrl: request.CancelUrlOverride,
                Items: lineItems
            );

            PaymentLinkResult linkResult;
            try
            {
                linkResult = await gateway.CreatePaymentLinkAsync(linkRequest, cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(
                    ex,
                    "Payment link creation failed. Gateway={Gateway} OrderId={OrderId} PaymentId={PaymentId} LearnerId={LearnerId}",
                    gateway.Name,
                    order.OrderId,
                    payment.PaymentId,
                    learnerId);

                payment.Status = PaymentStatuses.Failed;
                order.Status = PaymentStatuses.Failed;
                _paymentRepository.Update(payment);
                _orderRepository.Update(order);
                await _context.SaveChangesAsync();
                throw;
            }

            if (string.IsNullOrWhiteSpace(linkResult.CheckoutUrl) || string.IsNullOrWhiteSpace(linkResult.TransactionCode))
            {
                _logger.LogError(
                    "Gateway returned incomplete payment link. Gateway={Gateway} OrderId={OrderId} PaymentId={PaymentId}",
                    gateway.Name,
                    order.OrderId,
                    payment.PaymentId);

                payment.Status = PaymentStatuses.Failed;
                order.Status = PaymentStatuses.Failed;
                _paymentRepository.Update(payment);
                _orderRepository.Update(order);
                await _context.SaveChangesAsync();
                throw new PaymentGatewayException(gateway.Name, "Payment gateway returned an incomplete checkout result.");
            }

            if (!string.Equals(payment.TransactionCode, linkResult.TransactionCode, StringComparison.Ordinal))
            {
                _logger.LogWarning(
                    "Gateway orderCode differed from PaymentId; keeping PaymentId as TransactionCode. Gateway={Gateway} PaymentId={PaymentId} GatewayOrderCode={GatewayOrderCode}",
                    gateway.Name,
                    payment.PaymentId,
                    linkResult.TransactionCode);
            }

            _logger.LogInformation(
                "Payment link created. Gateway={Gateway} OrderId={OrderId} PaymentId={PaymentId} TransactionCode={TransactionCode}",
                gateway.Name,
                order.OrderId,
                payment.PaymentId,
                payment.TransactionCode);

            return new CreatePaymentLinkResponse
            {
                OrderId = order.OrderId,
                PaymentId = payment.PaymentId,
                TransactionCode = payment.TransactionCode,
                CheckoutUrl = linkResult.CheckoutUrl
            };
        }

        public async Task<bool> HandleWebhookAsync(string gatewayName, string payload, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(payload))
            {
                _logger.LogWarning("Webhook payload was empty. Gateway={Gateway}", gatewayName);
                return false;
            }

            IPaymentGateway gateway;
            try
            {
                gateway = _gatewayResolver.Resolve(gatewayName);
            }
            catch (PaymentGatewayException ex)
            {
                _logger.LogWarning(ex, "Webhook received for unknown gateway {Gateway}", gatewayName);
                return false;
            }

            PaymentWebhookResult? webhook;
            try
            {
                webhook = await gateway.VerifyAndParseWebhookAsync(payload, cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Webhook parsing failed. Gateway={Gateway}", gateway.Name);
                return false;
            }

            if (webhook is null || string.IsNullOrWhiteSpace(webhook.TransactionCode))
            {
                _logger.LogWarning("Webhook could not be verified. Gateway={Gateway}", gateway.Name);
                return false;
            }

            return await ApplyWebhookAsync(gateway.Name, webhook, cancellationToken);
        }

        private async Task<bool> ApplyWebhookAsync(string gatewayName, PaymentWebhookResult webhook, CancellationToken cancellationToken)
        {
            await _context.BeginTransactionAsync();
            try
            {
                var payment = await _paymentRepository.GetByTransactionCodeForUpdateAsync(webhook.TransactionCode, cancellationToken);
                if (payment == null)
                {
                    _logger.LogWarning(
                        "Webhook ignored for unknown transaction. Gateway={Gateway} TransactionCode={TransactionCode}",
                        gatewayName,
                        webhook.TransactionCode);
                    await _context.CommitAsync();
                    return true;
                }

                // idempotency
                if (string.Equals(payment.Status, PaymentStatuses.Success, StringComparison.OrdinalIgnoreCase))
                {
                    _logger.LogInformation(
                        "Webhook ignored; payment already fulfilled. Gateway={Gateway} TransactionCode={TransactionCode} PaymentId={PaymentId}",
                        gatewayName,
                        webhook.TransactionCode,
                        payment.PaymentId);
                    await _context.CommitAsync();
                    return true;
                }

                if (webhook.Status == PaymentStatuses.Success) // already normalized
                {
                    var expectedAmount = ToMinorUnits(payment.Amount);
                    if (webhook.Amount is null || webhook.Amount.Value != expectedAmount)
                    {
                        _logger.LogError(
                            "Webhook amount mismatch; leaving payment pending. Gateway={Gateway} TransactionCode={TransactionCode} PaymentId={PaymentId} ExpectedAmount={ExpectedAmount} WebhookAmount={WebhookAmount}",
                            gatewayName,
                            webhook.TransactionCode,
                            payment.PaymentId,
                            expectedAmount,
                            webhook.Amount);
                        await _context.CommitAsync();
                        return true;
                    }

                    await FulfillSuccessfulPaymentAsync(gatewayName, payment, webhook, cancellationToken);
                }
                else if (webhook.Status is PaymentStatuses.Canceled or PaymentStatuses.Failed)
                {
                    payment.Status = webhook.Status;
                    payment.TransactionDate = DateTime.UtcNow;
                    payment.UpdateDate = DateTime.UtcNow;
                    AppendGatewayNote(payment, webhook);
                    _paymentRepository.Update(payment);

                    var order = await _orderRepository.GetByIdWithItemsAndCoursesAsync(payment.OrderId);
                    if (order != null)
                    {
                        order.Status = webhook.Status;
                        order.UpdateDate = DateTime.UtcNow;
                        _orderRepository.Update(order);
                    }

                    await _context.SaveChangesAsync();
                }

                await _context.CommitAsync();

                _logger.LogInformation(
                    "Webhook applied. Gateway={Gateway} TransactionCode={TransactionCode} PaymentId={PaymentId} Status={Status}",
                    gatewayName,
                    webhook.TransactionCode,
                    payment.PaymentId,
                    webhook.Status);

                return true;
            }
            catch (Exception ex)
            {
                _logger.LogError(
                    ex,
                    "Webhook apply failed; rolling back. Gateway={Gateway} TransactionCode={TransactionCode}",
                    gatewayName,
                    webhook.TransactionCode);
                await _context.RollbackAsync();
                throw;
            }
        }

        // Fill data from webhook into payment + Enrollment creation
        private async Task FulfillSuccessfulPaymentAsync(
            string gatewayName,
            Payment payment,
            PaymentWebhookResult webhook,
            CancellationToken cancellationToken)
        {
            payment.Status = PaymentStatuses.Success;
            payment.TransactionDate = DateTime.UtcNow;
            payment.UpdateDate = DateTime.UtcNow;
            AppendGatewayNote(payment, webhook);
            _paymentRepository.Update(payment);

            var order = await _orderRepository.GetByIdWithItemsAndCoursesAsync(payment.OrderId);
            if (order == null)
            {
                _logger.LogError(
                    "Successful webhook had no order. Gateway={Gateway} PaymentId={PaymentId} OrderId={OrderId}",
                    gatewayName,
                    payment.PaymentId,
                    payment.OrderId);
                throw new InvalidOperationException($"Order {payment.OrderId} was not found for payment {payment.PaymentId}.");
            }

            order.Status = PaymentStatuses.Success;
            order.UpdateDate = DateTime.UtcNow;
            _orderRepository.Update(order);

            // Enrollment
            // A crash before commit rolls everything back and PayOS retries the webhook
            foreach (var item in order.Orderitems)
            {
                var sessions = Math.Max(item.Sessions, 0);
                if (sessions <= 0)
                    sessions = Math.Max(item.Course?.TotalSessions ?? 0, 0);

                if (sessions <= 0)
                {
                    _logger.LogWarning(
                        "Skipping enrollment with no sessions. OrderId={OrderId} CourseId={CourseId}",
                        order.OrderId,
                        item.CourseId);
                    continue;
                }

                var existing = await _enrollmentRepository.GetByLearnerAndCourseAsync(order.LearnerId, item.CourseId, cancellationToken);
                if (existing != null)
                {
                    existing.SessionsPurchased += sessions;
                    existing.SessionsRemaining += sessions;
                    existing.Status = "active";
                    existing.UpdateDate = DateTime.UtcNow;
                    existing.UpdateBy = order.LearnerId;
                    _enrollmentRepository.Update(existing);
                    continue;
                }

                var enrollment = new Enrollment
                {
                    LearnerId = order.LearnerId,
                    CourseId = item.CourseId,
                    SessionsPurchased = sessions,
                    SessionsRemaining = sessions,
                    Status = "active",
                    Note = $"Order #{order.OrderId}",
                    CreatedAt = DateTime.UtcNow,
                    CreateBy = order.LearnerId
                };

                await _enrollmentRepository.CreateEnrollment(enrollment, cancellationToken);
            }

            var learnerEmail = order.Learner?.Email;
            if (!string.IsNullOrWhiteSpace(learnerEmail))
            {
                await _outboxService.EnqueueEmailAsync(
                    learnerEmail,
                    "Payment confirmed",
                    $"<p>Your payment for order #{order.OrderId} was successful.</p>",
                    cancellationToken);
            }

            await _context.SaveChangesAsync();
        }

        public async Task<PagedResult<PaymentAdminDto>> GetForAdminAsync(PaymentSearchFilter filter, CancellationToken cancellationToken = default)
        {
            var page = filter.PageNumber <= 0 ? 1 : filter.PageNumber;
            var size = filter.PageSize <= 0 ? 10 : Math.Min(filter.PageSize, 200);

            var parameters = new PaymentQueryParameters
            {
                Search = filter.Search,
                Status = filter.Status,
                FromDate = filter.FromDate,
                ToDate = filter.ToDate,
                SortBy = string.IsNullOrWhiteSpace(filter.SortBy) ? "createdAt" : filter.SortBy,
                SortDir = string.IsNullOrWhiteSpace(filter.SortDir) ? "desc" : filter.SortDir,
                PageNumber = page,
                PageSize = size
            };

            var (items, total) = await _paymentRepository.GetForAdminAsync(parameters, cancellationToken);

            var dtos = items.Select(p => new PaymentAdminDto
            {
                PaymentId = p.PaymentId,
                OrderId = p.OrderId,
                Amount = p.Amount,
                TransactionCode = p.TransactionCode,
                Status = p.Status,
                TransactionDate = p.TransactionDate,
                Note = p.Note,
                CreatedAt = p.CreatedAt,
                Order = new PaymentOrderSummaryDto
                {
                    OrderId = p.OrderId,
                    LearnerId = p.Order.LearnerId,
                    TotalAmount = p.Order.TotalAmount,
                    PaymentMethod = p.Order.PaymentMethod,
                    Status = p.Order.Status,
                    CreatedAt = p.Order.CreatedAt
                }
            }).ToList();

            return new PagedResult<PaymentAdminDto>
            {
                Items = dtos,
                TotalCount = total,
                PageNumber = page,
                PageSize = size
            };
        }

        private static void AppendGatewayNote(Payment payment, PaymentWebhookResult webhook)
        {
            if (string.IsNullOrWhiteSpace(webhook.GatewayReference) && string.IsNullOrWhiteSpace(webhook.PaymentLinkId))
                return;

            var suffix = string.Join(
                " ",
                new[]
                {
                    string.IsNullOrWhiteSpace(webhook.GatewayReference) ? null : $"ref={webhook.GatewayReference}",
                    string.IsNullOrWhiteSpace(webhook.PaymentLinkId) ? null : $"link={webhook.PaymentLinkId}"
                }.Where(s => s != null));

            if (string.IsNullOrWhiteSpace(suffix))
                return;

            var current = payment.Note ?? string.Empty;
            var separator = current.Length == 0 ? string.Empty : " ";
            var combined = current + separator + suffix;
            payment.Note = combined.Length <= 255 ? combined : combined[..255];
        }

        private static long ToMinorUnits(decimal amount)
        {
            return Convert.ToInt64(Math.Round(amount, 0, MidpointRounding.AwayFromZero));
        }
    }
}
