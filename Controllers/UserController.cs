using Connect_Guru.DTOs;
using Connect_Guru.Repositories;
using Connect_Guru.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Connect_Guru.Controllers
{
    /// <summary>
    /// Handles authenticated user profile endpoints.
    /// All actions require a valid JWT Bearer token.
    /// Route: /api/user
    /// </summary>
    [ApiController]
    [Route("api/[controller]")]
    [Authorize]
    public class UserController : ControllerBase
    {
        private readonly UserRepository _userRepository;
        private readonly ILogger<UserController> _logger;

        public UserController(
            UserRepository userRepository,
            ILogger<UserController> logger)
        {
            _userRepository = userRepository;
            _logger         = logger;
        }

        // ──────────────────────────────────────────────
        // GET /api/user/profile
        // ──────────────────────────────────────────────

        /// <summary>
        /// Returns the authenticated user's profile.
        /// The UserId is extracted from the JWT — the client does not pass it.
        /// </summary>
        [HttpGet("profile")]
        public async Task<IActionResult> GetProfile()
        {
            var userId = AuthService.GetUserIdFromClaims(User);
            if (userId == 0)
                return Unauthorized(ApiResponseDto.Fail("Invalid token. Please log in again."));

            try
            {
                var user = await _userRepository.GetUserByIdAsync(userId);
                if (user == null)
                    return NotFound(ApiResponseDto.Fail("User not found."));

                var role = await _userRepository.GetUserRoleAsync(userId);

                var profile = new UserProfileDto
                {
                    UserId      = user.UserId,
                    FullName    = user.FullName,
                    Email       = user.Email,
                    PhoneNumber = user.PhoneNumber,
                    Address     = user.Address,
                    City        = user.City,
                    State       = user.State,
                    Country     = user.Country,
                    Pincode     = user.Pincode,
                    Gender      = user.Gender,
                    DateOfBirth = user.DateOfBirth,
                    Latitude    = user.Latitude,
                    Longitude   = user.Longitude,
                    Status      = user.Status,
                    Role        = role,
                    CreatedAt   = user.CreatedAt,
                    UpdatedAt   = user.UpdatedAt,
                };

                return Ok(ApiResponseDto<UserProfileDto>.Ok(profile));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error fetching profile for UserId={UserId}", userId);
                return StatusCode(StatusCodes.Status500InternalServerError,
                    ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }

        // ──────────────────────────────────────────────
        // PATCH /api/user/profile
        // ──────────────────────────────────────────────

        /// <summary>
        /// Partially updates the authenticated user's profile.
        /// Only fields included in the request body are updated.
        /// Omitted or null fields are left unchanged in the database.
        /// </summary>
        [HttpPatch("profile")]
        public async Task<IActionResult> UpdateProfile([FromBody] UpdateProfileRequestDto dto)
        {
            var userId = AuthService.GetUserIdFromClaims(User);
            if (userId == 0)
                return Unauthorized(ApiResponseDto.Fail("Invalid token. Please log in again."));

            try
            {
                // Verify the user still exists
                var existing = await _userRepository.GetUserByIdAsync(userId);
                if (existing == null)
                    return NotFound(ApiResponseDto.Fail("User not found."));

                // Only check for duplicate phone if a NEW phone number was provided
                if (!string.IsNullOrWhiteSpace(dto.PhoneNumber) &&
                    dto.PhoneNumber.Trim() != existing.PhoneNumber)
                {
                    if (await _userRepository.PhoneExistsAsync(dto.PhoneNumber.Trim(), excludeUserId: userId))
                        return Conflict(ApiResponseDto.Fail("This phone number is already in use by another account."));
                }

                // Email change: validate uniqueness. Empty string = leave unchanged.
                if (dto.Email != null)
                {
                    var newEmail = dto.Email.Trim().ToLowerInvariant();
                    if (newEmail.Length == 0)
                        dto.Email = null;
                    else if (newEmail != existing.Email && await _userRepository.EmailExistsAsync(newEmail, excludeUserId: userId))
                        return Conflict(ApiResponseDto.Fail("This email is already in use by another account."));
                }

                // Handle role switching if requested (only allow switching between User and Business)
                if (!string.IsNullOrWhiteSpace(dto.Role))
                {
                    var requestedRole = dto.Role.Trim();
                    if (string.Equals(requestedRole, "Business", StringComparison.OrdinalIgnoreCase))
                    {
                        await _userRepository.UpdateUserRoleAsync(userId, "Business");
                    }
                    else if (string.Equals(requestedRole, "User", StringComparison.OrdinalIgnoreCase))
                    {
                        await _userRepository.UpdateUserRoleAsync(userId, "User");
                    }
                    else
                    {
                        return BadRequest(ApiResponseDto.Fail("Role can only be updated to 'User' or 'Business'."));
                    }
                }

                var updated = await _userRepository.UpdateUserAsync(userId, dto);
                if (!updated)
                    return StatusCode(StatusCodes.Status500InternalServerError,
                        ApiResponseDto.Fail("Profile could not be updated."));

                _logger.LogInformation("Profile partially updated for UserId={UserId}", userId);

                return Ok(ApiResponseDto.Ok("Profile updated successfully. Please log in again to receive a fresh token with your new role."));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error updating profile for UserId={UserId}", userId);
                return StatusCode(StatusCodes.Status500InternalServerError,
                    ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }
    }
}
