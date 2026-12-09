using Connect_Guru.DTOs;
using Connect_Guru.Repositories;
using Connect_Guru.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Connect_Guru.Controllers
{
    /// <summary>
    /// Saved businesses (bookmark, Profile → Saved Businesses) and following (Home → Following tab).
    /// Both are idempotent: saving/following twice or removing something not saved is not an error.
    /// </summary>
    [ApiController]
    [Authorize(Roles = "User,Business")]
    public class EngagementController : ControllerBase
    {
        private readonly EngagementRepository _engagement;
        private readonly BusinessRepository _businesses;
        private readonly BusinessDtoComposer _composer;
        private readonly NotificationService _notifications;
        private readonly ILogger<EngagementController> _logger;

        public EngagementController(EngagementRepository engagement, BusinessRepository businesses, BusinessDtoComposer composer,
                                    NotificationService notifications, ILogger<EngagementController> logger)
        {
            _engagement = engagement;
            _businesses = businesses;
            _composer = composer;
            _notifications = notifications;
            _logger = logger;
        }

        private int Me => User.GetUserIdOrNull()!.Value;

        // ── Saved ───────────────────────────────────────────────────────

        [HttpGet("api/saved-businesses")]
        public async Task<IActionResult> GetSaved()
            => await ListAsync(await _engagement.GetSavedBusinessIdsAsync(Me), "saved businesses");

        [HttpPost("api/saved-businesses/{businessId:int}")]
        public async Task<IActionResult> Save(int businessId)
        {
            try
            {
                if (!await IsApprovedAsync(businessId))
                    return NotFound(ApiResponseDto.Fail("Business not found."));
                await _engagement.SaveBusinessAsync(Me, businessId);
                return Ok(ApiResponseDto<object>.Ok(new { BusinessId = businessId, IsSaved = true }, "Saved."));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error saving business {Id}.", businessId);
                return StatusCode(StatusCodes.Status500InternalServerError, ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }

        [HttpDelete("api/saved-businesses/{businessId:int}")]
        public async Task<IActionResult> Unsave(int businessId)
        {
            try
            {
                await _engagement.UnsaveBusinessAsync(Me, businessId);
                return Ok(ApiResponseDto<object>.Ok(new { BusinessId = businessId, IsSaved = false }, "Removed from saved."));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error unsaving business {Id}.", businessId);
                return StatusCode(StatusCodes.Status500InternalServerError, ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }

        // ── Following ───────────────────────────────────────────────────

        [HttpGet("api/following")]
        public async Task<IActionResult> GetFollowing()
            => await ListAsync(await _engagement.GetFollowedBusinessIdsAsync(Me), "followed businesses");

        [HttpPost("api/businesses/{businessId:int}/follow")]
        public async Task<IActionResult> Follow(int businessId)
        {
            try
            {
                var business = await _businesses.GetBusinessByIdAsync(businessId);
                if (business == null || business.Status != "Approved")
                    return NotFound(ApiResponseDto.Fail("Business not found."));
                if (business.OwnerUserId == Me)
                    return BadRequest(ApiResponseDto.Fail("You cannot follow your own business."));

                var isNew = await _engagement.FollowAsync(Me, businessId);
                if (isNew)
                    await _notifications.NotifyAsync(business.OwnerUserId, "New follower",
                        $"Someone started following {business.BusinessName}.",
                        NotificationService.Types.Follow, "Business", businessId);

                return Ok(ApiResponseDto<object>.Ok(new { BusinessId = businessId, IsFollowing = true }, "Following."));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error following business {Id}.", businessId);
                return StatusCode(StatusCodes.Status500InternalServerError, ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }

        [HttpDelete("api/businesses/{businessId:int}/follow")]
        public async Task<IActionResult> Unfollow(int businessId)
        {
            try
            {
                await _engagement.UnfollowAsync(Me, businessId);
                return Ok(ApiResponseDto<object>.Ok(new { BusinessId = businessId, IsFollowing = false }, "Unfollowed."));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error unfollowing business {Id}.", businessId);
                return StatusCode(StatusCodes.Status500InternalServerError, ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }

        // ── helpers ─────────────────────────────────────────────────────

        private async Task<bool> IsApprovedAsync(int businessId)
        {
            var b = await _businesses.GetBusinessByIdAsync(businessId);
            return b != null && b.Status == "Approved";
        }

        /// <summary>Only Approved businesses are returned (a suspended business silently drops out of the list).</summary>
        private async Task<IActionResult> ListAsync(List<int> ids, string what)
        {
            try
            {
                var businesses = await _businesses.GetBusinessesByIdsAsync(ids, "Approved");
                var dtos = await _composer.ComposeManyAsync(businesses, Me);
                return Ok(ApiResponseDto<List<BusinessDto>>.Ok(dtos));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error fetching {What}.", what);
                return StatusCode(StatusCodes.Status500InternalServerError, ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }
    }
}
