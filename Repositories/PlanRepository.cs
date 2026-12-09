using Connect_Guru.DTOs;
using Connect_Guru.Models;
using MySql.Data.MySqlClient;

namespace Connect_Guru.Repositories
{
    public class PlanRepository
    {
        private readonly string _connectionString;

        public PlanRepository(IConfiguration configuration)
        {
            _connectionString = configuration.GetConnectionString("DefaultConnection")
                ?? throw new InvalidOperationException("Connection string 'DefaultConnection' is not configured.");
        }

        private MySqlConnection CreateConnection() => new MySqlConnection(_connectionString);

        private static Plan MapPlan(MySqlDataReader reader)
        {
            return new Plan
            {
                PlanId         = reader.GetInt32("PlanId"),
                PlanName       = reader.GetString("PlanName"),
                Price          = reader.GetDecimal("Price"),
                DurationInDays = reader.GetInt32("DurationInDays"),
                Description    = reader.IsDBNull(reader.GetOrdinal("Description")) ? null : reader.GetString("Description"),
                IsActive       = reader.GetBoolean("IsActive"),
                CreatedAt      = reader.GetDateTime("CreatedAt"),
                UpdatedAt      = reader.GetDateTime("UpdatedAt"),
            };
        }

        private static PlanFeature MapPlanFeature(MySqlDataReader reader)
        {
            return new PlanFeature
            {
                PlanFeatureId = reader.GetInt32("PlanFeatureId"),
                PlanId        = reader.GetInt32("PlanId"),
                FeatureName   = reader.GetString("FeatureName"),
                FeatureValue  = reader.IsDBNull(reader.GetOrdinal("FeatureValue")) ? null : reader.GetString("FeatureValue"),
                CreatedAt     = reader.GetDateTime("CreatedAt"),
            };
        }

        // ────────────────────────────────────────────────────────────
        // PLANS
        // ────────────────────────────────────────────────────────────

        /// <summary>Uniqueness is enforced only among currently-active plans, per spec ("duplicate active plan names").</summary>
        public async Task<bool> PlanNameExistsActiveAsync(string planName, int? excludeId = null)
        {
            var sql = excludeId.HasValue
                ? "SELECT COUNT(*) FROM Plans WHERE PlanName = @PlanName AND IsActive = TRUE AND PlanId != @ExcludeId"
                : "SELECT COUNT(*) FROM Plans WHERE PlanName = @PlanName AND IsActive = TRUE";

            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("@PlanName", planName);
            if (excludeId.HasValue)
                cmd.Parameters.AddWithValue("@ExcludeId", excludeId.Value);

            var count = Convert.ToInt64(await cmd.ExecuteScalarAsync());
            return count > 0;
        }

        public async Task<int> CreatePlanAsync(Plan plan)
        {
            const string sql = @"
                INSERT INTO Plans (PlanName, Price, DurationInDays, Description, IsActive, CreatedAt, UpdatedAt)
                VALUES (@PlanName, @Price, @DurationInDays, @Description, @IsActive, NOW(), NOW());
                SELECT LAST_INSERT_ID();";

            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);

            cmd.Parameters.AddWithValue("@PlanName",       plan.PlanName);
            cmd.Parameters.AddWithValue("@Price",          plan.Price);
            cmd.Parameters.AddWithValue("@DurationInDays", plan.DurationInDays);
            cmd.Parameters.AddWithValue("@Description",    (object?)plan.Description ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@IsActive",       plan.IsActive);

            return Convert.ToInt32(await cmd.ExecuteScalarAsync());
        }

        public async Task<Plan?> GetPlanByIdAsync(int planId)
        {
            const string sql = "SELECT * FROM Plans WHERE PlanId = @PlanId LIMIT 1";
            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("@PlanId", planId);

            await using var reader = (MySqlDataReader)await cmd.ExecuteReaderAsync();
            if (await reader.ReadAsync())
                return MapPlan(reader);

            return null;
        }

        public async Task<List<Plan>> GetAllPlansAsync(bool onlyActive)
        {
            var sql = onlyActive
                ? "SELECT * FROM Plans WHERE IsActive = TRUE ORDER BY Price"
                : "SELECT * FROM Plans ORDER BY Price";

            var plans = new List<Plan>();
            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);

            await using var reader = (MySqlDataReader)await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
                plans.Add(MapPlan(reader));

            return plans;
        }

        public async Task<bool> UpdatePlanAsync(int planId, UpdatePlanRequestDto dto, Plan existing)
        {
            const string sql = @"
                UPDATE Plans SET
                    PlanName       = @PlanName,
                    Price          = @Price,
                    DurationInDays = @DurationInDays,
                    Description    = @Description,
                    UpdatedAt      = NOW()
                WHERE PlanId = @PlanId";

            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);

            cmd.Parameters.AddWithValue("@PlanId",         planId);
            cmd.Parameters.AddWithValue("@PlanName",       dto.PlanName       ?? existing.PlanName);
            cmd.Parameters.AddWithValue("@Price",          dto.Price          ?? existing.Price);
            cmd.Parameters.AddWithValue("@DurationInDays", dto.DurationInDays ?? existing.DurationInDays);
            cmd.Parameters.AddWithValue("@Description",    (object?)(dto.Description ?? existing.Description) ?? DBNull.Value);

            var rows = await cmd.ExecuteNonQueryAsync();
            return rows > 0;
        }

        public async Task<bool> UpdatePlanStatusAsync(int planId, bool isActive)
        {
            const string sql = @"
                UPDATE Plans SET
                    IsActive  = @IsActive,
                    UpdatedAt = NOW()
                WHERE PlanId = @PlanId";

            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);

            cmd.Parameters.AddWithValue("@IsActive", isActive);
            cmd.Parameters.AddWithValue("@PlanId",   planId);

            var rows = await cmd.ExecuteNonQueryAsync();
            return rows > 0;
        }

        public async Task<bool> DeletePlanAsync(int planId)
        {
            const string sql = "DELETE FROM Plans WHERE PlanId = @PlanId";

            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("@PlanId", planId);

            try
            {
                var rows = await cmd.ExecuteNonQueryAsync();
                return rows > 0;
            }
            catch (MySqlException ex)
            {
                throw new InvalidOperationException("Cannot delete plan because it is referenced by existing subscriptions.", ex);
            }
        }

        // ────────────────────────────────────────────────────────────
        // PLAN FEATURES
        // ────────────────────────────────────────────────────────────

        public async Task<List<PlanFeature>> GetFeaturesForPlanAsync(int planId)
        {
            const string sql = "SELECT * FROM PlanFeatures WHERE PlanId = @PlanId ORDER BY PlanFeatureId";

            var features = new List<PlanFeature>();
            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("@PlanId", planId);

            await using var reader = (MySqlDataReader)await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
                features.Add(MapPlanFeature(reader));

            return features;
        }

        public async Task<PlanFeature?> GetPlanFeatureByIdAsync(int planFeatureId)
        {
            const string sql = "SELECT * FROM PlanFeatures WHERE PlanFeatureId = @PlanFeatureId LIMIT 1";
            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("@PlanFeatureId", planFeatureId);

            await using var reader = (MySqlDataReader)await cmd.ExecuteReaderAsync();
            if (await reader.ReadAsync())
                return MapPlanFeature(reader);

            return null;
        }

        public async Task<int> CreatePlanFeatureAsync(PlanFeature feature)
        {
            const string sql = @"
                INSERT INTO PlanFeatures (PlanId, FeatureName, FeatureValue, CreatedAt)
                VALUES (@PlanId, @FeatureName, @FeatureValue, NOW());
                SELECT LAST_INSERT_ID();";

            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);

            cmd.Parameters.AddWithValue("@PlanId",       feature.PlanId);
            cmd.Parameters.AddWithValue("@FeatureName",  feature.FeatureName);
            cmd.Parameters.AddWithValue("@FeatureValue", (object?)feature.FeatureValue ?? DBNull.Value);

            return Convert.ToInt32(await cmd.ExecuteScalarAsync());
        }

        public async Task<bool> UpdatePlanFeatureAsync(int planFeatureId, UpdatePlanFeatureRequestDto dto)
        {
            const string sql = @"
                UPDATE PlanFeatures SET
                    FeatureName  = @FeatureName,
                    FeatureValue = @FeatureValue
                WHERE PlanFeatureId = @PlanFeatureId";

            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);

            cmd.Parameters.AddWithValue("@FeatureName",   dto.FeatureName);
            cmd.Parameters.AddWithValue("@FeatureValue",  (object?)dto.FeatureValue ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@PlanFeatureId", planFeatureId);

            var rows = await cmd.ExecuteNonQueryAsync();
            return rows > 0;
        }

        public async Task<bool> DeletePlanFeatureAsync(int planFeatureId)
        {
            const string sql = "DELETE FROM PlanFeatures WHERE PlanFeatureId = @PlanFeatureId";

            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("@PlanFeatureId", planFeatureId);

            var rows = await cmd.ExecuteNonQueryAsync();
            return rows > 0;
        }
    }
}
