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
    public class BusinessesController : ControllerBase
    {
        private readonly BusinessRepository _businessRepository;
        private readonly CategoryRepository _categoryRepository;
        private readonly PlanRepository _planRepository;
        private readonly SubscriptionRepository _subscriptionRepository;
        private readonly ILogger<BusinessesController> _logger;
        private readonly BusinessDtoComposer _composer;
        private readonly ImageStorageService _images;
        private readonly EngagementRepository _engagementRepository;
        private readonly NotificationService _notifications;

        public BusinessesController(
            BusinessRepository businessRepository,
            CategoryRepository categoryRepository,
            PlanRepository planRepository,
            SubscriptionRepository subscriptionRepository,
            ILogger<BusinessesController> logger,
            BusinessDtoComposer composer,
            ImageStorageService images,
            EngagementRepository engagementRepository,
            NotificationService notifications)
        {
            _businessRepository     = businessRepository;
            _categoryRepository     = categoryRepository;
            _planRepository         = planRepository;
            _subscriptionRepository = subscriptionRepository;
            _logger                  = logger;
            _composer                = composer;
            _images                  = images;
            _engagementRepository    = engagementRepository;
            _notifications           = notifications;
        }

        private int GetUserIdFromToken()
        {
            var userIdClaim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            if (int.TryParse(userIdClaim, out int userId))
                return userId;
            throw new UnauthorizedAccessException("Invalid user token.");
        }

        private Task<BusinessDto> ComposeBusinessDtoAsync(Business business, bool includeProducts = true, bool activeProductsOnly = true)
            => _composer.ComposeOneAsync(business, User.GetUserIdOrNull(), includeProducts, activeProductsOnly);

        /// <summary>Saves an already-validated upload under /images/businesses/ and returns its public URL.</summary>
        private Task<string> SaveImageAsync(IFormFile image) => _images.SaveAsync(image, "businesses");

        private void DeleteSavedImageFiles(IEnumerable<string> relativeUrls) => _images.DeleteAll(relativeUrls);

        private static TimeSpan? ParseTime(string? hhmm) => string.IsNullOrWhiteSpace(hhmm) ? null : TimeSpan.Parse(hhmm);

        /// <summary>Opening and closing time must be given together.</summary>
        private static string? ValidateHours(string? opening, string? closing)
        {
            var hasOpen = !string.IsNullOrWhiteSpace(opening);
            var hasClose = !string.IsNullOrWhiteSpace(closing);
            return hasOpen == hasClose ? null : "Provide both OpeningTime and ClosingTime, or neither.";
        }

        /// <summary>
        /// A business created without choosing a plan is treated as being on the Free plan by default.
        /// Best-effort: silently does nothing if no active Free (Price = 0) plan exists yet, and never
        /// fails business creation itself if this step errors.
        /// </summary>
        private async Task AutoAssignFreePlanAsync(int businessId)
        {
            try
            {
                var freePlan = (await _planRepository.GetAllPlansAsync(onlyActive: true))
                    .FirstOrDefault(p => p.Price == 0);

                if (freePlan == null)
                    return;

                var now = DateTime.UtcNow;
                await _subscriptionRepository.CreateActiveSubscriptionAsync(new BusinessSubscription
                {
                    BusinessId = businessId,
                    PlanId     = freePlan.PlanId,
                    StartDate  = now,
                    EndDate    = now.AddDays(freePlan.DurationInDays),
                    Status     = "Active"
                });
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not auto-assign Free plan to new business {BusinessId}.", businessId);
            }
        }

        // ────────────────────────────────────────────────────────────
        // PUBLIC ENDPOINTS
        // ────────────────────────────────────────────────────────────

        [HttpGet]
        [AllowAnonymous]
        public async Task<IActionResult> GetApprovedBusinesses()
        {
            try
            {
                var businesses = await _businessRepository.GetBusinessesByStatusAsync("Approved");
                var dtos = await _composer.ComposeManyAsync(businesses, User.GetUserIdOrNull());

                return Ok(ApiResponseDto<List<BusinessDto>>.Ok(dtos));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error fetching approved businesses.");
                return StatusCode(StatusCodes.Status500InternalServerError,
                    ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }

        [HttpGet("{id}")]
        [AllowAnonymous]
        public async Task<IActionResult> GetApprovedBusinessById(int id)
        {
            try
            {
                var business = await _businessRepository.GetBusinessByIdAsync(id);

                if (business == null || business.Status != "Approved")
                    return NotFound(ApiResponseDto.Fail("Business not found."));

                // Count a profile view for the owner's dashboard (owners viewing their own page don't count).
                var viewerId = User.GetUserIdOrNull();
                if (viewerId != business.OwnerUserId)
                {
                    try { await _engagementRepository.RecordViewAsync(business.BusinessId, viewerId); }
                    catch (Exception ex) { _logger.LogWarning(ex, "Could not record view for business {Id}.", id); }
                }

                return Ok(ApiResponseDto<BusinessDto>.Ok(await ComposeBusinessDtoAsync(business)));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error fetching business {Id}.", id);
                return StatusCode(StatusCodes.Status500InternalServerError,
                    ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }

        // ────────────────────────────────────────────────────────────
        // BUSINESS OWNER ENDPOINTS
        // ────────────────────────────────────────────────────────────

        [HttpPost]
        [Authorize(Roles = "Business")]
        [Consumes("multipart/form-data")]
        public async Task<IActionResult> CreateBusiness([FromForm] CreateBusinessRequestDto dto)
        {
            if (!ModelState.IsValid)
                return BadRequest(ApiResponseDto.Fail("Invalid data provided."));

            try
            {
                var ownerId = GetUserIdFromToken();

                // Ensure they don't already have a business (1-to-1 assumption for MVP)
                var existing = await _businessRepository.GetBusinessByOwnerIdAsync(ownerId);
                if (existing != null)
                    return Conflict(ApiResponseDto.Fail("You already have a business registered."));

                var hoursError = ValidateHours(dto.OpeningTime, dto.ClosingTime);
                if (hoursError != null)
                    return BadRequest(ApiResponseDto.Fail(hoursError));

                var imageError = ImageStorageService.ValidateAll(dto.Images);
                if (imageError != null)
                    return BadRequest(ApiResponseDto.Fail(imageError));

                var requestedCategoryIds = dto.CategoryIds.Distinct().ToList();
                var validCategoryIds = await _categoryRepository.GetExistingCategoryIdsAsync(requestedCategoryIds);
                if (validCategoryIds.Count != requestedCategoryIds.Count)
                    return BadRequest(ApiResponseDto.Fail("One or more selected categories are invalid or inactive."));

                var savedImagePaths = new List<string>();
                try
                {
                    if (dto.Images != null)
                    {
                        foreach (var image in dto.Images)
                            savedImagePaths.Add(await SaveImageAsync(image));
                    }

                    var newBusiness = new Business
                    {
                        OwnerUserId  = ownerId,
                        BusinessName = dto.BusinessName,
                        Email        = dto.Email,
                        PhoneNumber  = dto.PhoneNumber,
                        Address      = dto.Address,
                        City         = dto.City,
                        State        = dto.State,
                        Country      = dto.Country,
                        Pincode      = dto.Pincode,
                        Latitude     = dto.Latitude,
                        Longitude    = dto.Longitude,
                        Description  = dto.Description,
                        Website        = string.IsNullOrWhiteSpace(dto.Website) ? null : dto.Website.Trim(),
                        WhatsAppNumber = string.IsNullOrWhiteSpace(dto.WhatsAppNumber) ? null : dto.WhatsAppNumber.Trim(),
                        OpeningTime    = ParseTime(dto.OpeningTime),
                        ClosingTime    = ParseTime(dto.ClosingTime),
                        WorkingDays    = string.IsNullOrWhiteSpace(dto.WorkingDays) ? null : dto.WorkingDays,
                        Status       = "Pending" // Forced pending status
                    };

                    var id = await _businessRepository.CreateBusinessWithDetailsAsync(
                        newBusiness, requestedCategoryIds, dto.Services, savedImagePaths);

                    await AutoAssignFreePlanAsync(id);

                    return StatusCode(StatusCodes.Status201Created,
                        ApiResponseDto<object>.Ok(new { BusinessId = id }, "Business created successfully and is pending approval."));
                }
                catch
                {
                    DeleteSavedImageFiles(savedImagePaths);
                    throw;
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error creating business.");
                return StatusCode(StatusCodes.Status500InternalServerError,
                    ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }

        [HttpGet("my")]
        [Authorize(Roles = "Business")]
        public async Task<IActionResult> GetMyBusiness()
        {
            try
            {
                var ownerId = GetUserIdFromToken();
                var business = await _businessRepository.GetBusinessByOwnerIdAsync(ownerId);

                if (business == null)
                    return NotFound(ApiResponseDto.Fail("You do not have a business registered."));

                return Ok(ApiResponseDto<BusinessDto>.Ok(await ComposeBusinessDtoAsync(business, includeProducts: true, activeProductsOnly: false)));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error fetching owner's business.");
                return StatusCode(StatusCodes.Status500InternalServerError,
                    ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }

        [HttpPatch("my")]
        [Authorize(Roles = "Business")]
        [Consumes("multipart/form-data")]
        public async Task<IActionResult> UpdateMyBusiness([FromForm] UpdateBusinessRequestDto dto)
        {
            if (!ModelState.IsValid)
                return BadRequest(ApiResponseDto.Fail("Invalid data provided."));

            try
            {
                var ownerId = GetUserIdFromToken();
                var business = await _businessRepository.GetBusinessByOwnerIdAsync(ownerId);

                if (business == null)
                    return NotFound(ApiResponseDto.Fail("You do not have a business registered."));

                // Hours: validate the combination that will be stored after this update.
                var effectiveOpen  = dto.OpeningTime ?? business.OpeningTime?.ToString(@"hh\:mm");
                var effectiveClose = dto.ClosingTime ?? business.ClosingTime?.ToString(@"hh\:mm");
                var hoursError = ValidateHours(effectiveOpen, effectiveClose);
                if (hoursError != null)
                    return BadRequest(ApiResponseDto.Fail(hoursError));

                var imageError = ImageStorageService.ValidateAll((dto.NewImages ?? new()).Concat(dto.Images ?? new()));
                if (imageError != null)
                    return BadRequest(ApiResponseDto.Fail(imageError));

                List<int>? categoryIds = null;
                if (dto.CategoryIds != null)
                {
                    categoryIds = dto.CategoryIds.Distinct().ToList();
                    if (categoryIds.Count == 0)
                        return BadRequest(ApiResponseDto.Fail("At least one category must remain selected."));

                    var validCategoryIds = await _categoryRepository.GetExistingCategoryIdsAsync(categoryIds);
                    if (validCategoryIds.Count != categoryIds.Count)
                        return BadRequest(ApiResponseDto.Fail("One or more selected categories are invalid or inactive."));
                }

                // Only allow removing images that actually belong to this business.
                List<int>? removeImageIds = null;
                var removedImageUrls = new List<string>();
                if (dto.RemoveImageIds != null && dto.RemoveImageIds.Count > 0)
                {
                    var ownedImages = await _businessRepository.GetImagesForBusinessAsync(business.BusinessId);
                    var ownedImageIds = ownedImages.Select(i => i.BusinessImageId).ToHashSet();
                    removeImageIds = dto.RemoveImageIds.Where(ownedImageIds.Contains).Distinct().ToList();
                    removedImageUrls = ownedImages.Where(i => removeImageIds.Contains(i.BusinessImageId)).Select(i => i.ImageUrl).ToList();
                }

                var savedImagePaths = new List<string>();
                try
                {
                    var incomingImages = new List<IFormFile>();
                    if (dto.NewImages != null) incomingImages.AddRange(dto.NewImages);
                    if (dto.Images != null) incomingImages.AddRange(dto.Images);

                    if (incomingImages.Count > 0)
                    {
                        foreach (var image in incomingImages)
                            savedImagePaths.Add(await SaveImageAsync(image));
                    }

                    var updated = await _businessRepository.UpdateBusinessWithDetailsAsync(
                        business.BusinessId, dto, business, categoryIds, dto.Services, removeImageIds, savedImagePaths);

                    if (!updated)
                    {
                        DeleteSavedImageFiles(savedImagePaths);
                        return StatusCode(StatusCodes.Status500InternalServerError,
                            ApiResponseDto.Fail("Failed to update business details."));
                    }

                    // Removed images are gone from the DB now; delete their files too.
                    if (removeImageIds != null && removeImageIds.Count > 0)
                    {
                        var removedUrls = (await _businessRepository.GetImagesForBusinessAsync(business.BusinessId)).Select(i => i.ImageUrl).ToHashSet();
                        DeleteSavedImageFiles(removedImageUrls.Where(u => !removedUrls.Contains(u)));
                    }

                    return Ok(ApiResponseDto.Ok("Business updated successfully."));
                }
                catch
                {
                    DeleteSavedImageFiles(savedImagePaths);
                    throw;
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error updating owner's business.");
                return StatusCode(StatusCodes.Status500InternalServerError,
                    ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }

        // ────────────────────────────────────────────────────────────
        // BUSINESS DASHBOARD (stats + analytics)
        // ────────────────────────────────────────────────────────────

        /// <summary>Counters for "My Business Dashboard": views, inquiries, rating, followers, plan.</summary>
        [HttpGet("my/stats")]
        [Authorize(Roles = "Business")]
        public async Task<IActionResult> GetMyStats()
        {
            try
            {
                var business = await _businessRepository.GetBusinessByOwnerIdAsync(GetUserIdFromToken());
                if (business == null)
                    return NotFound(ApiResponseDto.Fail("You do not have a business registered."));

                var stats = new BusinessStatsDto();
                await _engagementRepository.FillStatsAsync(business.BusinessId, stats);

                var activeSub = await _subscriptionRepository.GetActiveSubscriptionByBusinessIdAsync(business.BusinessId);
                if (activeSub != null)
                {
                    var plan = await _planRepository.GetPlanByIdAsync(activeSub.PlanId);
                    if (plan != null)
                    {
                        stats.PlanName = plan.PlanName;
                        stats.IsPro = plan.Price > 0;
                    }
                }
                return Ok(ApiResponseDto<BusinessStatsDto>.Ok(stats));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error fetching business stats.");
                return StatusCode(StatusCodes.Status500InternalServerError, ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }

        /// <summary>Daily views + inquiries for the last N days (7–90, default 30) for the Business Analytics screen.</summary>
        [HttpGet("my/analytics")]
        [Authorize(Roles = "Business")]
        public async Task<IActionResult> GetMyAnalytics([FromQuery] int days = 30)
        {
            try
            {
                days = Math.Clamp(days, 7, 90);
                var business = await _businessRepository.GetBusinessByOwnerIdAsync(GetUserIdFromToken());
                if (business == null)
                    return NotFound(ApiResponseDto.Fail("You do not have a business registered."));

                var analytics = await _engagementRepository.GetAnalyticsAsync(business.BusinessId, days);
                return Ok(ApiResponseDto<BusinessAnalyticsDto>.Ok(analytics));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error fetching business analytics.");
                return StatusCode(StatusCodes.Status500InternalServerError, ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }

        // ────────────────────────────────────────────────────────────
        // ADMIN ENDPOINTS
        // ────────────────────────────────────────────────────────────

        [HttpGet("admin/all")]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> AdminGetAllBusinesses([FromQuery] string? status)
        {
            try
            {
                List<Business> businesses;
                if (!string.IsNullOrWhiteSpace(status))
                {
                    businesses = await _businessRepository.GetBusinessesByStatusAsync(status.Trim());
                }
                else
                {
                    businesses = await _businessRepository.GetAllBusinessesAsync();
                }

                var dtos = await _composer.ComposeManyAsync(businesses, null);

                return Ok(ApiResponseDto<List<BusinessDto>>.Ok(dtos));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error fetching all businesses for admin.");
                return StatusCode(StatusCodes.Status500InternalServerError,
                    ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }

        [HttpGet("admin/pending")]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> GetPendingBusinesses()
        {
            try
            {
                var businesses = await _businessRepository.GetBusinessesByStatusAsync("Pending");
                var dtos = await _composer.ComposeManyAsync(businesses, null);

                return Ok(ApiResponseDto<List<BusinessDto>>.Ok(dtos));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error fetching pending businesses.");
                return StatusCode(StatusCodes.Status500InternalServerError,
                    ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }

        [HttpGet("admin/{id}")]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> AdminGetBusinessById(int id)
        {
            try
            {
                // Admin can see any business regardless of status
                var business = await _businessRepository.GetBusinessByIdAsync(id);

                if (business == null)
                    return NotFound(ApiResponseDto.Fail("Business not found."));

                return Ok(ApiResponseDto<BusinessDto>.Ok(await ComposeBusinessDtoAsync(business)));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error fetching business {Id} for admin.", id);
                return StatusCode(StatusCodes.Status500InternalServerError,
                    ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }

        [HttpPatch("admin/{id}/approve")]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> ApproveBusiness(int id)
        {
            try
            {
                var adminId = GetUserIdFromToken();
                var business = await _businessRepository.GetBusinessByIdAsync(id);
                if (business == null) return NotFound(ApiResponseDto.Fail("Business not found."));

                var updated = await _businessRepository.UpdateBusinessStatusAsync(id, "Approved", adminId, null);

                if (!updated)
                    return StatusCode(StatusCodes.Status500InternalServerError,
                        ApiResponseDto.Fail("Failed to approve business."));

                await _notifications.NotifyAsync(business.OwnerUserId, "Business approved 🎉",
                    $"\"{business.BusinessName}\" is now live on Connect Guru.",
                    NotificationService.Types.BusinessApproved, "Business", business.BusinessId);

                return Ok(ApiResponseDto.Ok("Business approved successfully."));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error approving business {Id}.", id);
                return StatusCode(StatusCodes.Status500InternalServerError,
                    ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }

        [HttpPatch("admin/{id}/reject")]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> RejectBusiness(int id, [FromBody] RejectBusinessRequestDto dto)
        {
            if (!ModelState.IsValid)
                return BadRequest(ApiResponseDto.Fail("Invalid data provided. Rejection reason is required."));

            try
            {
                var adminId = GetUserIdFromToken();
                var business = await _businessRepository.GetBusinessByIdAsync(id);
                if (business == null) return NotFound(ApiResponseDto.Fail("Business not found."));

                var updated = await _businessRepository.UpdateBusinessStatusAsync(id, "Rejected", adminId, dto.RejectionReason);

                if (!updated)
                    return StatusCode(StatusCodes.Status500InternalServerError,
                        ApiResponseDto.Fail("Failed to reject business."));

                await _notifications.NotifyAsync(business.OwnerUserId, "Business not approved",
                    $"\"{business.BusinessName}\" was not approved: {dto.RejectionReason}",
                    NotificationService.Types.BusinessRejected, "Business", business.BusinessId);

                return Ok(ApiResponseDto.Ok("Business rejected successfully."));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error rejecting business {Id}.", id);
                return StatusCode(StatusCodes.Status500InternalServerError,
                    ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }

        [HttpPatch("admin/{id}/suspend")]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> SuspendBusiness(int id)
        {
            try
            {
                var adminId = GetUserIdFromToken();
                var business = await _businessRepository.GetBusinessByIdAsync(id);
                if (business == null) return NotFound(ApiResponseDto.Fail("Business not found."));

                var updated = await _businessRepository.UpdateBusinessStatusAsync(id, "Suspended", adminId, "Suspended by Admin");

                if (!updated)
                    return StatusCode(StatusCodes.Status500InternalServerError,
                        ApiResponseDto.Fail("Failed to suspend business."));

                await _notifications.NotifyAsync(business.OwnerUserId, "Business suspended",
                    $"\"{business.BusinessName}\" has been suspended. Please contact support.",
                    NotificationService.Types.BusinessSuspended, "Business", business.BusinessId);

                return Ok(ApiResponseDto.Ok("Business suspended successfully."));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error suspending business {Id}.", id);
                return StatusCode(StatusCodes.Status500InternalServerError,
                    ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }
    }
}
