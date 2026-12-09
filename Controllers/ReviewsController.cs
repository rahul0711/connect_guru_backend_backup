using Connect_Guru.DTOs;
using Connect_Guru.Models;
using Connect_Guru.Repositories;
using Connect_Guru.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Connect_Guru.Controllers
{
    /// <summary>
    /// Ratings & reviews for a business ("4.5 (25 Reviews)", Reviews tab).
    /// One review per user per business — posting again updates it. Owners cannot review their own business.
    /// </summary>
    [ApiController]
    [Route("api/businesses/{businessId:int}/reviews")]
    public class ReviewsController : ControllerBase
    {
        private readonly ReviewRepository _reviews;
        private readonly BusinessRepository _businesses;
        private readonly NotificationService _notifications;
        private readonly ILogger<ReviewsController> _logger;

        public ReviewsController(ReviewRepository reviews, BusinessRepository businesses,
                                 NotificationService notifications, ILogger<ReviewsController> logger)
        {
            _reviews = reviews;
            _businesses = businesses;
            _notifications = notifications;
            _logger = logger;
        }

        private static ReviewDto Map(BusinessReview r) => new()
        {
            ReviewId   = r.ReviewId,
            BusinessId = r.BusinessId,
            UserId     = r.UserId,
            UserName   = r.UserName,
            Rating     = r.Rating,
            Comment    = r.Comment,
            CreatedAt  = r.CreatedAt,
            UpdatedAt  = r.UpdatedAt
        };

        /// <summary>Public: summary, star breakdown, list, and the caller's own review when logged in.</summary>
        [HttpGet]
        [AllowAnonymous]
        public async Task<IActionResult> GetReviews(int businessId)
        {
            try
            {
                var business = await _businesses.GetBusinessByIdAsync(businessId);
                if (business == null || business.Status != "Approved")
                    return NotFound(ApiResponseDto.Fail("Business not found."));

                var list = await _reviews.GetForBusinessAsync(businessId);
                var summary = (await _reviews.GetSummariesAsync(new[] { businessId })).GetValueOrDefault(businessId);
                var breakdown = await _reviews.GetBreakdownAsync(businessId);
                var me = User.GetUserIdOrNull();

                var dto = new ReviewListDto
                {
                    AverageRating   = summary.Average,
                    ReviewCount     = summary.Count,
                    RatingBreakdown = breakdown.ToDictionary(kv => kv.Key.ToString(), kv => kv.Value),
                    MyReview        = me.HasValue ? list.Where(r => r.UserId == me.Value).Select(Map).FirstOrDefault() : null,
                    Reviews         = list.Select(Map).ToList()
                };
                return Ok(ApiResponseDto<ReviewListDto>.Ok(dto));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error fetching reviews for business {Id}.", businessId);
                return StatusCode(StatusCodes.Status500InternalServerError, ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }

        /// <summary>Create or update the caller's review.</summary>
        [HttpPost]
        [Authorize(Roles = "User,Business")]
        public async Task<IActionResult> UpsertReview(int businessId, [FromBody] CreateReviewRequestDto dto)
        {
            if (!ModelState.IsValid)
                return BadRequest(ApiResponseDto.Fail("Rating must be between 1 and 5."));

            try
            {
                var userId = User.GetUserIdOrNull()!.Value;
                var business = await _businesses.GetBusinessByIdAsync(businessId);
                if (business == null || business.Status != "Approved")
                    return NotFound(ApiResponseDto.Fail("Business not found."));
                if (business.OwnerUserId == userId)
                    return BadRequest(ApiResponseDto.Fail("You cannot review your own business."));

                var existing = await _reviews.GetByBusinessAndUserAsync(businessId, userId);
                await _reviews.UpsertAsync(businessId, userId, dto.Rating, dto.Comment);
                var saved = await _reviews.GetByBusinessAndUserAsync(businessId, userId);

                if (existing == null)
                    await _notifications.NotifyAsync(business.OwnerUserId, "New review ⭐",
                        $"{saved!.UserName} rated {business.BusinessName} {dto.Rating}/5.",
                        NotificationService.Types.Review, "Business", businessId);

                return StatusCode(existing == null ? StatusCodes.Status201Created : StatusCodes.Status200OK,
                    ApiResponseDto<ReviewDto>.Ok(Map(saved!), existing == null ? "Review posted." : "Review updated."));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error saving review for business {Id}.", businessId);
                return StatusCode(StatusCodes.Status500InternalServerError, ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }

        [HttpDelete("mine")]
        [Authorize(Roles = "User,Business")]
        public async Task<IActionResult> DeleteMyReview(int businessId)
        {
            try
            {
                var deleted = await _reviews.DeleteAsync(businessId, User.GetUserIdOrNull()!.Value);
                return deleted ? Ok(ApiResponseDto.Ok("Review deleted.")) : NotFound(ApiResponseDto.Fail("You have not reviewed this business."));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error deleting review for business {Id}.", businessId);
                return StatusCode(StatusCodes.Status500InternalServerError, ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }
    }
}
