using Connect_Guru.DTOs;
using Connect_Guru.Models;
using Connect_Guru.Repositories;
using Connect_Guru.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;

namespace Connect_Guru.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    [Authorize]
    public class SubscriptionsController : ControllerBase
    {
        private readonly SubscriptionRepository _subscriptionRepository;
        private readonly PlanRepository _planRepository;
        private readonly BusinessRepository _businessRepository;
        private readonly RazorpayService _razorpayService;
        private readonly ILogger<SubscriptionsController> _logger;

        public SubscriptionsController(
            SubscriptionRepository subscriptionRepository,
            PlanRepository planRepository,
            BusinessRepository businessRepository,
            RazorpayService razorpayService,
            ILogger<SubscriptionsController> logger)
        {
            _subscriptionRepository = subscriptionRepository;
            _planRepository         = planRepository;
            _businessRepository     = businessRepository;
            _razorpayService        = razorpayService;
            _logger                  = logger;
        }

        private int GetUserIdFromToken()
        {
            var userIdClaim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            if (int.TryParse(userIdClaim, out int userId))
                return userId;
            throw new UnauthorizedAccessException("Invalid user token.");
        }

        private static SubscriptionDto MapToDto(BusinessSubscription sub, Plan plan)
        {
            return new SubscriptionDto
            {
                SubscriptionId = sub.SubscriptionId,
                BusinessId     = sub.BusinessId,
                PlanId         = sub.PlanId,
                PlanName       = plan.PlanName,
                PlanPrice      = plan.Price,
                StartDate      = sub.StartDate,
                EndDate        = sub.EndDate,
                Status         = sub.Status,
                CreatedAt      = sub.CreatedAt,
                UpdatedAt      = sub.UpdatedAt
            };
        }

        private async Task<SubscriptionDto> ComposeSubscriptionDtoAsync(BusinessSubscription sub)
        {
            var plan = await _planRepository.GetPlanByIdAsync(sub.PlanId);
            // PlanId on a subscription is only ever set from a Plan that was validated to exist at creation time.
            return MapToDto(sub, plan!);
        }

        // ────────────────────────────────────────────────────────────
        // BUSINESS ENDPOINTS
        // ────────────────────────────────────────────────────────────

        [HttpPost("choose")]
        [Authorize(Roles = "Business")]
        public async Task<IActionResult> ChoosePlan([FromBody] ChoosePlanRequestDto dto)
        {
            if (!ModelState.IsValid)
                return BadRequest(ApiResponseDto.Fail("Invalid data provided."));

            try
            {
                var ownerId = GetUserIdFromToken();
                var business = await _businessRepository.GetBusinessByOwnerIdAsync(ownerId);
                if (business == null)
                    return NotFound(ApiResponseDto.Fail("You do not have a business registered."));

                var plan = await _planRepository.GetPlanByIdAsync(dto.PlanId);
                if (plan == null || !plan.IsActive)
                    return BadRequest(ApiResponseDto.Fail("Selected plan is invalid or inactive."));

                // Re-choosing the exact same plan you're already on is a no-op -- return the existing subscription.
                // Choosing a DIFFERENT plan while one is active is an upgrade/downgrade, and falls through to the
                // branches below, which supersede (cancel) the old Active subscription once the new one takes effect.
                var existingActive = await _subscriptionRepository.GetActiveSubscriptionByBusinessIdAsync(business.BusinessId);
                if (existingActive != null && existingActive.PlanId == plan.PlanId)
                {
                    return Ok(ApiResponseDto<ChoosePlanResponseDto>.Ok(new ChoosePlanResponseDto
                    {
                        Subscription  = await ComposeSubscriptionDtoAsync(existingActive),
                        RazorpayOrder = null
                    }, "You already have an active subscription on this plan."));
                }

                if (plan.Price == 0)
                {
                    // FREE PLAN -- no payment required, active immediately.
                    var now = DateTime.UtcNow;
                    var newSub = new BusinessSubscription
                    {
                        BusinessId = business.BusinessId,
                        PlanId     = plan.PlanId,
                        StartDate  = now,
                        EndDate    = now.AddDays(plan.DurationInDays),
                        Status     = "Active"
                    };

                    newSub.SubscriptionId = await _subscriptionRepository.CreateActiveSubscriptionAsync(newSub);

                    return StatusCode(StatusCodes.Status201Created, ApiResponseDto<ChoosePlanResponseDto>.Ok(new ChoosePlanResponseDto
                    {
                        Subscription  = MapToDto(newSub, plan),
                        RazorpayOrder = null
                    }, "Free plan activated successfully."));
                }

                // PAID PLAN -- requires an Approved business and a Razorpay order.
                if (business.Status != "Approved")
                    return StatusCode(StatusCodes.Status403Forbidden,
                        ApiResponseDto.Fail("Your business must be approved before purchasing a paid plan."));

                RazorpayOrderResult order;
                try
                {
                    var receipt = $"sub_biz{business.BusinessId}_{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}";
                    order = await _razorpayService.CreateOrderAsync(plan.Price, receipt);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Razorpay order creation failed for business {BusinessId}, plan {PlanId}.", business.BusinessId, plan.PlanId);
                    return StatusCode(StatusCodes.Status502BadGateway,
                        ApiResponseDto.Fail("Could not initiate payment with Razorpay. Please try again."));
                }

                var startNow = DateTime.UtcNow;
                var pendingSub = new BusinessSubscription
                {
                    BusinessId = business.BusinessId,
                    PlanId     = plan.PlanId,
                    StartDate  = startNow,                              // placeholder -- overwritten on successful verification
                    EndDate    = startNow.AddDays(plan.DurationInDays), // placeholder -- overwritten on successful verification
                    Status     = "Pending"
                };

                var pendingPayment = new Payment
                {
                    BusinessId     = business.BusinessId,
                    Amount         = plan.Price,
                    Currency       = "INR",
                    PaymentGateway = "Razorpay",
                    OrderId        = order.OrderId,
                    Status         = "Pending"
                };

                var (subscriptionId, _) = await _subscriptionRepository.CreatePendingSubscriptionWithPaymentAsync(pendingSub, pendingPayment);
                pendingSub.SubscriptionId = subscriptionId;

                return StatusCode(StatusCodes.Status201Created, ApiResponseDto<ChoosePlanResponseDto>.Ok(new ChoosePlanResponseDto
                {
                    Subscription = MapToDto(pendingSub, plan),
                    RazorpayOrder = new RazorpayOrderInfoDto
                    {
                        OrderId       = order.OrderId,
                        KeyId         = _razorpayService.PublicKeyId,
                        AmountInPaise = order.AmountInPaise,
                        Currency      = order.Currency,
                        PlanName      = plan.PlanName
                    }
                }, "Complete payment to activate your subscription."));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error choosing plan.");
                return StatusCode(StatusCodes.Status500InternalServerError,
                    ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }

        [HttpGet("my")]
        [Authorize(Roles = "Business")]
        public async Task<IActionResult> GetMySubscription()
        {
            try
            {
                var ownerId = GetUserIdFromToken();
                var business = await _businessRepository.GetBusinessByOwnerIdAsync(ownerId);
                if (business == null)
                    return NotFound(ApiResponseDto.Fail("You do not have a business registered."));

                var sub = await _subscriptionRepository.GetActiveSubscriptionByBusinessIdAsync(business.BusinessId);
                if (sub == null)
                    return NotFound(ApiResponseDto.Fail("No active subscription found."));

                return Ok(ApiResponseDto<SubscriptionDto>.Ok(await ComposeSubscriptionDtoAsync(sub)));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error fetching current subscription.");
                return StatusCode(StatusCodes.Status500InternalServerError,
                    ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }

        [HttpGet("my/history")]
        [Authorize(Roles = "Business")]
        public async Task<IActionResult> GetMySubscriptionHistory()
        {
            try
            {
                var ownerId = GetUserIdFromToken();
                var business = await _businessRepository.GetBusinessByOwnerIdAsync(ownerId);
                if (business == null)
                    return NotFound(ApiResponseDto.Fail("You do not have a business registered."));

                var subs = await _subscriptionRepository.GetSubscriptionsByBusinessIdAsync(business.BusinessId);

                var dtos = new List<SubscriptionDto>();
                foreach (var sub in subs)
                    dtos.Add(await ComposeSubscriptionDtoAsync(sub));

                return Ok(ApiResponseDto<List<SubscriptionDto>>.Ok(dtos));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error fetching subscription history.");
                return StatusCode(StatusCodes.Status500InternalServerError,
                    ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }

        // ────────────────────────────────────────────────────────────
        // ADMIN (absolute route -- matches the requested "/api/admin/..." shape)
        // ────────────────────────────────────────────────────────────

        [HttpGet("/api/admin/subscriptions")]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> GetAllSubscriptionsForAdmin()
        {
            try
            {
                var subs = await _subscriptionRepository.GetAllSubscriptionsAsync();

                var dtos = new List<SubscriptionDto>();
                foreach (var sub in subs)
                    dtos.Add(await ComposeSubscriptionDtoAsync(sub));

                return Ok(ApiResponseDto<List<SubscriptionDto>>.Ok(dtos));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error fetching all subscriptions for admin.");
                return StatusCode(StatusCodes.Status500InternalServerError,
                    ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }
    }
}
