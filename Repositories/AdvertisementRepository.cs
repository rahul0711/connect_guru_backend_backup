using Connect_Guru.Models;
using MySql.Data.MySqlClient;

namespace Connect_Guru.Repositories
{
    public class AdvertisementRepository : RepositoryBase
    {
        public AdvertisementRepository(IConfiguration configuration) : base(configuration) { }

        private static Advertisement Map(MySqlDataReader r) => new()
        {
            AdvertisementId = r.GetInt32("AdvertisementId"),
            Title           = r.GetString("Title"),
            BannerImageUrl  = r.GetString("BannerImageUrl"),
            Placement       = r.GetString("Placement"),
            TargetUrl       = GetStringOrNull(r, "TargetUrl"),
            DisplayOrder    = r.GetInt32("DisplayOrder"),
            IsActive        = !r.IsDBNull(r.GetOrdinal("IsActive")) && r.GetBoolean("IsActive"),
            StartDate       = GetDateTimeOrNull(r, "StartDate"),
            EndDate         = GetDateTimeOrNull(r, "EndDate"),
            CreatedBy       = r.GetInt32("CreatedBy"),
            CreatedAt       = GetDateTimeOrNull(r, "CreatedAt") ?? DateTime.MinValue,
            UpdatedAt       = GetDateTimeOrNull(r, "UpdatedAt") ?? DateTime.MinValue,
        };

        /// <summary>Ads currently live: active and inside their optional start/end window.</summary>
        public async Task<List<Advertisement>> GetLiveAsync(string? placement)
        {
            var sql = @"
                SELECT * FROM Advertisements
                WHERE IsActive = 1
                  AND (StartDate IS NULL OR StartDate <= NOW())
                  AND (EndDate   IS NULL OR EndDate   >= NOW())"
                + (string.IsNullOrWhiteSpace(placement) ? "" : " AND Placement = @Placement")
                + " ORDER BY DisplayOrder, AdvertisementId DESC";
            return await QueryAsync(sql, cmd =>
            {
                if (!string.IsNullOrWhiteSpace(placement)) cmd.Parameters.AddWithValue("@Placement", placement);
            });
        }

        public async Task<List<Advertisement>> GetAllAsync(string? placement)
        {
            var sql = "SELECT * FROM Advertisements"
                + (string.IsNullOrWhiteSpace(placement) ? "" : " WHERE Placement = @Placement")
                + " ORDER BY Placement, DisplayOrder, AdvertisementId DESC";
            return await QueryAsync(sql, cmd =>
            {
                if (!string.IsNullOrWhiteSpace(placement)) cmd.Parameters.AddWithValue("@Placement", placement);
            });
        }

        public async Task<Advertisement?> GetByIdAsync(int id)
        {
            var list = await QueryAsync("SELECT * FROM Advertisements WHERE AdvertisementId = @Id LIMIT 1",
                cmd => cmd.Parameters.AddWithValue("@Id", id));
            return list.FirstOrDefault();
        }

        public async Task<int> CreateAsync(Advertisement a)
        {
            const string sql = @"
                INSERT INTO Advertisements
                    (Title, BannerImageUrl, Placement, TargetUrl, DisplayOrder, IsActive, StartDate, EndDate, CreatedBy, CreatedAt, UpdatedAt)
                VALUES
                    (@Title, @BannerImageUrl, @Placement, @TargetUrl, @DisplayOrder, @IsActive, @StartDate, @EndDate, @CreatedBy, NOW(), NOW());
                SELECT LAST_INSERT_ID();";
            await using var conn = await OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);
            AddParams(cmd, a);
            cmd.Parameters.AddWithValue("@CreatedBy", a.CreatedBy);
            return Convert.ToInt32(await cmd.ExecuteScalarAsync());
        }

        public async Task<bool> UpdateAsync(Advertisement a)
        {
            const string sql = @"
                UPDATE Advertisements SET
                    Title = @Title, BannerImageUrl = @BannerImageUrl, Placement = @Placement, TargetUrl = @TargetUrl,
                    DisplayOrder = @DisplayOrder, IsActive = @IsActive, StartDate = @StartDate, EndDate = @EndDate,
                    UpdatedAt = NOW()
                WHERE AdvertisementId = @Id";
            await using var conn = await OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);
            AddParams(cmd, a);
            cmd.Parameters.AddWithValue("@Id", a.AdvertisementId);
            return await cmd.ExecuteNonQueryAsync() > 0;
        }

        public async Task<bool> SetActiveAsync(int id, bool isActive)
        {
            await using var conn = await OpenAsync();
            await using var cmd = new MySqlCommand(
                "UPDATE Advertisements SET IsActive = @IsActive, UpdatedAt = NOW() WHERE AdvertisementId = @Id", conn);
            cmd.Parameters.AddWithValue("@IsActive", isActive);
            cmd.Parameters.AddWithValue("@Id", id);
            return await cmd.ExecuteNonQueryAsync() > 0;
        }

        public async Task<bool> DeleteAsync(int id)
        {
            await using var conn = await OpenAsync();
            await using var cmd = new MySqlCommand("DELETE FROM Advertisements WHERE AdvertisementId = @Id", conn);
            cmd.Parameters.AddWithValue("@Id", id);
            return await cmd.ExecuteNonQueryAsync() > 0;
        }

        private static void AddParams(MySqlCommand cmd, Advertisement a)
        {
            cmd.Parameters.AddWithValue("@Title", a.Title);
            cmd.Parameters.AddWithValue("@BannerImageUrl", a.BannerImageUrl);
            cmd.Parameters.AddWithValue("@Placement", a.Placement);
            cmd.Parameters.AddWithValue("@TargetUrl", (object?)a.TargetUrl ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@DisplayOrder", a.DisplayOrder);
            cmd.Parameters.AddWithValue("@IsActive", a.IsActive);
            cmd.Parameters.AddWithValue("@StartDate", (object?)a.StartDate ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@EndDate", (object?)a.EndDate ?? DBNull.Value);
        }

        private async Task<List<Advertisement>> QueryAsync(string sql, Action<MySqlCommand> addParams)
        {
            var list = new List<Advertisement>();
            await using var conn = await OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);
            addParams(cmd);
            await using var r = (MySqlDataReader)await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync()) list.Add(Map(r));
            return list;
        }
    }
}
