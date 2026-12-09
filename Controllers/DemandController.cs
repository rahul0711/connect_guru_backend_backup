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
    public class DemandsController : ControllerBase
    {
        private readonly DemandRepository _demandRepository;
        private readonly CategoryRepository _categoryRepository;
        private readonly ILogger<DemandsController> _logger;
        private readonly DemandSocialRepository _socialRepository;
        private readonly ImageStorageService _images;
        private readonly NotificationService _notifications;
        private readonly PlanTierService _planTier;

        public DemandsController(
            DemandRepository demandRepository,
            CategoryRepository categoryRepository,
            ILogger<DemandsController> logger,
            DemandSocialRepository socialRepository,
            ImageStorageService images,
            NotificationService notifications,
            PlanTierService planTier)
        {
            _demandRepository   = demandRepository;
            _categoryRepository = categoryRepository;
            _logger              = logger;
            _socialRepository    = socialRepository;
            _images              = images;
            _notifications       = notifications;
            _planTier            = planTier;
        }

        private int GetUserIdFromToken()
        {
            var userIdClaim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            if (int.TryParse(userIdClaim, out int userId))
                return userId;
            throw new UnauthorizedAccessException("Invalid user token.");
        }

        private static DemandDto MapToDto(Demand d, Category? category)
        {
            return new DemandDto
            {
                DemandId    = d.DemandId,
                UserId      = d.UserId,
                CategoryId  = d.CategoryId,
                Title       = d.Title,
                Description = d.Description,
                Budget      = d.Budget,
                Address     = d.Address,
                City        = d.City,
                State       = d.State,
                Country     = d.Country,
                Pincode     = d.Pincode,
                Latitude    = d.Latitude,
                Longitude   = d.Longitude,
                Status      = d.Status,
                CreatedAt   = d.CreatedAt,
                UpdatedAt   = d.UpdatedAt,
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

        private async Task<DemandDto> ComposeDemandDtoAsync(Demand demand)
            => (await ComposeDemandDtosAsync(new List<Demand> { demand }, GetUserIdFromToken(), DemandVisibility.Full))[0];

        private enum DemandVisibility
        {
            /// <summary>Owner view: everything.</summary>
            Full,
            /// <summary>Public feed: poster name/city + post content, but never street address/pincode/coordinates.</summary>
            Public,
            /// <summary>Free-tier business: title/category/status only (same rule as DemandResponses).</summary>
            Locked
        }

        /// <summary>Builds DTOs for a list of demands with counts / likes / images loaded in bulk.</summary>
        private async Task<List<DemandDto>> ComposeDemandDtosAsync(List<Demand> demands, int viewerId, DemandVisibility visibility)
        {
            var extras = await _socialRepository.GetExtrasAsync(demands.Select(d => d.DemandId), viewerId);
            var categoryCache = new Dictionary<int, Category?>();
            var result = new List<DemandDto>(demands.Count);

            foreach (var demand in demands)
            {
                if (!categoryCache.TryGetValue(demand.CategoryId, out var category))
                    categoryCache[demand.CategoryId] = category = await _categoryRepository.GetCategoryByIdAsync(demand.CategoryId);

                var dto = MapToDto(demand, category);
                dto.ViewCount = await _demandRepository.GetDemandViewCountAsync(demand.DemandId);

                var e = extras[demand.DemandId];
                dto.InquiriesCount = e.InquiriesCount;
                dto.LikeCount      = e.LikeCount;
                dto.CommentCount   = e.CommentCount;
                dto.IsLiked        = e.IsLiked;
                dto.UserName       = e.UserName;
                dto.UserCity       = e.UserCity;
                dto.Images         = e.Images.Select(i => new DemandImageDto
                {
                    DemandImageId = i.DemandImageId,
                    ImageUrl      = i.ImageUrl,
                    DisplayOrder  = i.DisplayOrder
                }).ToList();

                var isOwner = demand.UserId == viewerId;
                if (!isOwner && visibility == DemandVisibility.Public)
                {
                    dto.Address = string.Empty;
                    dto.Pincode = null;
                    dto.Latitude = null;
                    dto.Longitude = null;
                }
                else if (!isOwner && visibility == DemandVisibility.Locked)
                {
                    dto.UserId      = 0;
                    dto.Description = string.Empty;
                    dto.Budget      = null;
                    dto.Address     = string.Empty;
                    dto.City        = string.Empty;
                    dto.State       = string.Empty;
                    dto.Country     = string.Empty;
                    dto.Pincode     = null;
                    dto.Latitude    = null;
                    dto.Longitude   = null;
                    dto.UserName    = null;
                    dto.UserCity    = null;
                    dto.Images      = new();
                    dto.DetailsLocked = true;
                }
                result.Add(dto);
            }
            return result;
        }

        // ────────────────────────────────────────────────────────────
        // CREATE DEMAND
        // ────────────────────────────────────────────────────────────

        [HttpPost]
        [Authorize(Roles = "User,Business")]
        public async Task<IActionResult> CreateDemand([FromBody] CreateDemandRequestDto dto)
        {
            if (!ModelState.IsValid)
                return BadRequest(ApiResponseDto.Fail("Invalid data provided."));

            try
            {
                var userId = GetUserIdFromToken();

                var category = await _categoryRepository.GetCategoryByIdAsync(dto.CategoryId);
                if (category == null || !category.IsActive)
                    return BadRequest(ApiResponseDto.Fail("Selected category is invalid or inactive."));

                var newDemand = new Demand
                {
                    UserId      = userId,
                    CategoryId  = dto.CategoryId,
                    Title       = dto.Title,
                    Description = dto.Description,
                    Budget      = dto.Budget,
                    Address     = dto.Address,
                    City        = dto.City,
                    State       = dto.State,
                    Country     = dto.Country,
                    Pincode     = dto.Pincode,
                    Latitude    = dto.Latitude,
                    Longitude   = dto.Longitude,
                    Status      = "Open" // Forced default status; client cannot override
                };

                var id = await _demandRepository.CreateDemandAsync(newDemand);

                return StatusCode(StatusCodes.Status201Created,
                    ApiResponseDto<object>.Ok(new { DemandId = id }, "Demand created successfully."));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error creating demand.");
                return StatusCode(StatusCodes.Status500InternalServerError,
                    ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }

        // ────────────────────────────────────────────────────────────
        // GET MY DEMANDS
        // ────────────────────────────────────────────────────────────

        [HttpGet("my")]
        [Authorize(Roles = "User,Business")]
        public async Task<IActionResult> GetMyDemands()
        {
            try
            {
                var userId = GetUserIdFromToken();
                var demands = await _demandRepository.GetDemandsByUserIdAsync(userId);

                var dtos = await ComposeDemandDtosAsync(demands, userId, DemandVisibility.Full);

                return Ok(ApiResponseDto<List<DemandDto>>.Ok(dtos));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error fetching my demands.");
                return StatusCode(StatusCodes.Status500InternalServerError,
                    ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }

        // ────────────────────────────────────────────────────────────
        // GET OPEN DEMANDS (any authenticated role -- Business will consume this later)
        // ────────────────────────────────────────────────────────────

        [HttpGet("open")]
        public async Task<IActionResult> GetOpenDemands()
        {
            try
            {
                var viewerId = GetUserIdFromToken();
                var demands = await _demandRepository.GetOpenDemandsAsync();

                // Businesses on the Free plan get the same locked view as in DemandResponses,
                // so the public feed can't be used to bypass the Pro upgrade.
                var visibility = DemandVisibility.Public;
                if (User.IsInRole("Business") && !await _planTier.IsProOwnerAsync(viewerId))
                    visibility = DemandVisibility.Locked;

                var dtos = await ComposeDemandDtosAsync(demands, viewerId, visibility);

                return Ok(ApiResponseDto<List<DemandDto>>.Ok(dtos));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error fetching open demands.");
                return StatusCode(StatusCodes.Status500InternalServerError,
                    ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }

        // ────────────────────────────────────────────────────────────
        // GET DEMAND BY ID (owner-side access only, for now)
        // ────────────────────────────────────────────────────────────

        [HttpGet("{id}")]
        [Authorize(Roles = "User,Business")]
        public async Task<IActionResult> GetDemandById(int id)
        {
            try
            {
                var userId = GetUserIdFromToken();
                var demand = await _demandRepository.GetDemandByIdAsync(id);

                if (demand == null)
                    return NotFound(ApiResponseDto.Fail("Demand not found."));

                if (demand.UserId != userId)
                    return StatusCode(StatusCodes.Status403Forbidden,
                        ApiResponseDto.Fail("You do not have permission to view this demand."));

                return Ok(ApiResponseDto<DemandDto>.Ok(await ComposeDemandDtoAsync(demand)));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error fetching demand {Id}.", id);
                return StatusCode(StatusCodes.Status500InternalServerError,
                    ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }

        // ────────────────────────────────────────────────────────────
        // UPDATE DEMAND
        // ────────────────────────────────────────────────────────────

        [HttpPatch("{id}")]
        [Authorize(Roles = "User,Business")]
        public async Task<IActionResult> UpdateDemand(int id, [FromBody] UpdateDemandRequestDto dto)
        {
            if (!ModelState.IsValid)
                return BadRequest(ApiResponseDto.Fail("Invalid data provided."));

            try
            {
                var userId = GetUserIdFromToken();
                var demand = await _demandRepository.GetDemandByIdAsync(id);

                if (demand == null)
                    return NotFound(ApiResponseDto.Fail("Demand not found."));

                if (demand.UserId != userId)
                    return StatusCode(StatusCodes.Status403Forbidden,
                        ApiResponseDto.Fail("You do not have permission to update this demand."));

                if (dto.CategoryId.HasValue)
                {
                    var category = await _categoryRepository.GetCategoryByIdAsync(dto.CategoryId.Value);
                    if (category == null || !category.IsActive)
                        return BadRequest(ApiResponseDto.Fail("Selected category is invalid or inactive."));
                }

                var updated = await _demandRepository.UpdateDemandAsync(id, dto, demand);

                if (!updated)
                    return StatusCode(StatusCodes.Status500InternalServerError,
                        ApiResponseDto.Fail("Failed to update demand."));

                return Ok(ApiResponseDto.Ok("Demand updated successfully."));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error updating demand {Id}.", id);
                return StatusCode(StatusCodes.Status500InternalServerError,
                    ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }

        // ────────────────────────────────────────────────────────────
        // PHOTOS (max 5 per demand, owner only)
        // ────────────────────────────────────────────────────────────

        [HttpPost("{id}/images")]
        [Authorize(Roles = "User,Business")]
        [Consumes("multipart/form-data")]
        [RequestSizeLimit(30 * 1024 * 1024)]
        public async Task<IActionResult> AddImages(int id, [FromForm] List<IFormFile> images)
        {
            try
            {
                var userId = GetUserIdFromToken();
                var demand = await _demandRepository.GetDemandByIdAsync(id);
                if (demand == null)
                    return NotFound(ApiResponseDto.Fail("Demand not found."));
                if (demand.UserId != userId)
                    return StatusCode(StatusCodes.Status403Forbidden, ApiResponseDto.Fail("You do not have permission to modify this demand."));
                if (images == null || images.Count == 0)
                    return BadRequest(ApiResponseDto.Fail("Select at least one image."));

                var existing = await _socialRepository.GetImagesAsync(id);
                if (existing.Count + images.Count > DemandSocialRepository.MaxImagesPerDemand)
                    return BadRequest(ApiResponseDto.Fail($"A requirement can have at most {DemandSocialRepository.MaxImagesPerDemand} photos."));

                var error = ImageStorageService.ValidateAll(images);
                if (error != null)
                    return BadRequest(ApiResponseDto.Fail(error));

                var saved = new List<string>();
                try
                {
                    foreach (var img in images)
                        saved.Add(await _images.SaveAsync(img, "demands"));
                    await _socialRepository.AddImagesAsync(id, saved);
                }
                catch
                {
                    _images.DeleteAll(saved);
                    throw;
                }

                var all = await _socialRepository.GetImagesAsync(id);
                return Ok(ApiResponseDto<List<DemandImageDto>>.Ok(all.Select(i => new DemandImageDto
                {
                    DemandImageId = i.DemandImageId,
                    ImageUrl      = i.ImageUrl,
                    DisplayOrder  = i.DisplayOrder
                }).ToList(), "Photos added."));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error adding images to demand {Id}.", id);
                return StatusCode(StatusCodes.Status500InternalServerError, ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }

        [HttpDelete("{id}/images/{imageId}")]
        [Authorize(Roles = "User,Business")]
        public async Task<IActionResult> DeleteImage(int id, int imageId)
        {
            try
            {
                var userId = GetUserIdFromToken();
                var demand = await _demandRepository.GetDemandByIdAsync(id);
                if (demand == null)
                    return NotFound(ApiResponseDto.Fail("Demand not found."));
                if (demand.UserId != userId)
                    return StatusCode(StatusCodes.Status403Forbidden, ApiResponseDto.Fail("You do not have permission to modify this demand."));

                var image = (await _socialRepository.GetImagesAsync(id)).FirstOrDefault(i => i.DemandImageId == imageId);
                if (image == null)
                    return NotFound(ApiResponseDto.Fail("Photo not found."));

                await _socialRepository.DeleteImageAsync(id, imageId);
                _images.Delete(image.ImageUrl);
                return Ok(ApiResponseDto.Ok("Photo removed."));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error deleting image {ImageId} of demand {Id}.", imageId, id);
                return StatusCode(StatusCodes.Status500InternalServerError, ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }

        // ────────────────────────────────────────────────────────────
        // LIKES (feed card)
        // ────────────────────────────────────────────────────────────

        [HttpPost("{id}/like")]
        public Task<IActionResult> Like(int id) => ToggleLikeAsync(id, like: true);

        [HttpDelete("{id}/like")]
        public Task<IActionResult> Unlike(int id) => ToggleLikeAsync(id, like: false);

        private async Task<IActionResult> ToggleLikeAsync(int id, bool like)
        {
            try
            {
                var userId = GetUserIdFromToken();
                var demand = await _demandRepository.GetDemandByIdAsync(id);
                if (demand == null)
                    return NotFound(ApiResponseDto.Fail("Demand not found."));

                if (like) await _socialRepository.LikeAsync(id, userId);
                else await _socialRepository.UnlikeAsync(id, userId);

                var count = await _socialRepository.GetLikeCountAsync(id);
                return Ok(ApiResponseDto<object>.Ok(new { DemandId = id, IsLiked = like, LikeCount = count }));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error toggling like on demand {Id}.", id);
                return StatusCode(StatusCodes.Status500InternalServerError, ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }

        // ────────────────────────────────────────────────────────────
        // COMMENTS (feed card)
        // ────────────────────────────────────────────────────────────

        [HttpGet("{id}/comments")]
        public async Task<IActionResult> GetComments(int id)
        {
            try
            {
                var userId = GetUserIdFromToken();
                var demand = await _demandRepository.GetDemandByIdAsync(id);
                if (demand == null)
                    return NotFound(ApiResponseDto.Fail("Demand not found."));

                if (await IsLockedForCallerAsync(demand, userId))
                    return StatusCode(StatusCodes.Status403Forbidden,
                        ApiResponseDto.Fail("Upgrade to Pro to see and join the conversation on requirements."));
                var comments = await _socialRepository.GetCommentsAsync(id);
                return Ok(ApiResponseDto<List<CommentDto>>.Ok(comments.Select(c => MapComment(c, userId)).ToList()));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error fetching comments for demand {Id}.", id);
                return StatusCode(StatusCodes.Status500InternalServerError, ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }

        [HttpPost("{id}/comments")]
        public async Task<IActionResult> AddComment(int id, [FromBody] CreateCommentRequestDto dto)
        {
            if (!ModelState.IsValid || string.IsNullOrWhiteSpace(dto.Comment))
                return BadRequest(ApiResponseDto.Fail("Comment cannot be empty."));

            try
            {
                var userId = GetUserIdFromToken();
                var demand = await _demandRepository.GetDemandByIdAsync(id);
                if (demand == null)
                    return NotFound(ApiResponseDto.Fail("Demand not found."));
                if (demand.Status != "Open" && demand.UserId != userId)
                    return BadRequest(ApiResponseDto.Fail("This requirement is closed for comments."));

                if (await IsLockedForCallerAsync(demand, userId))
                    return StatusCode(StatusCodes.Status403Forbidden,
                        ApiResponseDto.Fail("Upgrade to Pro to see and join the conversation on requirements."));

                var commentId = await _socialRepository.AddCommentAsync(id, userId, dto.Comment.Trim());
                var created = await _socialRepository.GetCommentAsync(commentId);

                if (demand.UserId != userId)
                    await _notifications.NotifyAsync(demand.UserId, "New comment on your requirement",
                        $"{created?.UserName ?? "Someone"} commented on \"{demand.Title}\".",
                        NotificationService.Types.Comment, "Demand", demand.DemandId);

                return StatusCode(StatusCodes.Status201Created,
                    ApiResponseDto<CommentDto>.Ok(MapComment(created!, userId), "Comment added."));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error adding comment to demand {Id}.", id);
                return StatusCode(StatusCodes.Status500InternalServerError, ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }

        /// <summary>Free-plan businesses see locked feed cards (GetOpenDemands), so comments are locked for them too.</summary>
        private async Task<bool> IsLockedForCallerAsync(Demand demand, int userId) =>
            demand.UserId != userId && User.IsInRole("Business") && !await _planTier.IsProOwnerAsync(userId);

        /// <summary>The comment author, the demand owner, or an Admin may delete a comment.</summary>
        [HttpDelete("comments/{commentId}")]
        public async Task<IActionResult> DeleteComment(int commentId)
        {
            try
            {
                var userId = GetUserIdFromToken();
                var comment = await _socialRepository.GetCommentAsync(commentId);
                if (comment == null)
                    return NotFound(ApiResponseDto.Fail("Comment not found."));

                var demand = await _demandRepository.GetDemandByIdAsync(comment.DemandId);
                var allowed = comment.UserId == userId || demand?.UserId == userId || User.IsInRole("Admin");
                if (!allowed)
                    return StatusCode(StatusCodes.Status403Forbidden, ApiResponseDto.Fail("You cannot delete this comment."));

                await _socialRepository.DeleteCommentAsync(commentId);
                return Ok(ApiResponseDto.Ok("Comment deleted."));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error deleting comment {Id}.", commentId);
                return StatusCode(StatusCodes.Status500InternalServerError, ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }

        private static CommentDto MapComment(DemandComment c, int viewerId) => new()
        {
            CommentId = c.CommentId,
            DemandId  = c.DemandId,
            UserId    = c.UserId,
            UserName  = c.UserName,
            Comment   = c.Comment,
            CreatedAt = c.CreatedAt,
            IsMine    = c.UserId == viewerId
        };

        // ────────────────────────────────────────────────────────────
        // CLOSE / CANCEL DEMAND
        // ────────────────────────────────────────────────────────────

        [HttpPatch("{id}/close")]
        [Authorize(Roles = "User,Business")]
        public Task<IActionResult> CloseDemand(int id) => ChangeStatusAsync(id, "Closed");

        [HttpPatch("{id}/cancel")]
        [Authorize(Roles = "User,Business")]
        public Task<IActionResult> CancelDemand(int id) => ChangeStatusAsync(id, "Cancelled");

        /// <summary>
        /// Shared by Close/Cancel. Only a demand currently 'Open' may transition, so a demand
        /// can't be re-closed/re-cancelled or bounced between terminal states.
        /// </summary>
        private async Task<IActionResult> ChangeStatusAsync(int demandId, string targetStatus)
        {
            try
            {
                var userId = GetUserIdFromToken();
                var demand = await _demandRepository.GetDemandByIdAsync(demandId);

                if (demand == null)
                    return NotFound(ApiResponseDto.Fail("Demand not found."));

                if (demand.UserId != userId)
                    return StatusCode(StatusCodes.Status403Forbidden,
                        ApiResponseDto.Fail("You do not have permission to modify this demand."));

                if (demand.Status != "Open")
                    return Conflict(ApiResponseDto.Fail($"Demand is already '{demand.Status}' and cannot be changed."));

                var updated = await _demandRepository.UpdateDemandStatusAsync(demandId, targetStatus);

                if (!updated)
                    return StatusCode(StatusCodes.Status500InternalServerError,
                        ApiResponseDto.Fail("Failed to update demand status."));

                return Ok(ApiResponseDto.Ok($"Demand {targetStatus.ToLowerInvariant()} successfully."));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error changing status for demand {Id}.", demandId);
                return StatusCode(StatusCodes.Status500InternalServerError,
                    ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }
    }
}
