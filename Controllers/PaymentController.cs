using Connect_Guru.Configuration;
using Connect_Guru.DTOs;
using Connect_Guru.Models;
using Connect_Guru.Repositories;
using Connect_Guru.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using System.Security.Claims;

namespace Connect_Guru.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    [Authorize]
    public class PaymentsController : ControllerBase
    {
        private readonly PaymentRepository _paymentRepository;
        private readonly SubscriptionRepository _subscriptionRepository;
        private readonly BusinessRepository _businessRepository;
        private readonly PlanRepository _planRepository;
        private readonly RazorpayService _razorpayService;
        private readonly RazorpaySettings _razorpaySettings;
        private readonly ILogger<PaymentsController> _logger;
        private readonly NotificationService _notifications;

        public PaymentsController(
            PaymentRepository paymentRepository,
            SubscriptionRepository subscriptionRepository,
            BusinessRepository businessRepository,
            PlanRepository planRepository,
            RazorpayService razorpayService,
            IOptions<RazorpaySettings> razorpaySettings,
            ILogger<PaymentsController> logger,
            NotificationService notifications)
        {
            _paymentRepository      = paymentRepository;
            _subscriptionRepository = subscriptionRepository;
            _businessRepository     = businessRepository;
            _planRepository         = planRepository;
            _razorpayService        = razorpayService;
            _razorpaySettings       = razorpaySettings.Value;
            _logger                  = logger;
            _notifications          = notifications;
        }

        private int GetUserIdFromToken()
        {
            var userIdClaim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            if (int.TryParse(userIdClaim, out int userId))
                return userId;
            throw new UnauthorizedAccessException("Invalid user token.");
        }

        /// <summary>CommissionAmount/NetAmount are computed here from config, never persisted (Payments has no column for them).</summary>
        private PaymentDto MapToDto(Payment p)
        {
            var commissionAmount = Math.Round(p.Amount * (_razorpaySettings.CommissionPercent / 100m), 2);
            return new PaymentDto
            {
                PaymentId            = p.PaymentId,
                BusinessId           = p.BusinessId,
                SubscriptionId       = p.SubscriptionId,
                Amount               = p.Amount,
                Currency             = p.Currency,
                PaymentGateway       = p.PaymentGateway,
                OrderId              = p.OrderId,
                PaymentIdFromGateway = p.PaymentIdFromGateway,
                Status               = p.Status,
                PaidAt               = p.PaidAt,
                CreatedAt            = p.CreatedAt,
                CommissionPercent    = _razorpaySettings.CommissionPercent,
                CommissionAmount     = commissionAmount,
                NetAmount            = p.Amount - commissionAmount
            };
        }

        // ────────────────────────────────────────────────────────────
        // BUSINESS ENDPOINTS
        // ────────────────────────────────────────────────────────────

        [HttpPost("verify")]
        [Authorize(Roles = "Business")]
        public async Task<IActionResult> VerifyPayment([FromBody] VerifyPaymentRequestDto dto)
        {
            if (!ModelState.IsValid)
                return BadRequest(ApiResponseDto.Fail("Invalid data provided."));

            try
            {
                var ownerId = GetUserIdFromToken();
                var business = await _businessRepository.GetBusinessByOwnerIdAsync(ownerId);
                if (business == null)
                    return NotFound(ApiResponseDto.Fail("You do not have a business registered."));

                var payment = await _paymentRepository.GetPaymentByOrderIdAsync(dto.RazorpayOrderId);
                if (payment == null)
                    return NotFound(ApiResponseDto.Fail("Payment order not found."));

                // Ownership check: the pending payment must belong to the caller's own business.
                // BusinessId is never accepted from the request body -- it's derived from the JWT above.
                if (payment.BusinessId != business.BusinessId)
                    return StatusCode(StatusCodes.Status403Forbidden,
                        ApiResponseDto.Fail("You do not have permission to verify this payment."));

                if (payment.Status != "Pending")
                    return Conflict(ApiResponseDto.Fail($"This payment is already '{payment.Status}'."));

                var isValidSignature = _razorpayService.VerifySignature(dto.RazorpayOrderId, dto.RazorpayPaymentId, dto.RazorpaySignature);

                if (!isValidSignature)
                {
                    await _paymentRepository.MarkPaymentFailedAsync(payment.PaymentId, dto.RazorpayPaymentId, dto.RazorpaySignature);
                    _logger.LogWarning("Razorpay signature verification failed for OrderId {OrderId}, BusinessId {BusinessId}.", dto.RazorpayOrderId, business.BusinessId);
                    return BadRequest(ApiResponseDto.Fail("Payment verification failed."));
                }

                var subscription = await _subscriptionRepository.GetSubscriptionByIdAsync(payment.SubscriptionId);
                if (subscription == null)
                    return NotFound(ApiResponseDto.Fail("Associated subscription not found."));

                var plan = await _planRepository.GetPlanByIdAsync(subscription.PlanId);
                if (plan == null)
                    return NotFound(ApiResponseDto.Fail("Associated plan not found."));

                var startDate = DateTime.UtcNow;
                var endDate   = startDate.AddDays(plan.DurationInDays);

                await _paymentRepository.MarkPaymentSuccessAndActivateSubscriptionAsync(
                    payment.PaymentId, dto.RazorpayPaymentId, dto.RazorpaySignature, DateTime.UtcNow,
                    subscription.SubscriptionId, business.BusinessId, startDate, endDate);

                var updatedPayment = await _paymentRepository.GetPaymentByIdAsync(payment.PaymentId);

                await _notifications.NotifyAsync(ownerId, "Payment successful 🎉",
                    $"Your payment of ₹{updatedPayment!.Amount:0.##} was received and your plan is now active.",
                    NotificationService.Types.Payment, "Payment", updatedPayment.PaymentId);

                return Ok(ApiResponseDto<PaymentDto>.Ok(MapToDto(updatedPayment!), "Payment verified and subscription activated successfully."));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error verifying payment.");
                return StatusCode(StatusCodes.Status500InternalServerError,
                    ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }

        [HttpGet("my")]
        [Authorize(Roles = "Business")]
        public async Task<IActionResult> GetMyPayments()
        {
            try
            {
                var ownerId = GetUserIdFromToken();
                var business = await _businessRepository.GetBusinessByOwnerIdAsync(ownerId);
                if (business == null)
                    return NotFound(ApiResponseDto.Fail("You do not have a business registered."));

                var payments = await _paymentRepository.GetPaymentsByBusinessIdAsync(business.BusinessId);
                var dtos = payments.Select(MapToDto).ToList();

                // Plan name per payment (Payment -> Subscription -> Plan), loaded once per plan.
                var subscriptions = (await _subscriptionRepository.GetSubscriptionsByBusinessIdAsync(business.BusinessId))
                    .ToDictionary(x => x.SubscriptionId, x => x.PlanId);
                var planNames = new Dictionary<int, string?>();
                foreach (var dto in dtos)
                {
                    if (!subscriptions.TryGetValue(dto.SubscriptionId, out var planId)) continue;
                    if (!planNames.TryGetValue(planId, out var name))
                        planNames[planId] = name = (await _planRepository.GetPlanByIdAsync(planId))?.PlanName;
                    dto.PlanName = name;
                }

                return Ok(ApiResponseDto<List<PaymentDto>>.Ok(dtos));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error fetching payment history.");
                return StatusCode(StatusCodes.Status500InternalServerError,
                    ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }

        // ────────────────────────────────────────────────────────────
        // ADMIN (absolute route -- matches the requested "/api/admin/..." shape)
        // ────────────────────────────────────────────────────────────

        [HttpGet("/api/admin/payments")]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> GetAllPaymentsForAdmin()
        {
            try
            {
                var payments = await _paymentRepository.GetAllPaymentsAsync();
                var dtos = payments.Select(MapToDto).ToList();

                return Ok(ApiResponseDto<List<PaymentDto>>.Ok(dtos));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error fetching all payments for admin.");
                return StatusCode(StatusCodes.Status500InternalServerError,
                    ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }
    }
}
