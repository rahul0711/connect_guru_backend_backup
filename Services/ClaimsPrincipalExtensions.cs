using System.Security.Claims;

namespace Connect_Guru.Services
{
    public static class ClaimsPrincipalExtensions
    {
        /// <summary>The caller's UserId, or null when the request is anonymous / the token has no valid id.</summary>
        public static int? GetUserIdOrNull(this ClaimsPrincipal user)
        {
            if (user?.Identity?.IsAuthenticated != true) return null;
            var id = AuthService.GetUserIdFromClaims(user);
            return id > 0 ? id : null;
        }
    }
}
