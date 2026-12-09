using Connect_Guru.DTOs;
using Connect_Guru.Models;
using Connect_Guru.Repositories;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Connect_Guru.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    [Authorize]
    public class PlansController : ControllerBase
    {
        private readonly PlanRepository _planRepository;
        private readonly ILogger<PlansController> _logger;

        public PlansController(PlanRepository planRepository, ILogger<PlansController> logger)
        {
            _planRepository = planRepository;
            _logger         = logger;
        }

        private static PlanFeatureDto MapFeatureToDto(PlanFeature f)
        {
            return new PlanFeatureDto
            {
                PlanFeatureId = f.PlanFeatureId,
                PlanId        = f.PlanId,
                FeatureName   = f.FeatureName,
                FeatureValue  = f.FeatureValue,
                CreatedAt     = f.CreatedAt
            };
        }

        private static PlanDto MapPlanToDto(Plan p)
        {
            return new PlanDto
            {
                PlanId         = p.PlanId,
                PlanName       = p.PlanName,
                Price          = p.Price,
                DurationInDays = p.DurationInDays,
                Description    = p.Description,
                IsActive       = p.IsActive,
                CreatedAt      = p.CreatedAt,
                UpdatedAt      = p.UpdatedAt
            };
        }

        private async Task<PlanDto> ComposePlanDtoAsync(Plan plan)
        {
            var dto = MapPlanToDto(plan);
            var features = await _planRepository.GetFeaturesForPlanAsync(plan.PlanId);
            dto.Features = features.Select(MapFeatureToDto).ToList();
            return dto;
        }

        // ────────────────────────────────────────────────────────────
        // PUBLIC/BUSINESS ENDPOINTS
        // ────────────────────────────────────────────────────────────

        [HttpGet]
        [Authorize(Roles = "Business,Admin")]
        public async Task<IActionResult> GetActivePlans()
        {
            try
            {
                var plans = await _planRepository.GetAllPlansAsync(onlyActive: true);
                var dtos = new List<PlanDto>();
                foreach (var plan in plans)
                    dtos.Add(await ComposePlanDtoAsync(plan));

                return Ok(ApiResponseDto<List<PlanDto>>.Ok(dtos));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error fetching active plans.");
                return StatusCode(StatusCodes.Status500InternalServerError,
                    ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }

        [HttpGet("{id}")]
        [Authorize(Roles = "Business,Admin")]
        public async Task<IActionResult> GetActivePlanById(int id)
        {
            try
            {
                var plan = await _planRepository.GetPlanByIdAsync(id);
                if (plan == null || !plan.IsActive)
                    return NotFound(ApiResponseDto.Fail("Plan not found."));

                return Ok(ApiResponseDto<PlanDto>.Ok(await ComposePlanDtoAsync(plan)));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error fetching plan {Id}.", id);
                return StatusCode(StatusCodes.Status500InternalServerError,
                    ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }

        // ────────────────────────────────────────────────────────────
        // ADMIN: PLAN MANAGEMENT
        // ────────────────────────────────────────────────────────────

        [HttpPost]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> CreatePlan([FromBody] CreatePlanRequestDto dto)
        {
            if (!ModelState.IsValid)
                return BadRequest(ApiResponseDto.Fail("Invalid data provided."));

            try
            {
                if (await _planRepository.PlanNameExistsActiveAsync(dto.PlanName.Trim()))
                    return Conflict(ApiResponseDto.Fail("An active plan with this name already exists."));

                var newPlan = new Plan
                {
                    PlanName       = dto.PlanName.Trim(),
                    Price          = dto.Price,
                    DurationInDays = dto.DurationInDays,
                    Description    = dto.Description?.Trim(),
                    IsActive       = true // New plans always start active
                };

                var id = await _planRepository.CreatePlanAsync(newPlan);

                return StatusCode(StatusCodes.Status201Created,
                    ApiResponseDto<object>.Ok(new { PlanId = id }, "Plan created successfully."));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error creating plan.");
                return StatusCode(StatusCodes.Status500InternalServerError,
                    ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }

        [HttpPatch("{id}")]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> UpdatePlan(int id, [FromBody] UpdatePlanRequestDto dto)
        {
            if (!ModelState.IsValid)
                return BadRequest(ApiResponseDto.Fail("Invalid data provided."));

            try
            {
                var existing = await _planRepository.GetPlanByIdAsync(id);
                if (existing == null)
                    return NotFound(ApiResponseDto.Fail("Plan not found."));

                if (!string.IsNullOrWhiteSpace(dto.PlanName) && dto.PlanName.Trim() != existing.PlanName)
                {
                    if (await _planRepository.PlanNameExistsActiveAsync(dto.PlanName.Trim(), excludeId: id))
                        return Conflict(ApiResponseDto.Fail("An active plan with this name already exists."));
                }

                var updated = await _planRepository.UpdatePlanAsync(id, dto, existing);
                if (!updated)
                    return StatusCode(StatusCodes.Status500InternalServerError,
                        ApiResponseDto.Fail("Failed to update plan."));

                return Ok(ApiResponseDto.Ok("Plan updated successfully."));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error updating plan {Id}.", id);
                return StatusCode(StatusCodes.Status500InternalServerError,
                    ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }

        [HttpPatch("{id}/status")]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> UpdatePlanStatus(int id, [FromBody] UpdatePlanStatusRequestDto dto)
        {
            if (!ModelState.IsValid)
                return BadRequest(ApiResponseDto.Fail("Invalid data provided."));

            try
            {
                var existing = await _planRepository.GetPlanByIdAsync(id);
                if (existing == null)
                    return NotFound(ApiResponseDto.Fail("Plan not found."));

                if (dto.IsActive && !existing.IsActive)
                {
                    // Reactivating -- must not collide with another currently-active plan of the same name
                    if (await _planRepository.PlanNameExistsActiveAsync(existing.PlanName, excludeId: id))
                        return Conflict(ApiResponseDto.Fail("Another active plan with this name already exists."));
                }

                var updated = await _planRepository.UpdatePlanStatusAsync(id, dto.IsActive);
                if (!updated)
                    return StatusCode(StatusCodes.Status500InternalServerError,
                        ApiResponseDto.Fail("Failed to update plan status."));

                return Ok(ApiResponseDto.Ok($"Plan {(dto.IsActive ? "activated" : "deactivated")} successfully."));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error updating status for plan {Id}.", id);
                return StatusCode(StatusCodes.Status500InternalServerError,
                    ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }

        [HttpDelete("{id}")]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> DeletePlan(int id)
        {
            try
            {
                var existing = await _planRepository.GetPlanByIdAsync(id);
                if (existing == null)
                    return NotFound(ApiResponseDto.Fail("Plan not found."));

                var deleted = await _planRepository.DeletePlanAsync(id);
                if (!deleted)
                    return StatusCode(StatusCodes.Status500InternalServerError,
                        ApiResponseDto.Fail("Failed to delete plan."));

                return Ok(ApiResponseDto.Ok("Plan deleted successfully."));
            }
            catch (InvalidOperationException ex)
            {
                return Conflict(ApiResponseDto.Fail(ex.Message));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error deleting plan {Id}.", id);
                return StatusCode(StatusCodes.Status500InternalServerError,
                    ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }

        // ────────────────────────────────────────────────────────────
        // ADMIN: PLAN FEATURE MANAGEMENT
        // ────────────────────────────────────────────────────────────

        [HttpPost("{id}/features")]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> AddPlanFeature(int id, [FromBody] CreatePlanFeatureRequestDto dto)
        {
            if (!ModelState.IsValid)
                return BadRequest(ApiResponseDto.Fail("Invalid data provided."));

            try
            {
                var plan = await _planRepository.GetPlanByIdAsync(id);
                if (plan == null)
                    return NotFound(ApiResponseDto.Fail("Plan not found."));

                var newFeature = new PlanFeature
                {
                    PlanId       = id,
                    FeatureName  = dto.FeatureName.Trim(),
                    FeatureValue = dto.FeatureValue?.Trim()
                };

                var featureId = await _planRepository.CreatePlanFeatureAsync(newFeature);

                return StatusCode(StatusCodes.Status201Created,
                    ApiResponseDto<object>.Ok(new { PlanFeatureId = featureId }, "Feature added successfully."));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error adding feature to plan {Id}.", id);
                return StatusCode(StatusCodes.Status500InternalServerError,
                    ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }

        [HttpPatch("features/{featureId}")]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> UpdatePlanFeature(int featureId, [FromBody] UpdatePlanFeatureRequestDto dto)
        {
            if (!ModelState.IsValid)
                return BadRequest(ApiResponseDto.Fail("Invalid data provided."));

            try
            {
                var existing = await _planRepository.GetPlanFeatureByIdAsync(featureId);
                if (existing == null)
                    return NotFound(ApiResponseDto.Fail("Plan feature not found."));

                var updated = await _planRepository.UpdatePlanFeatureAsync(featureId, dto);
                if (!updated)
                    return StatusCode(StatusCodes.Status500InternalServerError,
                        ApiResponseDto.Fail("Failed to update feature."));

                return Ok(ApiResponseDto.Ok("Feature updated successfully."));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error updating feature {Id}.", featureId);
                return StatusCode(StatusCodes.Status500InternalServerError,
                    ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }

        [HttpDelete("features/{featureId}")]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> DeletePlanFeature(int featureId)
        {
            try
            {
                var existing = await _planRepository.GetPlanFeatureByIdAsync(featureId);
                if (existing == null)
                    return NotFound(ApiResponseDto.Fail("Plan feature not found."));

                var deleted = await _planRepository.DeletePlanFeatureAsync(featureId);
                if (!deleted)
                    return StatusCode(StatusCodes.Status500InternalServerError,
                        ApiResponseDto.Fail("Failed to delete feature."));

                return Ok(ApiResponseDto.Ok("Feature deleted successfully."));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error deleting feature {Id}.", featureId);
                return StatusCode(StatusCodes.Status500InternalServerError,
                    ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }
    }
}
