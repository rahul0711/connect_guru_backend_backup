using Microsoft.IdentityModel.Tokens;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;

namespace Connect_Guru.Services
{
    /// <summary>
    /// Generates and validates JWT tokens for mobile app authentication.
    /// </summary>
    public class AuthService
    {
        private readonly string _secretKey;
        private readonly string _issuer;
        private readonly string _audience;
        private readonly int _expiryInDays;

        public AuthService(IConfiguration configuration)
        {
            var jwt = configuration.GetSection("JwtSettings");
            _secretKey    = jwt["SecretKey"]    ?? throw new InvalidOperationException("JwtSettings:SecretKey is not configured.");
            _issuer       = jwt["Issuer"]       ?? "ConnectGuruAPI";
            _audience     = jwt["Audience"]     ?? "ConnectGuruMobileApp";
            _expiryInDays = int.TryParse(jwt["ExpiryInDays"], out var days) ? days : 30;
        }

        /// <summary>
        /// Creates a signed JWT containing UserId and Role claims.
        /// </summary>
        /// <param name="userId">The authenticated user's Id.</param>
        /// <param name="role">The user's primary role (e.g. "User").</param>
        /// <returns>Signed JWT token string and expiry time.</returns>
        public (string Token, DateTime ExpiresAt) GenerateJwtToken(int userId, string role)
        {
            var expiresAt = DateTime.UtcNow.AddDays(_expiryInDays);

            var claims = new[]
            {
                new Claim(JwtRegisteredClaimNames.Sub, userId.ToString()),
                new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
                new Claim(ClaimTypes.NameIdentifier, userId.ToString()),
                new Claim(ClaimTypes.Role, role),
                new Claim("userId", userId.ToString()),
                new Claim("role", role),
            };

            var key   = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_secretKey));
            var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

            var token = new JwtSecurityToken(
                issuer:             _issuer,
                audience:           _audience,
                claims:             claims,
                notBefore:          DateTime.UtcNow,
                expires:            expiresAt,
                signingCredentials: creds
            );

            return (new JwtSecurityTokenHandler().WriteToken(token), expiresAt);
        }

        /// <summary>
        /// Extracts the UserId claim from a validated ClaimsPrincipal.
        /// Returns 0 if the claim is missing or invalid.
        /// </summary>
        public static int GetUserIdFromClaims(ClaimsPrincipal principal)
        {
            var claim = principal.FindFirst("userId")
                     ?? principal.FindFirst(ClaimTypes.NameIdentifier);

            return int.TryParse(claim?.Value, out var id) ? id : 0;
        }
    }
}
