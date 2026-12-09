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
    public class DemandResponsesController : ControllerBase
    {
        private readonly DemandResponseRepository _demandResponseRepository;
        private readonly DemandRepository _demandRepository;
        private readonly BusinessRepository _businessRepository;
        private readonly CategoryRepository _categoryRepository;
        private readonly SubscriptionRepository _subscriptionRepository;
        private readonly PlanRepository _planRepository;
        private readonly ILogger<DemandResponsesController> _logger;
        private readonly DemandSocialRepository _socialRepository;
        private readonly NotificationService _notifications;

        public DemandResponsesController(
            DemandResponseRepository demandResponseRepository,
            DemandRepository demandRepository,
            BusinessRepository businessRepository,
            CategoryRepository categoryRepository,
            SubscriptionRepository subscriptionRepository,
            PlanRepository planRepository,
            ILogger<DemandResponsesController> logger,
            DemandSocialRepository socialRepository,
            NotificationService notifications)
        {
            _demandResponseRepository = demandResponseRepository;
            _demandRepository         = demandRepository;
            _businessRepository       = businessRepository;
            _categoryRepository       = categoryRepository;
            _subscriptionRepository   = subscriptionRepository;
            _planRepository           = planRepository;
            _logger                    = logger;
            _socialRepository          = socialRepository;
            _notifications             = notifications;
        }

        private int GetUserIdFromToken()
        {
            var userIdClaim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            if (int.TryParse(userIdClaim, out int userId))
                return userId;
            throw new UnauthorizedAccessException("Invalid user token.");
        }

        /// <summary>Resolves the caller's own Business and requires it to be Approved. Returns an error result to short-circuit on, or the Business to proceed with.</summary>
        private async Task<(Business? Business, IActionResult? Error)> RequireApprovedBusinessAsync(int ownerId)
        {
            var business = await _businessRepository.GetBusinessByOwnerIdAsync(ownerId);
            if (business == null)
                return (null, NotFound(ApiResponseDto.Fail("You do not have a business registered.")));

            if (business.Status != "Approved")
                return (null, StatusCode(StatusCodes.Status403Forbidden,
                    ApiResponseDto.Fail("Your business must be approved before accessing demand functionality.")));

            return (business, null);
        }

        private async Task<DemandDto> ComposeDemandDtoAsync(Demand demand)
        {
            var category = await _categoryRepository.GetCategoryByIdAsync(demand.CategoryId);
            var extras = (await _socialRepository.GetExtrasAsync(new[] { demand.DemandId }, null))[demand.DemandId];
            return new DemandDto
            {
                Budget         = demand.Budget,
                InquiriesCount = extras.InquiriesCount,
                LikeCount      = extras.LikeCount,
                CommentCount   = extras.CommentCount,
                UserName       = extras.UserName,
                UserCity       = extras.UserCity,
                Images         = extras.Images.Select(i => new DemandImageDto
                {
                    DemandImageId = i.DemandImageId,
                    ImageUrl      = i.ImageUrl,
                    DisplayOrder  = i.DisplayOrder
                }).ToList(),
                DemandId    = demand.DemandId,
                UserId      = demand.UserId,
                CategoryId  = demand.CategoryId,
                Title       = demand.Title,
                Description = demand.Description,
                Address     = demand.Address,
                City        = demand.City,
                State       = demand.State,
                Country     = demand.Country,
                Pincode     = demand.Pincode,
                Latitude    = demand.Latitude,
                Longitude   = demand.Longitude,
                Status      = demand.Status,
                CreatedAt   = demand.CreatedAt,
                UpdatedAt   = demand.UpdatedAt,
                Category    = category == null ? null : new CategoryDto
                {
                    CategoryId   = category.CategoryId,
                    CategoryName = category.CategoryName,
                    Description  = category.Description,
                    ImageUrl     = category.ImageUrl,
                    IsActive     = category.IsActive,
                    CreatedAt    = category.CreatedAt,
                    UpdatedAt    = category.UpdatedAt
                }
            };
        }

        /// <summary>
        /// A business is "Pro tier" if its currently Active subscription is on a paid plan (Price > 0).
        /// No active subscription at all is treated as Free tier -- the most restricted view.
        /// </summary>
        private async Task<bool> IsProTierAsync(int businessId)
        {
            var activeSub = await _subscriptionRepository.GetActiveSubscriptionByBusinessIdAsync(businessId);
            if (activeSub == null)
                return false;

            var plan = await _planRepository.GetPlanByIdAsync(activeSub.PlanId);
            return plan != null && plan.Price > 0;
        }

        /// <summary>
        /// Free-tier businesses only see a demand's Title/Status/Category -- everything else (description,
        /// location, and especially the poster's UserId) is blanked out until the business upgrades to Pro.
        /// </summary>
        private static DemandDto ApplyTierVisibility(DemandDto dto, bool isProTier)
        {
            if (isProTier)
                return dto;

            return new DemandDto
            {
                DemandId      = dto.DemandId,
                UserId        = 0,
                CategoryId    = dto.CategoryId,
                Title         = dto.Title,
                Description   = string.Empty,
                Address       = string.Empty,
                City          = string.Empty,
                State         = string.Empty,
                Country       = string.Empty,
                Pincode       = null,
                Latitude      = null,
                Longitude     = null,
                Status        = dto.Status,
                CreatedAt     = dto.CreatedAt,
                UpdatedAt     = dto.UpdatedAt,
                Category      = dto.Category,
                InquiriesCount = dto.InquiriesCount,
                ViewCount     = dto.ViewCount,
                DetailsLocked = true
            };
        }

        private static BusinessSummaryDto MapBusinessSummary(Business b)
        {
            return new BusinessSummaryDto
            {
                BusinessId   = b.BusinessId,
                BusinessName = b.BusinessName,
                Email        = b.Email,
                PhoneNumber  = b.PhoneNumber,
                City         = b.City,
                State        = b.State,
                Status       = b.Status,
                Description  = b.Description
            };
        }

        private async Task<DemandResponseDto> ComposeResponseDtoAsync(DemandResponse response, bool includeDemand, bool includeBusiness)
        {
            var dto = new DemandResponseDto
            {
                ResponseId = response.ResponseId,
                DemandId   = response.DemandId,
                BusinessId = response.BusinessId,
                Message    = response.Message,
                Status     = response.Status,
                CreatedAt  = response.CreatedAt,
                UpdatedAt  = response.UpdatedAt
            };

            if (includeDemand)
            {
                var demand = await _demandRepository.GetDemandByIdAsync(response.DemandId);
                if (demand != null)
                    dto.Demand = await ComposeDemandDtoAsync(demand);
            }

            if (includeBusiness)
            {
                var business = await _businessRepository.GetBusinessByIdAsync(response.BusinessId);
                if (business != null)
                    dto.Business = MapBusinessSummary(business);
            }

            return dto;
        }

        // ────────────────────────────────────────────────────────────
        // BUSINESS ENDPOINTS
        // ────────────────────────────────────────────────────────────

        [HttpGet("business/open-demands")]
        [Authorize(Roles = "Business")]
        public async Task<IActionResult> GetRelevantOpenDemands()
        {
            try
            {
                var ownerId = GetUserIdFromToken();
                var (business, error) = await RequireApprovedBusinessAsync(ownerId);
                if (error != null) return error;

                var categories = await _businessRepository.GetCategoriesForBusinessAsync(business!.BusinessId);
                var categoryIds = categories.Select(c => c.CategoryId).ToList();

                var demands = await _demandRepository.GetOpenDemandsForCategoriesAsync(categoryIds);
                var isProTier = await IsProTierAsync(business.BusinessId);

                var dtos = new List<DemandDto>();
                foreach (var demand in demands)
                    dtos.Add(ApplyTierVisibility(await ComposeDemandDtoAsync(demand), isProTier));

                return Ok(ApiResponseDto<List<DemandDto>>.Ok(dtos));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error fetching relevant open demands.");
                return StatusCode(StatusCodes.Status500InternalServerError,
                    ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }

        [HttpGet("business/demands/{demandId}")]
        [Authorize(Roles = "Business")]
        public async Task<IActionResult> GetDemandDetailsForBusiness(int demandId)
        {
            try
            {
                var ownerId = GetUserIdFromToken();
                var (business, error) = await RequireApprovedBusinessAsync(ownerId);
                if (error != null) return error;

                var demand = await _demandRepository.GetDemandByIdAsync(demandId);
                if (demand == null || demand.Status != "Open")
                    return NotFound(ApiResponseDto.Fail("Demand not found."));

                var categories = await _businessRepository.GetCategoriesForBusinessAsync(business!.BusinessId);
                var categoryIds = categories.Select(c => c.CategoryId).ToHashSet();
                if (!categoryIds.Contains(demand.CategoryId))
                    return NotFound(ApiResponseDto.Fail("Demand not found."));

                // Record the visit -- this is what powers the "views" count the User sees on their own demand.
                await _demandRepository.RecordDemandViewAsync(demand.DemandId, business.BusinessId);

                var isProTier = await IsProTierAsync(business.BusinessId);
                return Ok(ApiResponseDto<DemandDto>.Ok(ApplyTierVisibility(await ComposeDemandDtoAsync(demand), isProTier)));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error fetching demand {Id} for business.", demandId);
                return StatusCode(StatusCodes.Status500InternalServerError,
                    ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }

        [HttpPost("business/respond")]
        [Authorize(Roles = "Business")]
        public async Task<IActionResult> RespondToDemand([FromBody] CreateDemandResponseRequestDto dto)
        {
            if (!ModelState.IsValid)
                return BadRequest(ApiResponseDto.Fail("Invalid data provided."));

            try
            {
                var ownerId = GetUserIdFromToken();
                var (business, error) = await RequireApprovedBusinessAsync(ownerId);
                if (error != null) return error;

                var demand = await _demandRepository.GetDemandByIdAsync(dto.DemandId);
                if (demand == null)
                    return NotFound(ApiResponseDto.Fail("Demand not found."));

                if (demand.Status != "Open")
                    return BadRequest(ApiResponseDto.Fail("This demand is no longer open."));

                // Responding implies the business has seen the demand -- count it as a view too, in case the
                // app's flow lets a business respond without ever hitting the dedicated "view details" endpoint.
                await _demandRepository.RecordDemandViewAsync(demand.DemandId, business!.BusinessId);

                var existingResponse = await _demandResponseRepository.GetResponseByDemandAndBusinessAsync(dto.DemandId, business!.BusinessId);
                if (existingResponse != null)
                    return Conflict(ApiResponseDto.Fail("You have already responded to this demand."));

                var newResponse = new DemandResponse
                {
                    DemandId   = dto.DemandId,
                    BusinessId = business.BusinessId,
                    Message    = dto.Message,
                    Status     = "Pending" // Forced default status; client cannot override
                };

                var id = await _demandResponseRepository.CreateResponseAsync(newResponse);

                await _notifications.NotifyAsync(demand.UserId, "New response to your requirement",
                    $"{business.BusinessName} responded to \"{demand.Title}\".",
                    NotificationService.Types.DemandResponse, "Demand", demand.DemandId);

                return StatusCode(StatusCodes.Status201Created,
                    ApiResponseDto<object>.Ok(new { ResponseId = id }, "Response submitted successfully."));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error responding to demand.");
                return StatusCode(StatusCodes.Status500InternalServerError,
                    ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }

        [HttpGet("business/my")]
        [Authorize(Roles = "Business")]
        public async Task<IActionResult> GetMyResponses()
        {
            try
            {
                var ownerId = GetUserIdFromToken();
                var business = await _businessRepository.GetBusinessByOwnerIdAsync(ownerId);
                if (business == null)
                    return NotFound(ApiResponseDto.Fail("You do not have a business registered."));

                var responses = await _demandResponseRepository.GetResponsesByBusinessIdAsync(business.BusinessId);

                var dtos = new List<DemandResponseDto>();
                foreach (var response in responses)
                    dtos.Add(await ComposeResponseDtoAsync(response, includeDemand: true, includeBusiness: false));

                return Ok(ApiResponseDto<List<DemandResponseDto>>.Ok(dtos));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error fetching my responses.");
                return StatusCode(StatusCodes.Status500InternalServerError,
                    ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }

        [HttpPatch("business/{responseId}/cancel")]
        [Authorize(Roles = "Business")]
        public async Task<IActionResult> CancelMyResponse(int responseId)
        {
            try
            {
                var ownerId = GetUserIdFromToken();
                var business = await _businessRepository.GetBusinessByOwnerIdAsync(ownerId);
                if (business == null)
                    return NotFound(ApiResponseDto.Fail("You do not have a business registered."));

                var response = await _demandResponseRepository.GetResponseByIdAsync(responseId);
                if (response == null)
                    return NotFound(ApiResponseDto.Fail("Response not found."));

                if (response.BusinessId != business.BusinessId)
                    return StatusCode(StatusCodes.Status403Forbidden,
                        ApiResponseDto.Fail("You do not have permission to modify this response."));

                if (response.Status != "Pending")
                    return Conflict(ApiResponseDto.Fail($"Response is already '{response.Status}' and cannot be cancelled."));

                var updated = await _demandResponseRepository.UpdateResponseStatusAsync(responseId, "Cancelled");
                if (!updated)
                    return StatusCode(StatusCodes.Status500InternalServerError,
                        ApiResponseDto.Fail("Failed to cancel response."));

                return Ok(ApiResponseDto.Ok("Response cancelled successfully."));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error cancelling response {Id}.", responseId);
                return StatusCode(StatusCodes.Status500InternalServerError,
                    ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }

        // ────────────────────────────────────────────────────────────
        // USER ENDPOINTS
        // ────────────────────────────────────────────────────────────

        [HttpGet("user/demand/{demandId}")]
        [Authorize(Roles = "User,Business")]
        public async Task<IActionResult> GetResponsesForMyDemand(int demandId)
        {
            try
            {
                var userId = GetUserIdFromToken();
                var demand = await _demandRepository.GetDemandByIdAsync(demandId);
                if (demand == null)
                    return NotFound(ApiResponseDto.Fail("Demand not found."));

                if (demand.UserId != userId)
                    return StatusCode(StatusCodes.Status403Forbidden,
                        ApiResponseDto.Fail("You do not have permission to view responses for this demand."));

                var responses = await _demandResponseRepository.GetResponsesByDemandIdAsync(demandId);

                var dtos = new List<DemandResponseDto>();
                foreach (var response in responses)
                    dtos.Add(await ComposeResponseDtoAsync(response, includeDemand: false, includeBusiness: true));

                return Ok(ApiResponseDto<List<DemandResponseDto>>.Ok(dtos));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error fetching responses for demand {Id}.", demandId);
                return StatusCode(StatusCodes.Status500InternalServerError,
                    ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }

        [HttpGet("user/{responseId}")]
        [Authorize(Roles = "User,Business")]
        public async Task<IActionResult> GetResponseDetailsForUser(int responseId)
        {
            try
            {
                var userId = GetUserIdFromToken();
                var response = await _demandResponseRepository.GetResponseByIdAsync(responseId);
                if (response == null)
                    return NotFound(ApiResponseDto.Fail("Response not found."));

                var demand = await _demandRepository.GetDemandByIdAsync(response.DemandId);
                if (demand == null)
                    return NotFound(ApiResponseDto.Fail("Response not found."));

                if (demand.UserId != userId)
                    return StatusCode(StatusCodes.Status403Forbidden,
                        ApiResponseDto.Fail("You do not have permission to view this response."));

                return Ok(ApiResponseDto<DemandResponseDto>.Ok(await ComposeResponseDtoAsync(response, includeDemand: true, includeBusiness: true)));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error fetching response {Id}.", responseId);
                return StatusCode(StatusCodes.Status500InternalServerError,
                    ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }

        [HttpPatch("user/{responseId}/accept")]
        [Authorize(Roles = "User,Business")]
        public Task<IActionResult> AcceptResponse(int responseId) => ChangeResponseStatusByUserAsync(responseId, "Accepted");

        [HttpPatch("user/{responseId}/reject")]
        [Authorize(Roles = "User,Business")]
        public Task<IActionResult> RejectResponse(int responseId) => ChangeResponseStatusByUserAsync(responseId, "Rejected");

        /// <summary>
        /// Shared by Accept/Reject. Ownership is verified through Response -> Demand -> Demand.UserId,
        /// never trusting a client-supplied UserId. Only a currently 'Pending' response may transition.
        /// </summary>
        private async Task<IActionResult> ChangeResponseStatusByUserAsync(int responseId, string targetStatus)
        {
            try
            {
                var userId = GetUserIdFromToken();
                var response = await _demandResponseRepository.GetResponseByIdAsync(responseId);
                if (response == null)
                    return NotFound(ApiResponseDto.Fail("Response not found."));

                var demand = await _demandRepository.GetDemandByIdAsync(response.DemandId);
                if (demand == null)
                    return NotFound(ApiResponseDto.Fail("Response not found."));

                if (demand.UserId != userId)
                    return StatusCode(StatusCodes.Status403Forbidden,
                        ApiResponseDto.Fail("You do not have permission to modify this response."));

                if (response.Status != "Pending")
                    return Conflict(ApiResponseDto.Fail($"Response is already '{response.Status}' and cannot be changed."));

                var updated = await _demandResponseRepository.UpdateResponseStatusAsync(responseId, targetStatus);
                if (!updated)
                    return StatusCode(StatusCodes.Status500InternalServerError,
                        ApiResponseDto.Fail("Failed to update response."));

                var respondingBusiness = await _businessRepository.GetBusinessByIdAsync(response.BusinessId);
                if (respondingBusiness != null)
                {
                    var accepted = targetStatus == "Accepted";
                    await _notifications.NotifyAsync(respondingBusiness.OwnerUserId,
                        accepted ? "Your response was accepted ✅" : "Your response was declined",
                        accepted
                            ? $"The customer accepted your response to \"{demand.Title}\". Contact them to proceed."
                            : $"The customer declined your response to \"{demand.Title}\".",
                        accepted ? NotificationService.Types.ResponseAccepted : NotificationService.Types.ResponseRejected,
                        "Demand", demand.DemandId);
                }

                return Ok(ApiResponseDto.Ok($"Response {targetStatus.ToLowerInvariant()} successfully."));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error changing status for response {Id}.", responseId);
                return StatusCode(StatusCodes.Status500InternalServerError,
                    ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }

        // ────────────────────────────────────────────────────────────
        // ADMIN (read-only oversight)
        // ────────────────────────────────────────────────────────────

        [HttpGet("admin/all")]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> GetAllResponsesForAdmin()
        {
            try
            {
                var responses = await _demandResponseRepository.GetAllResponsesAsync();

                var dtos = new List<DemandResponseDto>();
                foreach (var response in responses)
                    dtos.Add(await ComposeResponseDtoAsync(response, includeDemand: true, includeBusiness: true));

                return Ok(ApiResponseDto<List<DemandResponseDto>>.Ok(dtos));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error fetching all responses for admin.");
                return StatusCode(StatusCodes.Status500InternalServerError,
                    ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }
    }
}
