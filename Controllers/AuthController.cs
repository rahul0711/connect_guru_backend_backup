using Connect_Guru.DTOs;
using Connect_Guru.Models;
using Connect_Guru.Repositories;
using Connect_Guru.Services;
using Microsoft.AspNetCore.Mvc;

namespace Connect_Guru.Controllers
{
    /// <summary>
    /// Handles public authentication endpoints: Register and Login.
    /// Route: /api/auth
    /// </summary>
    [ApiController]
    [Route("api/[controller]")]
    public class AuthController : ControllerBase
    {
        private readonly UserRepository _userRepository;
        private readonly AuthService _authService;
        private readonly OtpService _otpService;
        private readonly SmsService _smsService;
        private readonly ILogger<AuthController> _logger;

        public AuthController(
            UserRepository userRepository,
            AuthService authService,
            OtpService otpService,
            SmsService smsService,
            ILogger<AuthController> logger)
        {
            _userRepository = userRepository;
            _authService    = authService;
            _otpService     = otpService;
            _smsService     = smsService;
            _logger         = logger;
        }

        // ──────────────────────────────────────────────
        // POST /api/auth/register
        // ──────────────────────────────────────────────

        /// <summary>
        /// Registers a new user. Hashes the password, checks for duplicates,
        /// creates the user, and assigns the "User" role.
        /// </summary>
        [HttpPost("register")]
        public async Task<IActionResult> Register([FromBody] RegisterRequestDto dto)
        {
            if (!ModelState.IsValid)
            {
                var errors = ModelState.Values
                    .SelectMany(v => v.Errors)
                    .Select(e => e.ErrorMessage);
                return BadRequest(ApiResponseDto<object>.Fail(string.Join(" | ", errors)));
            }

            try
            {
                var emailValue = !string.IsNullOrWhiteSpace(dto.Email) ? dto.Email.Trim().ToLowerInvariant() : string.Empty;

                // Duplicate email check (only if email was provided)
                if (!string.IsNullOrEmpty(emailValue) && await _userRepository.EmailExistsAsync(emailValue))
                    return Conflict(ApiResponseDto.Fail("An account with this email already exists."));

                // Duplicate phone check
                if (await _userRepository.PhoneExistsAsync(dto.PhoneNumber.Trim()))
                    return Conflict(ApiResponseDto.Fail("An account with this phone number already exists."));

                // Passwords are stored as plain text (see Services/PasswordHelper.cs)
                var passwordHash = PasswordHelper.ToStored(dto.Password);

                var newUser = new User
                {
                    FullName     = dto.FullName.Trim(),
                    Email        = emailValue,
                    PhoneNumber  = dto.PhoneNumber.Trim(),
                    PasswordHash = passwordHash,
                    Address      = dto.Address?.Trim(),
                    City         = dto.City?.Trim(),
                    State        = dto.State?.Trim(),
                    Country      = dto.Country?.Trim(),
                    Pincode      = dto.Pincode?.Trim(),
                    Gender       = dto.Gender?.Trim(),
                    DateOfBirth  = dto.DateOfBirth,
                };

                // Insert user and get the new UserId
                var userId = await _userRepository.CreateUserAsync(newUser);

                // Validate role selection: Allow "User" or "Business" (defaults to "User" if omitted)
                var roleInput = dto.Role?.Trim();
                string requestedRole = "User";

                if (!string.IsNullOrEmpty(roleInput))
                {
                    if (string.Equals(roleInput, "Business", StringComparison.OrdinalIgnoreCase))
                    {
                        requestedRole = "Business";
                    }
                    else if (string.Equals(roleInput, "User", StringComparison.OrdinalIgnoreCase))
                    {
                        requestedRole = "User";
                    }
                    else
                    {
                        return BadRequest(ApiResponseDto.Fail("Invalid role specified. Role must be either 'User' or 'Business'."));
                    }
                }

                var roleId = await _userRepository.GetOrCreateRoleAsync(requestedRole);
                await _userRepository.AssignRoleAsync(userId, roleId);

                _logger.LogInformation("New user registered: UserId={UserId}, Email={Email}", userId, newUser.Email);

                return StatusCode(StatusCodes.Status201Created,
                    ApiResponseDto<object>.Ok(
                        new { UserId = userId },
                        "Registration successful. You can now log in."));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error during user registration.");
                return StatusCode(StatusCodes.Status500InternalServerError,
                    ApiResponseDto.Fail("An unexpected error occurred. Please try again."));
            }
        }

        // ──────────────────────────────────────────────
        // POST /api/auth/login
        // ──────────────────────────────────────────────

        /// <summary>
        /// Authenticates a user by email and password.
        /// Returns a JWT token on success.
        /// </summary>
        [HttpPost("login")]
        public async Task<IActionResult> Login([FromBody] LoginRequestDto dto)
        {
            if (!ModelState.IsValid)
            {
                var errors = ModelState.Values
                    .SelectMany(v => v.Errors)
                    .Select(e => e.ErrorMessage);
                return BadRequest(ApiResponseDto<object>.Fail(string.Join(" | ", errors)));
            }

            try
            {
                // Fetch user by Email or Phone Number (includes PasswordHash for verification)
                var user = await _userRepository.GetUserByEmailOrPhoneAsync(dto.Email.Trim().ToLowerInvariant());

                // Generic message to avoid revealing whether the email exists
                if (user == null)
                    return Unauthorized(ApiResponseDto.Fail("Invalid email or password."));

                // Verify password (plain text, or a legacy BCrypt hash from older accounts)
                if (!PasswordHelper.Verify(dto.Password, user.PasswordHash))
                    return Unauthorized(ApiResponseDto.Fail("Invalid email or password."));

                // Older accounts still hold a BCrypt hash: re-save the password as plain text.
                if (PasswordHelper.IsLegacyHash(user.PasswordHash))
                {
                    try { await _userRepository.UpdatePasswordHashAsync(user.UserId, PasswordHelper.ToStored(dto.Password)); }
                    catch (Exception upgradeEx) { _logger.LogWarning(upgradeEx, "Could not convert legacy password for UserId={UserId}.", user.UserId); }
                }

                // Block inactive accounts
                if (!string.Equals(user.Status, "Active", StringComparison.OrdinalIgnoreCase))
                    return Unauthorized(ApiResponseDto.Fail("Your account is not active. Please contact support."));

                // Fetch the user's role
                var role = await _userRepository.GetUserRoleAsync(user.UserId);

                // Generate JWT
                var (token, expiresAt) = _authService.GenerateJwtToken(user.UserId, role);

                _logger.LogInformation("User logged in: UserId={UserId}", user.UserId);

                var response = new LoginResponseDto
                {
                    Token    = token,
                    UserId   = user.UserId,
                    FullName = user.FullName,
                    Email    = user.Email,
                    Role     = role,
                    ExpiresAt = expiresAt,
                };

                return Ok(ApiResponseDto<LoginResponseDto>.Ok(response, "Login successful."));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error during login.");
                return StatusCode(StatusCodes.Status500InternalServerError,
                    ApiResponseDto.Fail("An unexpected error occurred. Please try again."));
            }
        }

        // ──────────────────────────────────────────────
        // POST /api/auth/send-otp
        // ──────────────────────────────────────────────

        /// <summary>
        /// Sends a 6-digit OTP to the given mobile number. Used as the first step of both
        /// OTP registration and OTP login -- the same endpoint serves both flows.
        /// </summary>
        [HttpPost("send-otp")]
        public async Task<IActionResult> SendOtp([FromBody] SendOtpRequestDto dto)
        {
            if (!ModelState.IsValid)
            {
                var errors = ModelState.Values
                    .SelectMany(v => v.Errors)
                    .Select(e => e.ErrorMessage);
                return BadRequest(ApiResponseDto<object>.Fail(string.Join(" | ", errors)));
            }

            try
            {
                var mobileNumber = dto.MobileNumber.Trim();
                var otp = _otpService.GenerateAndStore(mobileNumber);

                await _smsService.SendOtpAsync(mobileNumber, otp);

                _logger.LogInformation("OTP sent to {MobileNumber}.", mobileNumber);
                return Ok(ApiResponseDto.Ok("OTP sent successfully."));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error sending OTP to {MobileNumber}.", dto.MobileNumber);
                // Surface the SMS gateway's own error text (e.g. "Insufficient balance") instead of
                // a generic message, so the real reason is visible to whoever is testing/debugging this.
                return StatusCode(StatusCodes.Status502BadGateway,
                    ApiResponseDto.Fail(ex.Message));
            }
        }

        // ──────────────────────────────────────────────
        // POST /api/auth/register-otp
        // ──────────────────────────────────────────────

        /// <summary>
        /// Minimal sign-up: FullName + MobileNumber (+ optional Gender/DateOfBirth/Email), verified by OTP.
        /// No password is involved -- these accounts always authenticate via OTP from now on.
        /// Returns a JWT immediately so the app can send the user straight into the "complete your
        /// profile" flow, the same way Amazon/most apps handle first-run onboarding.
        /// </summary>
        [HttpPost("register-otp")]
        public async Task<IActionResult> RegisterWithOtp([FromBody] RegisterWithOtpRequestDto dto)
        {
            if (!ModelState.IsValid)
            {
                var errors = ModelState.Values
                    .SelectMany(v => v.Errors)
                    .Select(e => e.ErrorMessage);
                return BadRequest(ApiResponseDto<object>.Fail(string.Join(" | ", errors)));
            }

            try
            {
                var mobileNumber = dto.MobileNumber.Trim();

                if (!_otpService.VerifyAndConsume(mobileNumber, dto.Otp.Trim()))
                    return BadRequest(ApiResponseDto.Fail("Invalid or expired OTP."));

                if (await _userRepository.PhoneExistsAsync(mobileNumber))
                    return Conflict(ApiResponseDto.Fail("An account with this mobile number already exists."));

                var emailValue = !string.IsNullOrWhiteSpace(dto.Email) ? dto.Email!.Trim().ToLowerInvariant() : string.Empty;
                if (!string.IsNullOrEmpty(emailValue) && await _userRepository.EmailExistsAsync(emailValue))
                    return Conflict(ApiResponseDto.Fail("An account with this email already exists."));

                // OTP-registered accounts never log in with a password -- this value is random,
                // never told to anyone, and only exists to satisfy the NOT NULL column.
                var placeholderPasswordHash = PasswordHelper.RandomPlaceholder();

                var newUser = new User
                {
                    FullName     = dto.FullName.Trim(),
                    Email        = emailValue,
                    PhoneNumber  = mobileNumber,
                    PasswordHash = placeholderPasswordHash,
                    Gender       = dto.Gender?.Trim(),
                    DateOfBirth  = dto.DateOfBirth,
                };

                var userId = await _userRepository.CreateUserAsync(newUser);

                var roleId = await _userRepository.GetOrCreateRoleAsync("User");
                await _userRepository.AssignRoleAsync(userId, roleId);

                var (token, expiresAt) = _authService.GenerateJwtToken(userId, "User");

                _logger.LogInformation("New user registered via OTP: UserId={UserId}, Phone={Phone}", userId, mobileNumber);

                var response = new LoginResponseDto
                {
                    Token     = token,
                    UserId    = userId,
                    FullName  = newUser.FullName,
                    Email     = newUser.Email,
                    Role      = "User",
                    ExpiresAt = expiresAt,
                };

                return StatusCode(StatusCodes.Status201Created,
                    ApiResponseDto<LoginResponseDto>.Ok(response, "Registration successful."));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error during OTP registration.");
                return StatusCode(StatusCodes.Status500InternalServerError,
                    ApiResponseDto.Fail("An unexpected error occurred. Please try again."));
            }
        }

        // ──────────────────────────────────────────────
        // POST /api/auth/login-otp
        // ──────────────────────────────────────────────

        /// <summary>
        /// Logs in by mobile number + OTP -- no password needed. If no account exists yet for this
        /// number, one is auto-created on the spot (everything except PhoneNumber left blank/null) so
        /// a brand-new user can get straight in with just their phone, then fill in the rest of their
        /// profile afterward via PATCH /api/User/profile -- the same "phone first, profile later"
        /// pattern used by register-otp, just without requiring FullName/etc. up front.
        /// </summary>
        [HttpPost("login-otp")]
        public async Task<IActionResult> LoginWithOtp([FromBody] LoginWithOtpRequestDto dto)
        {
            if (!ModelState.IsValid)
            {
                var errors = ModelState.Values
                    .SelectMany(v => v.Errors)
                    .Select(e => e.ErrorMessage);
                return BadRequest(ApiResponseDto<object>.Fail(string.Join(" | ", errors)));
            }

            try
            {
                var mobileNumber = dto.MobileNumber.Trim();

                if (!_otpService.VerifyAndConsume(mobileNumber, dto.Otp.Trim()))
                    return BadRequest(ApiResponseDto.Fail("Invalid or expired OTP."));

                var user = await _userRepository.GetUserByEmailOrPhoneAsync(mobileNumber);
                var isNewUser = user == null;

                if (user == null)
                {
                    // First time this number has ever verified an OTP -- auto-provision a bare account.
                    // OTP accounts never use password login, so this value is random and never disclosed.
                    var placeholderPasswordHash = PasswordHelper.RandomPlaceholder();

                    var newUser = new User
                    {
                        FullName     = string.Empty,
                        Email        = string.Empty,
                        PhoneNumber  = mobileNumber,
                        PasswordHash = placeholderPasswordHash,
                    };

                    var userId = await _userRepository.CreateUserAsync(newUser);

                    var roleId = await _userRepository.GetOrCreateRoleAsync("User");
                    await _userRepository.AssignRoleAsync(userId, roleId);

                    user = await _userRepository.GetUserByIdAsync(userId);
                    if (user == null)
                        return StatusCode(StatusCodes.Status500InternalServerError,
                            ApiResponseDto.Fail("Could not create your account. Please try again."));

                    _logger.LogInformation("New user auto-created via OTP login: UserId={UserId}, Phone={Phone}", userId, mobileNumber);
                }

                if (!string.Equals(user.Status, "Active", StringComparison.OrdinalIgnoreCase))
                    return Unauthorized(ApiResponseDto.Fail("Your account is not active. Please contact support."));

                var role = await _userRepository.GetUserRoleAsync(user.UserId);
                var (token, expiresAt) = _authService.GenerateJwtToken(user.UserId, role);

                _logger.LogInformation("User logged in via OTP: UserId={UserId}", user.UserId);

                var response = new LoginResponseDto
                {
                    Token     = token,
                    UserId    = user.UserId,
                    FullName  = user.FullName,
                    Email     = user.Email,
                    Role      = role,
                    ExpiresAt = expiresAt,
                };

                return Ok(ApiResponseDto<LoginResponseDto>.Ok(response,
                    isNewUser ? "Account created and logged in successfully." : "Login successful."));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error during OTP login.");
                return StatusCode(StatusCodes.Status500InternalServerError,
                    ApiResponseDto.Fail("An unexpected error occurred. Please try again."));
            }
        }
            // ──────────────────────────────────────────────
        // POST /api/auth/forgot-password  +  /reset-password
        // ──────────────────────────────────────────────

        /// <summary>
        /// Step 1 of "Forgot Password": sends an OTP to the registered mobile number.
        /// Always answers with the same message whether or not the number is registered,
        /// so this endpoint can't be used to discover which numbers have accounts.
        /// </summary>
        [HttpPost("forgot-password")]
        public async Task<IActionResult> ForgotPassword([FromBody] ForgotPasswordRequestDto dto)
        {
            if (!ModelState.IsValid)
            {
                var errors = ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage);
                return BadRequest(ApiResponseDto<object>.Fail(string.Join(" | ", errors)));
            }

            const string genericMessage = "If this number is registered, an OTP has been sent.";
            try
            {
                var mobileNumber = dto.MobileNumber.Trim();
                var user = await _userRepository.GetUserByEmailOrPhoneAsync(mobileNumber);
                if (user == null || user.PhoneNumber != mobileNumber)
                    return Ok(ApiResponseDto.Ok(genericMessage));

                var otp = _otpService.GenerateAndStore(mobileNumber, "reset");
                try
                {
                    await _smsService.SendOtpAsync(mobileNumber, otp);
                    _logger.LogInformation("Password-reset OTP sent for UserId={UserId}.", user.UserId);
                }
                catch (Exception smsEx)
                {
                    // Same answer as for unknown numbers, so an SMS outage can't reveal which numbers are registered.
                    _logger.LogError(smsEx, "Could not send password-reset OTP for UserId={UserId}.", user.UserId);
                }
                return Ok(ApiResponseDto.Ok(genericMessage));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error during forgot-password.");
                return Ok(ApiResponseDto.Ok(genericMessage));
            }
        }

        /// <summary>Step 2: verify the OTP and set a new password (min 8 characters).</summary>
        [HttpPost("reset-password")]
        public async Task<IActionResult> ResetPassword([FromBody] ResetPasswordRequestDto dto)
        {
            if (!ModelState.IsValid)
            {
                var errors = ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage);
                return BadRequest(ApiResponseDto<object>.Fail(string.Join(" | ", errors)));
            }

            try
            {
                var mobileNumber = dto.MobileNumber.Trim();
                if (!_otpService.VerifyAndConsume(mobileNumber, dto.Otp.Trim(), "reset"))
                    return BadRequest(ApiResponseDto.Fail("Invalid or expired OTP."));

                var user = await _userRepository.GetUserByEmailOrPhoneAsync(mobileNumber);
                if (user == null || user.PhoneNumber != mobileNumber)
                    return BadRequest(ApiResponseDto.Fail("Invalid or expired OTP."));

                if (!string.Equals(user.Status, "Active", StringComparison.OrdinalIgnoreCase))
                    return Unauthorized(ApiResponseDto.Fail("Your account is not active. Please contact support."));

                await _userRepository.UpdatePasswordHashAsync(user.UserId, PasswordHelper.ToStored(dto.NewPassword));
                _logger.LogInformation("Password reset for UserId={UserId}.", user.UserId);
                return Ok(ApiResponseDto.Ok("Password updated. You can now log in with your new password."));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error resetting password.");
                return StatusCode(StatusCodes.Status500InternalServerError,
                    ApiResponseDto.Fail("An unexpected error occurred. Please try again."));
            }
        }
    }
}
