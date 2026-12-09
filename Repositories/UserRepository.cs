using Connect_Guru.DTOs;
using Connect_Guru.Models;
using MySql.Data.MySqlClient;

namespace Connect_Guru.Repositories
{
    /// <summary>
    /// Handles all MySQL operations for the User Management module.
    /// Uses MySql.Data.MySqlClient directly — no ORM.
    /// All queries use parameterized inputs to prevent SQL injection.
    /// </summary>
    public class UserRepository
    {
        private readonly string _connectionString;

        public UserRepository(IConfiguration configuration)
        {
            _connectionString = configuration.GetConnectionString("DefaultConnection")
                ?? throw new InvalidOperationException("Connection string 'DefaultConnection' is not configured.");
        }

        // ──────────────────────────────────────────────
        // HELPERS
        // ──────────────────────────────────────────────

        private MySqlConnection CreateConnection() => new MySqlConnection(_connectionString);

        /// <summary>
        /// Maps a MySqlDataReader row to a User object.
        /// </summary>
        private static User MapUser(MySqlDataReader reader)
        {
            return new User
            {
                UserId       = reader.GetInt32("UserId"),
                FullName     = reader.GetString("FullName"),
                Email        = reader.GetString("Email"),
                PhoneNumber  = reader.GetString("PhoneNumber"),
                PasswordHash = reader.GetString("PasswordHash"),
                Address      = reader.IsDBNull(reader.GetOrdinal("Address"))     ? null : reader.GetString("Address"),
                City         = reader.IsDBNull(reader.GetOrdinal("City"))        ? null : reader.GetString("City"),
                State        = reader.IsDBNull(reader.GetOrdinal("State"))       ? null : reader.GetString("State"),
                Country      = reader.IsDBNull(reader.GetOrdinal("Country"))     ? null : reader.GetString("Country"),
                Pincode      = reader.IsDBNull(reader.GetOrdinal("Pincode"))     ? null : reader.GetString("Pincode"),
                Gender       = reader.IsDBNull(reader.GetOrdinal("Gender"))      ? null : reader.GetString("Gender"),
                DateOfBirth  = reader.IsDBNull(reader.GetOrdinal("DateOfBirth")) ? null : reader.GetDateTime("DateOfBirth"),
                Latitude     = reader.IsDBNull(reader.GetOrdinal("Latitude"))    ? null : reader.GetDecimal("Latitude"),
                Longitude    = reader.IsDBNull(reader.GetOrdinal("Longitude"))   ? null : reader.GetDecimal("Longitude"),
                Status       = reader.GetString("Status"),
                CreatedAt    = reader.GetDateTime("CreatedAt"),
                UpdatedAt    = reader.GetDateTime("UpdatedAt"),
            };
        }

        // ──────────────────────────────────────────────
        // DUPLICATE CHECKS
        // ──────────────────────────────────────────────

        /// <summary>
        /// Returns true if the email is already registered.
        /// </summary>
        public async Task<bool> EmailExistsAsync(string email, int? excludeUserId = null)
        {
            var sql = excludeUserId.HasValue
                ? "SELECT COUNT(*) FROM Users WHERE Email = @Email AND UserId != @ExcludeId"
                : "SELECT COUNT(*) FROM Users WHERE Email = @Email";
            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("@Email", email);
            if (excludeUserId.HasValue)
                cmd.Parameters.AddWithValue("@ExcludeId", excludeUserId.Value);
            var count = Convert.ToInt64(await cmd.ExecuteScalarAsync());
            return count > 0;
        }

        /// <summary>
        /// Returns true if the phone number is already in use.
        /// Optionally excludes a specific UserId (used during profile update).
        /// </summary>
        public async Task<bool> PhoneExistsAsync(string phoneNumber, int? excludeUserId = null)
        {
            var sql = excludeUserId.HasValue
                ? "SELECT COUNT(*) FROM Users WHERE PhoneNumber = @Phone AND UserId != @ExcludeId"
                : "SELECT COUNT(*) FROM Users WHERE PhoneNumber = @Phone";

            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("@Phone", phoneNumber);
            if (excludeUserId.HasValue)
                cmd.Parameters.AddWithValue("@ExcludeId", excludeUserId.Value);

            var count = Convert.ToInt64(await cmd.ExecuteScalarAsync());
            return count > 0;
        }

        // ──────────────────────────────────────────────
        // CREATE USER
        // ──────────────────────────────────────────────

        /// <summary>
        /// Inserts a new user and returns the auto-generated UserId.
        /// </summary>
        public async Task<int> CreateUserAsync(User user)
        {
            const string sql = @"
                INSERT INTO Users
                    (FullName, Email, PhoneNumber, PasswordHash,
                     Address, City, State, Country, Pincode,
                     Gender, DateOfBirth, Status, CreatedAt, UpdatedAt)
                VALUES
                    (@FullName, @Email, @PhoneNumber, @PasswordHash,
                     @Address, @City, @State, @Country, @Pincode,
                     @Gender, @DateOfBirth, 'Active', NOW(), NOW());
                SELECT LAST_INSERT_ID();";

            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);

            cmd.Parameters.AddWithValue("@FullName",     user.FullName);
            cmd.Parameters.AddWithValue("@Email",        user.Email);
            cmd.Parameters.AddWithValue("@PhoneNumber",  user.PhoneNumber);
            cmd.Parameters.AddWithValue("@PasswordHash", user.PasswordHash);
            cmd.Parameters.AddWithValue("@Address",      (object?)user.Address     ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@City",         (object?)user.City        ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@State",        (object?)user.State       ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@Country",      (object?)user.Country     ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@Pincode",      (object?)user.Pincode     ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@Gender",       (object?)user.Gender      ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@DateOfBirth",  (object?)user.DateOfBirth ?? DBNull.Value);

            var newId = Convert.ToInt32(await cmd.ExecuteScalarAsync());
            return newId;
        }

        // ──────────────────────────────────────────────
        // ROLES
        // ──────────────────────────────────────────────

        /// <summary>
        /// Returns the RoleId for a given role name, or null if not found.
        /// </summary>
        public async Task<int?> GetRoleIdByNameAsync(string roleName)
        {
            const string sql = "SELECT RoleId FROM Roles WHERE RoleName = @RoleName LIMIT 1";
            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("@RoleName", roleName);
            var result = await cmd.ExecuteScalarAsync();
            return result == null || result == DBNull.Value ? null : Convert.ToInt32(result);
        }

        /// <summary>
        /// Creates the role if it does not exist, then returns the RoleId.
        /// </summary>
        public async Task<int> GetOrCreateRoleAsync(string roleName)
        {
            var existingId = await GetRoleIdByNameAsync(roleName);
            if (existingId.HasValue) return existingId.Value;

            const string sql = "INSERT INTO Roles (RoleName) VALUES (@RoleName); SELECT LAST_INSERT_ID();";
            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("@RoleName", roleName);
            return Convert.ToInt32(await cmd.ExecuteScalarAsync());
        }

        /// <summary>
        /// Assigns a role to a user in the UserRoles table.
        /// </summary>
        public async Task AssignRoleAsync(int userId, int roleId)
        {
            const string sql = @"
                INSERT INTO UserRoles (UserId, RoleId, CreatedAt)
                VALUES (@UserId, @RoleId, NOW())";

            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("@UserId", userId);
            cmd.Parameters.AddWithValue("@RoleId", roleId);
            await cmd.ExecuteNonQueryAsync();
        }

        /// <summary>
        /// Updates the role mapping for a user in UserRoles.
        /// </summary>
        public async Task UpdateUserRoleAsync(int userId, string newRoleName)
        {
            var roleId = await GetOrCreateRoleAsync(newRoleName);
            const string sql = @"
                UPDATE UserRoles 
                SET RoleId = @RoleId 
                WHERE UserId = @UserId";

            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("@RoleId", roleId);
            cmd.Parameters.AddWithValue("@UserId", userId);

            var rows = await cmd.ExecuteNonQueryAsync();
            if (rows == 0)
            {
                await AssignRoleAsync(userId, roleId);
            }
        }

        /// <summary>
        /// Returns the primary role name for a user.
        /// </summary>
        public async Task<string> GetUserRoleAsync(int userId)
        {
            const string sql = @"
                SELECT r.RoleName
                FROM UserRoles ur
                INNER JOIN Roles r ON r.RoleId = ur.RoleId
                WHERE ur.UserId = @UserId
                LIMIT 1";

            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("@UserId", userId);
            var result = await cmd.ExecuteScalarAsync();
            return result?.ToString() ?? "User";
        }

        // ──────────────────────────────────────────────
        // FETCH USER
        // ──────────────────────────────────────────────

        /// <summary>
        /// Returns a User by email or phone number (includes PasswordHash for login verification only).
        /// </summary>
        public async Task<User?> GetUserByEmailOrPhoneAsync(string identifier)
        {
            const string sql = "SELECT * FROM Users WHERE Email = @Identifier OR PhoneNumber = @Identifier LIMIT 1";
            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("@Identifier", identifier);

            await using var reader = (MySqlDataReader)await cmd.ExecuteReaderAsync();
            if (await reader.ReadAsync())
                return MapUser(reader);

            return null;
        }

        /// <summary>
        /// Returns a User by email (includes PasswordHash for login verification only).
        /// </summary>
        public async Task<User?> GetUserByEmailAsync(string email)
        {
            const string sql = "SELECT * FROM Users WHERE Email = @Email LIMIT 1";
            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("@Email", email);

            await using var reader = (MySqlDataReader)await cmd.ExecuteReaderAsync();
            if (await reader.ReadAsync())
                return MapUser(reader);

            return null;
        }

        /// <summary>
        /// Returns a User by UserId (includes PasswordHash internally; strip before returning to client).
        /// </summary>
        public async Task<User?> GetUserByIdAsync(int userId)
        {
            const string sql = "SELECT * FROM Users WHERE UserId = @UserId LIMIT 1";
            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("@UserId", userId);

            await using var reader = (MySqlDataReader)await cmd.ExecuteReaderAsync();
            if (await reader.ReadAsync())
                return MapUser(reader);

            return null;
        }

        // ──────────────────────────────────────────────
        // UPDATE PROFILE
        // ──────────────────────────────────────────────

        /// <summary>
        /// Partially updates allowed profile fields for a given user.
        /// Only fields that are non-null in the DTO are applied.
        /// Null fields keep their existing database value.
        /// UserId, PasswordHash, Status, and Role are never touched.
        /// </summary>
        public async Task<bool> UpdateUserAsync(int userId, UpdateProfileRequestDto dto)
        {
            // Step 1: Fetch the current row so we can merge with incoming values
            var existing = await GetUserByIdAsync(userId);
            if (existing == null) return false;

            // Step 2: Merge — use incoming value if provided, otherwise keep existing
            var fullName    = dto.FullName    ?? existing.FullName;
            var email       = dto.Email != null ? dto.Email.Trim().ToLowerInvariant() : existing.Email;
            var phoneNumber = dto.PhoneNumber ?? existing.PhoneNumber;
            var address     = dto.Address     ?? existing.Address;
            var city        = dto.City        ?? existing.City;
            var state       = dto.State       ?? existing.State;
            var country     = dto.Country     ?? existing.Country;
            var pincode     = dto.Pincode     ?? existing.Pincode;
            var gender      = dto.Gender      ?? existing.Gender;
            var dob         = dto.DateOfBirth ?? existing.DateOfBirth;
            var latitude    = dto.Latitude    ?? existing.Latitude;
            var longitude   = dto.Longitude   ?? existing.Longitude;

            // Step 3: Save merged values back to the database
            const string sql = @"
                UPDATE Users SET
                    FullName    = @FullName,
                    Email       = @Email,
                    PhoneNumber = @PhoneNumber,
                    Address     = @Address,
                    City        = @City,
                    State       = @State,
                    Country     = @Country,
                    Pincode     = @Pincode,
                    Gender      = @Gender,
                    DateOfBirth = @DateOfBirth,
                    Latitude    = @Latitude,
                    Longitude   = @Longitude,
                    UpdatedAt   = NOW()
                WHERE UserId = @UserId";

            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);

            cmd.Parameters.AddWithValue("@FullName",     fullName);
            cmd.Parameters.AddWithValue("@Email",        email);
            cmd.Parameters.AddWithValue("@PhoneNumber",  phoneNumber);
            cmd.Parameters.AddWithValue("@Address",      (object?)address     ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@City",         (object?)city        ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@State",        (object?)state       ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@Country",      (object?)country     ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@Pincode",      (object?)pincode     ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@Gender",       (object?)gender      ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@DateOfBirth",  (object?)dob         ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@Latitude",     (object?)latitude    ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@Longitude",    (object?)longitude   ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@UserId",       userId);

            var rows = await cmd.ExecuteNonQueryAsync();
            return rows > 0;
        }
            // ──────────────────────────────────────────────
        // PASSWORD RESET
        // ──────────────────────────────────────────────

        /// <summary>Replaces the user's stored password (plain text — see Services/PasswordHelper.cs).</summary>
        public async Task<bool> UpdatePasswordHashAsync(int userId, string passwordHash)
        {
            const string sql = "UPDATE Users SET PasswordHash = @Hash, UpdatedAt = NOW() WHERE UserId = @UserId";
            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("@Hash", passwordHash);
            cmd.Parameters.AddWithValue("@UserId", userId);
            return await cmd.ExecuteNonQueryAsync() > 0;
        }
    }
}
