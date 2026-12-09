using Connect_Guru.DTOs;
using Connect_Guru.Models;
using Connect_Guru.Repositories;
using Connect_Guru.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Connect_Guru.Controllers
{
    /// <summary>
    /// Banner ads. Public: GET /api/advertisements?placement=Home returns the live banners.
    /// Admin ("Advertisement Management"): list all, add (multipart), edit, toggle active, delete.
    /// </summary>
    [ApiController]
    [Route("api/[controller]")]
    public class AdvertisementsController : ControllerBase
    {
        private readonly AdvertisementRepository _ads;
        private readonly ImageStorageService _images;
        private readonly ILogger<AdvertisementsController> _logger;

        public AdvertisementsController(AdvertisementRepository ads, ImageStorageService images, ILogger<AdvertisementsController> logger)
        {
            _ads = ads;
            _images = images;
            _logger = logger;
        }

        private static AdvertisementDto Map(Advertisement a) => new()
        {
            AdvertisementId = a.AdvertisementId,
            Title           = a.Title,
            BannerImageUrl  = a.BannerImageUrl,
            Placement       = a.Placement,
            TargetUrl       = a.TargetUrl,
            DisplayOrder    = a.DisplayOrder,
            IsActive        = a.IsActive,
            StartDate       = a.StartDate,
            EndDate         = a.EndDate,
            CreatedAt       = a.CreatedAt,
            UpdatedAt       = a.UpdatedAt
        };

        private static string? ValidateWindow(DateTime? start, DateTime? end)
            => start.HasValue && end.HasValue && end < start ? "EndDate must be after StartDate." : null;

        [HttpGet]
        [AllowAnonymous]
        public async Task<IActionResult> GetLive([FromQuery] string? placement)
        {
            try
            {
                var list = await _ads.GetLiveAsync(placement);
                return Ok(ApiResponseDto<List<AdvertisementDto>>.Ok(list.Select(Map).ToList()));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error fetching advertisements.");
                return StatusCode(StatusCodes.Status500InternalServerError, ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }

        [HttpGet("admin/all")]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> GetAll([FromQuery] string? placement)
        {
            try
            {
                var list = await _ads.GetAllAsync(placement);
                return Ok(ApiResponseDto<List<AdvertisementDto>>.Ok(list.Select(Map).ToList()));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error fetching all advertisements.");
                return StatusCode(StatusCodes.Status500InternalServerError, ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }

        [HttpPost]
        [Authorize(Roles = "Admin")]
        [Consumes("multipart/form-data")]
        public async Task<IActionResult> Create([FromForm] CreateAdvertisementRequestDto dto)
        {
            if (!ModelState.IsValid)
            {
                var errors = ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage);
                return BadRequest(ApiResponseDto.Fail(string.Join(" | ", errors)));
            }
            if (ValidateWindow(dto.StartDate, dto.EndDate) is string windowError)
                return BadRequest(ApiResponseDto.Fail(windowError));
            if (ImageStorageService.Validate(dto.Image) is string imageError)
                return BadRequest(ApiResponseDto.Fail(imageError));

            string? url = null;
            try
            {
                url = await _images.SaveAsync(dto.Image!, "ads");
                var id = await _ads.CreateAsync(new Advertisement
                {
                    Title          = dto.Title.Trim(),
                    BannerImageUrl = url,
                    Placement      = dto.Placement,
                    TargetUrl      = string.IsNullOrWhiteSpace(dto.TargetUrl) ? null : dto.TargetUrl.Trim(),
                    DisplayOrder   = dto.DisplayOrder,
                    IsActive       = dto.IsActive,
                    StartDate      = dto.StartDate,
                    EndDate        = dto.EndDate,
                    CreatedBy      = User.GetUserIdOrNull()!.Value
                });
                var created = await _ads.GetByIdAsync(id);
                return StatusCode(StatusCodes.Status201Created, ApiResponseDto<AdvertisementDto>.Ok(Map(created!), "Advertisement created."));
            }
            catch (Exception ex)
            {
                _images.Delete(url);
                _logger.LogError(ex, "Error creating advertisement.");
                return StatusCode(StatusCodes.Status500InternalServerError, ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }

        [HttpPatch("{id:int}")]
        [Authorize(Roles = "Admin")]
        [Consumes("multipart/form-data")]
        public async Task<IActionResult> Update(int id, [FromForm] UpdateAdvertisementRequestDto dto)
        {
            if (!ModelState.IsValid)
            {
                var errors = ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage);
                return BadRequest(ApiResponseDto.Fail(string.Join(" | ", errors)));
            }

            string? newUrl = null;
            try
            {
                var ad = await _ads.GetByIdAsync(id);
                if (ad == null) return NotFound(ApiResponseDto.Fail("Advertisement not found."));

                if (dto.Image != null)
                {
                    if (ImageStorageService.Validate(dto.Image) is string imageError) return BadRequest(ApiResponseDto.Fail(imageError));
                    newUrl = await _images.SaveAsync(dto.Image, "ads");
                }

                var oldUrl = ad.BannerImageUrl;
                if (dto.Title != null)
                {
                    if (string.IsNullOrWhiteSpace(dto.Title)) return BadRequest(ApiResponseDto.Fail("Title cannot be empty."));
                    ad.Title = dto.Title.Trim();
                }
                if (dto.Placement != null) ad.Placement = dto.Placement;
                if (dto.TargetUrl != null) ad.TargetUrl = string.IsNullOrWhiteSpace(dto.TargetUrl) ? null : dto.TargetUrl.Trim();
                if (dto.DisplayOrder.HasValue) ad.DisplayOrder = dto.DisplayOrder.Value;
                if (dto.IsActive.HasValue) ad.IsActive = dto.IsActive.Value;
                if (dto.ClearSchedule) { ad.StartDate = null; ad.EndDate = null; }
                if (dto.StartDate.HasValue) ad.StartDate = dto.StartDate;
                if (dto.EndDate.HasValue) ad.EndDate = dto.EndDate;
                if (newUrl != null) ad.BannerImageUrl = newUrl;

                if (ValidateWindow(ad.StartDate, ad.EndDate) is string windowError)
                {
                    _images.Delete(newUrl);
                    return BadRequest(ApiResponseDto.Fail(windowError));
                }

                await _ads.UpdateAsync(ad);
                if (newUrl != null) _images.Delete(oldUrl);

                return Ok(ApiResponseDto<AdvertisementDto>.Ok(Map((await _ads.GetByIdAsync(id))!), "Advertisement updated."));
            }
            catch (Exception ex)
            {
                _images.Delete(newUrl);
                _logger.LogError(ex, "Error updating advertisement {Id}.", id);
                return StatusCode(StatusCodes.Status500InternalServerError, ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }

        [HttpPatch("{id:int}/status")]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> SetStatus(int id, [FromBody] UpdateAdvertisementStatusRequestDto dto)
        {
            try
            {
                return await _ads.SetActiveAsync(id, dto.IsActive)
                    ? Ok(ApiResponseDto.Ok(dto.IsActive ? "Advertisement activated." : "Advertisement deactivated."))
                    : NotFound(ApiResponseDto.Fail("Advertisement not found."));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error changing status of advertisement {Id}.", id);
                return StatusCode(StatusCodes.Status500InternalServerError, ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }

        [HttpDelete("{id:int}")]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> Delete(int id)
        {
            try
            {
                var ad = await _ads.GetByIdAsync(id);
                if (ad == null) return NotFound(ApiResponseDto.Fail("Advertisement not found."));
                await _ads.DeleteAsync(id);
                _images.Delete(ad.BannerImageUrl);
                return Ok(ApiResponseDto.Ok("Advertisement deleted."));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error deleting advertisement {Id}.", id);
                return StatusCode(StatusCodes.Status500InternalServerError, ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }
    }
}
