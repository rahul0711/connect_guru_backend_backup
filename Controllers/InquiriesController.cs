using Connect_Guru.DTOs;
using Connect_Guru.Models;
using Connect_Guru.Repositories;
using Connect_Guru.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Connect_Guru.Controllers
{
    /// <summary>
    /// "Send Inquiry" from a business page, and the owner's "View Inquiries".
    /// The customer's phone/email are only shown to businesses on a paid plan (same rule as demand responses).
    /// </summary>
    [ApiController]
    public class InquiriesController : ControllerBase
    {
        private const int MaxInquiriesPerHourPerBusiness = 3;

        private readonly InquiryRepository _inquiries;
        private readonly BusinessRepository _businesses;
        private readonly PlanTierService _planTier;
        private readonly NotificationService _notifications;
        private readonly ILogger<InquiriesController> _logger;

        public InquiriesController(InquiryRepository inquiries, BusinessRepository businesses, PlanTierService planTier,
                                   NotificationService notifications, ILogger<InquiriesController> logger)
        {
            _inquiries = inquiries;
            _businesses = businesses;
            _planTier = planTier;
            _notifications = notifications;
            _logger = logger;
        }

        private static InquiryDto Map(BusinessInquiry i, bool contactLocked) => new()
        {
            InquiryId     = i.InquiryId,
            BusinessId    = i.BusinessId,
            BusinessName  = i.BusinessName,
            Message       = i.Message,
            Status        = i.Status,
            CreatedAt     = i.CreatedAt,
            UpdatedAt     = i.UpdatedAt,
            UserId        = i.UserId,
            UserName      = i.UserName,
            UserCity      = i.UserCity,
            UserPhone     = contactLocked ? null : i.UserPhone,
            UserEmail     = contactLocked ? null : i.UserEmail,
            ContactLocked = contactLocked
        };

        [HttpPost("api/businesses/{businessId:int}/inquiries")]
        [Authorize(Roles = "User,Business")]
        public async Task<IActionResult> Send(int businessId, [FromBody] CreateInquiryRequestDto dto)
        {
            if (!ModelState.IsValid || string.IsNullOrWhiteSpace(dto.Message))
                return BadRequest(ApiResponseDto.Fail("Please enter a message."));

            try
            {
                var userId = User.GetUserIdOrNull()!.Value;
                var business = await _businesses.GetBusinessByIdAsync(businessId);
                if (business == null || business.Status != "Approved")
                    return NotFound(ApiResponseDto.Fail("Business not found."));
                if (business.OwnerUserId == userId)
                    return BadRequest(ApiResponseDto.Fail("You cannot send an inquiry to your own business."));

                if (await _inquiries.CountRecentAsync(businessId, userId, 60) >= MaxInquiriesPerHourPerBusiness)
                    return StatusCode(StatusCodes.Status429TooManyRequests,
                        ApiResponseDto.Fail("You have sent several inquiries to this business recently. Please wait for a reply."));

                var id = await _inquiries.CreateAsync(businessId, userId, dto.Message.Trim());
                var created = await _inquiries.GetByIdAsync(id);

                await _notifications.NotifyAsync(business.OwnerUserId, "New inquiry 📩",
                    $"{created!.UserName} sent an inquiry to {business.BusinessName}.",
                    NotificationService.Types.Inquiry, "Inquiry", id);

                return StatusCode(StatusCodes.Status201Created,
                    ApiResponseDto<InquiryDto>.Ok(Map(created, contactLocked: false), "Inquiry sent. The business will contact you soon."));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error sending inquiry to business {Id}.", businessId);
                return StatusCode(StatusCodes.Status500InternalServerError, ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }

        /// <summary>Inquiries the caller has sent.</summary>
        [HttpGet("api/inquiries/my")]
        [Authorize(Roles = "User,Business")]
        public async Task<IActionResult> GetMine()
        {
            try
            {
                var list = await _inquiries.GetSentByUserAsync(User.GetUserIdOrNull()!.Value);
                return Ok(ApiResponseDto<List<InquiryDto>>.Ok(list.Select(i => Map(i, contactLocked: false)).ToList()));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error fetching sent inquiries.");
                return StatusCode(StatusCodes.Status500InternalServerError, ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }

        /// <summary>Inquiries received by the caller's business. Optional ?status=New|Read|Replied|Closed.</summary>
        [HttpGet("api/inquiries/received")]
        [Authorize(Roles = "Business")]
        public async Task<IActionResult> GetReceived([FromQuery] string? status)
        {
            try
            {
                var business = await _businesses.GetBusinessByOwnerIdAsync(User.GetUserIdOrNull()!.Value);
                if (business == null)
                    return NotFound(ApiResponseDto.Fail("You do not have a business registered."));

                var isPro = await _planTier.IsProBusinessAsync(business.BusinessId);
                var list = await _inquiries.GetReceivedByBusinessAsync(business.BusinessId, status);
                return Ok(ApiResponseDto<List<InquiryDto>>.Ok(list.Select(i => Map(i, contactLocked: !isPro)).ToList()));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error fetching received inquiries.");
                return StatusCode(StatusCodes.Status500InternalServerError, ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }

        /// <summary>Owner marks an inquiry Read / Replied / Closed.</summary>
        [HttpPatch("api/inquiries/{inquiryId:int}/status")]
        [Authorize(Roles = "Business")]
        public async Task<IActionResult> UpdateStatus(int inquiryId, [FromBody] UpdateInquiryStatusRequestDto dto)
        {
            if (!ModelState.IsValid)
                return BadRequest(ApiResponseDto.Fail("Status must be Read, Replied or Closed."));

            try
            {
                var business = await _businesses.GetBusinessByOwnerIdAsync(User.GetUserIdOrNull()!.Value);
                var inquiry = await _inquiries.GetByIdAsync(inquiryId);
                if (business == null || inquiry == null || inquiry.BusinessId != business.BusinessId)
                    return NotFound(ApiResponseDto.Fail("Inquiry not found."));
                if (inquiry.Status == "Closed")
                    return Conflict(ApiResponseDto.Fail("This inquiry is already closed."));

                await _inquiries.UpdateStatusAsync(inquiryId, dto.Status);
                return Ok(ApiResponseDto.Ok($"Inquiry marked as {dto.Status}."));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error updating inquiry {Id}.", inquiryId);
                return StatusCode(StatusCodes.Status500InternalServerError, ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }
    }
}
