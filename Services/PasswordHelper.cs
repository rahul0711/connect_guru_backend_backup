using System.Security.Cryptography;
using System.Text;

namespace Connect_Guru.Services
{
    /// <summary>
    /// Password storage rules (owner's decision, Dec 2026): passwords are stored in
    /// Users.PasswordHash as PLAIN TEXT so they can be read / changed directly in MySQL.
    ///
    /// Accounts created before this change still hold a BCrypt hash ("$2a$…", "$2b$…", "$2y$…").
    /// Those keep working: Verify() checks them with BCrypt, and the login endpoint re-saves
    /// the password as plain text after the first successful login (see NeedsUpgrade).
    /// To change any password from MySQL:  UPDATE Users SET PasswordHash = 'newpass' WHERE UserId = …;
    /// </summary>
    public static class PasswordHelper
    {
        /// <summary>The value to store in Users.PasswordHash for a new / changed password.</summary>
        public static string ToStored(string plainPassword) => plainPassword;

        /// <summary>True when the stored value is an old BCrypt hash.</summary>
        public static bool IsLegacyHash(string? stored) =>
            !string.IsNullOrEmpty(stored) && stored.Length == 60 &&
            (stored.StartsWith("$2a$") || stored.StartsWith("$2b$") || stored.StartsWith("$2y$"));

        /// <summary>Checks a login attempt against the stored value (plain text or legacy BCrypt).</summary>
        public static bool Verify(string attempt, string? stored)
        {
            if (string.IsNullOrEmpty(stored) || attempt is null) return false;

            if (IsLegacyHash(stored))
            {
                try { return BCrypt.Net.BCrypt.Verify(attempt, stored); }
                catch { return false; }
            }

            // Constant-time compare of the plain-text value.
            var a = Encoding.UTF8.GetBytes(attempt);
            var b = Encoding.UTF8.GetBytes(stored);
            return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b);
        }

        /// <summary>Placeholder for OTP-only accounts (they never log in with a password).</summary>
        public static string RandomPlaceholder() => "otp-" + Guid.NewGuid().ToString("N");
    }
}
