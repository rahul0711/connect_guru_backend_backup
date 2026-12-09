using Connect_Guru.DTOs;
using MySql.Data.MySqlClient;

namespace Connect_Guru.Repositories
{
    /// <summary>Saved businesses, followers, profile views and the business dashboard counters.</summary>
    public class EngagementRepository : RepositoryBase
    {
        public EngagementRepository(IConfiguration configuration) : base(configuration) { }

        // ── Saved businesses ────────────────────────────────────────────

        /// <summary>Idempotent: saving twice is not an error.</summary>
        public async Task SaveBusinessAsync(int userId, int businessId)
        {
            await using var conn = await OpenAsync();
            await using var cmd = new MySqlCommand(
                "INSERT IGNORE INTO SavedBusinesses (UserId, BusinessId, CreatedAt) VALUES (@UserId, @BusinessId, NOW())", conn);
            cmd.Parameters.AddWithValue("@UserId", userId);
            cmd.Parameters.AddWithValue("@BusinessId", businessId);
            await cmd.ExecuteNonQueryAsync();
        }

        public async Task UnsaveBusinessAsync(int userId, int businessId)
        {
            await using var conn = await OpenAsync();
            await using var cmd = new MySqlCommand(
                "DELETE FROM SavedBusinesses WHERE UserId = @UserId AND BusinessId = @BusinessId", conn);
            cmd.Parameters.AddWithValue("@UserId", userId);
            cmd.Parameters.AddWithValue("@BusinessId", businessId);
            await cmd.ExecuteNonQueryAsync();
        }

        /// <summary>BusinessIds the user saved, newest first.</summary>
        public async Task<List<int>> GetSavedBusinessIdsAsync(int userId)
            => await GetIdsAsync("SELECT BusinessId FROM SavedBusinesses WHERE UserId = @UserId ORDER BY CreatedAt DESC", userId);

        // ── Followers ───────────────────────────────────────────────────

        /// <summary>Returns true when a new follow row was created (false if already following).</summary>
        public async Task<bool> FollowAsync(int userId, int businessId)
        {
            await using var conn = await OpenAsync();
            await using var cmd = new MySqlCommand(
                "INSERT IGNORE INTO BusinessFollowers (UserId, BusinessId, CreatedAt) VALUES (@UserId, @BusinessId, NOW())", conn);
            cmd.Parameters.AddWithValue("@UserId", userId);
            cmd.Parameters.AddWithValue("@BusinessId", businessId);
            return await cmd.ExecuteNonQueryAsync() > 0;
        }

        public async Task UnfollowAsync(int userId, int businessId)
        {
            await using var conn = await OpenAsync();
            await using var cmd = new MySqlCommand(
                "DELETE FROM BusinessFollowers WHERE UserId = @UserId AND BusinessId = @BusinessId", conn);
            cmd.Parameters.AddWithValue("@UserId", userId);
            cmd.Parameters.AddWithValue("@BusinessId", businessId);
            await cmd.ExecuteNonQueryAsync();
        }

        public async Task<List<int>> GetFollowedBusinessIdsAsync(int userId)
            => await GetIdsAsync("SELECT BusinessId FROM BusinessFollowers WHERE UserId = @UserId ORDER BY CreatedAt DESC", userId);

        /// <summary>Follower count per business, for many businesses at once.</summary>
        public async Task<Dictionary<int, int>> GetFollowerCountsAsync(IEnumerable<int> businessIds)
            => await GetCountsAsync("BusinessFollowers", businessIds);

        // ── Views ───────────────────────────────────────────────────────

        /// <summary>
        /// Counts a profile view at most once per signed-in viewer per business per day, so refreshing or
        /// repeated opens can't inflate the dashboard. Anonymous requests can't be told apart and aren't counted.
        /// </summary>
        public async Task RecordViewAsync(int businessId, int? viewerUserId)
        {
            if (viewerUserId is null or <= 0) return;
            await using var conn = await OpenAsync();
            await using var cmd = new MySqlCommand(@"
                INSERT INTO BusinessViews (BusinessId, ViewerUserId, ViewedAt)
                SELECT @BusinessId, @Viewer, NOW() FROM DUAL
                WHERE NOT EXISTS (SELECT 1 FROM BusinessViews
                                  WHERE BusinessId = @BusinessId AND ViewerUserId = @Viewer AND ViewedAt >= CURDATE())", conn);
            cmd.Parameters.AddWithValue("@BusinessId", businessId);
            cmd.Parameters.AddWithValue("@Viewer", viewerUserId.Value);
            await cmd.ExecuteNonQueryAsync();
        }

        // ── Dashboard stats ─────────────────────────────────────────────

        /// <summary>
        /// Fills the counters of the business dashboard in one round trip.
        /// "This week" = last 7 days, "this month" = last 30 days (rolling windows, server time).
        /// </summary>
        public async Task FillStatsAsync(int businessId, BusinessStatsDto stats)
        {
            const string sql = @"
                SELECT
                  (SELECT COUNT(*) FROM BusinessViews     WHERE BusinessId = @Id AND ViewedAt  >= NOW() - INTERVAL 7 DAY)  AS ViewsWeek,
                  (SELECT COUNT(*) FROM BusinessViews     WHERE BusinessId = @Id AND ViewedAt  >= NOW() - INTERVAL 30 DAY) AS ViewsMonth,
                  (SELECT COUNT(*) FROM BusinessViews     WHERE BusinessId = @Id)                                          AS ViewsTotal,
                  (SELECT COUNT(*) FROM BusinessInquiries WHERE BusinessId = @Id AND CreatedAt >= NOW() - INTERVAL 7 DAY)  AS InqWeek,
                  (SELECT COUNT(*) FROM BusinessInquiries WHERE BusinessId = @Id AND CreatedAt >= NOW() - INTERVAL 30 DAY) AS InqMonth,
                  (SELECT COUNT(*) FROM BusinessInquiries WHERE BusinessId = @Id AND Status = 'New')                       AS InqNew,
                  (SELECT COUNT(*) FROM DemandResponses   WHERE BusinessId = @Id AND CreatedAt >= NOW() - INTERVAL 30 DAY) AS RespMonth,
                  (SELECT COALESCE(ROUND(AVG(Rating), 1), 0) FROM BusinessReviews WHERE BusinessId = @Id)                  AS AvgRating,
                  (SELECT COUNT(*) FROM BusinessReviews   WHERE BusinessId = @Id)                                          AS ReviewCount,
                  (SELECT COUNT(*) FROM BusinessFollowers WHERE BusinessId = @Id)                                          AS Followers,
                  (SELECT COUNT(*) FROM SavedBusinesses   WHERE BusinessId = @Id)                                          AS Saved";
            await using var conn = await OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("@Id", businessId);
            await using var r = (MySqlDataReader)await cmd.ExecuteReaderAsync();
            if (!await r.ReadAsync()) return;
            stats.ViewsThisWeek            = r.GetInt32("ViewsWeek");
            stats.ViewsThisMonth           = r.GetInt32("ViewsMonth");
            stats.ViewsTotal               = r.GetInt32("ViewsTotal");
            stats.InquiriesThisWeek        = r.GetInt32("InqWeek");
            stats.InquiriesThisMonth       = r.GetInt32("InqMonth");
            stats.NewInquiries             = r.GetInt32("InqNew");
            stats.DemandResponsesThisMonth = r.GetInt32("RespMonth");
            stats.AverageRating            = r.GetDecimal("AvgRating");
            stats.ReviewCount              = r.GetInt32("ReviewCount");
            stats.FollowerCount            = r.GetInt32("Followers");
            stats.SavedCount               = r.GetInt32("Saved");
        }

        /// <summary>Per-day views and inquiries for the last <paramref name="days"/> days (including today), zero-filled.</summary>
        public async Task<BusinessAnalyticsDto> GetAnalyticsAsync(int businessId, int days)
        {
            var result = new BusinessAnalyticsDto { Days = days };
            var byDay = new SortedDictionary<string, DailyCountDto>();

            await using var conn = await OpenAsync();

            // Build the date axis from the DB clock so it matches the stored timestamps.
            DateTime today;
            await using (var nowCmd = new MySqlCommand("SELECT CURDATE()", conn))
                today = Convert.ToDateTime(await nowCmd.ExecuteScalarAsync());
            for (int i = days - 1; i >= 0; i--)
            {
                var key = today.AddDays(-i).ToString("yyyy-MM-dd");
                byDay[key] = new DailyCountDto { Date = key };
            }

            async Task Accumulate(string sql, Action<DailyCountDto, int> apply)
            {
                await using var cmd = new MySqlCommand(sql, conn);
                cmd.Parameters.AddWithValue("@Id", businessId);
                cmd.Parameters.AddWithValue("@Days", days - 1);
                await using var r = (MySqlDataReader)await cmd.ExecuteReaderAsync();
                while (await r.ReadAsync())
                {
                    var key = r.GetDateTime("D").ToString("yyyy-MM-dd");
                    if (byDay.TryGetValue(key, out var row)) apply(row, r.GetInt32("C"));
                }
            }

            await Accumulate(@"SELECT DATE(ViewedAt) AS D, COUNT(*) AS C FROM BusinessViews
                               WHERE BusinessId = @Id AND ViewedAt >= CURDATE() - INTERVAL @Days DAY GROUP BY DATE(ViewedAt)",
                             (row, c) => row.Views = c);
            await Accumulate(@"SELECT DATE(CreatedAt) AS D, COUNT(*) AS C FROM BusinessInquiries
                               WHERE BusinessId = @Id AND CreatedAt >= CURDATE() - INTERVAL @Days DAY GROUP BY DATE(CreatedAt)",
                             (row, c) => row.Inquiries = c);

            await using (var cmd = new MySqlCommand(@"SELECT COUNT(*) FROM DemandResponses
                               WHERE BusinessId = @Id AND CreatedAt >= CURDATE() - INTERVAL @Days DAY", conn))
            {
                cmd.Parameters.AddWithValue("@Id", businessId);
                cmd.Parameters.AddWithValue("@Days", days - 1);
                result.TotalDemandResponses = Convert.ToInt32(await cmd.ExecuteScalarAsync());
            }

            result.Daily = byDay.Values.ToList();
            result.TotalViews = result.Daily.Sum(d => d.Views);
            result.TotalInquiries = result.Daily.Sum(d => d.Inquiries);
            return result;
        }

        // ── helpers ─────────────────────────────────────────────────────

        private async Task<List<int>> GetIdsAsync(string sql, int userId)
        {
            var ids = new List<int>();
            await using var conn = await OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("@UserId", userId);
            await using var r = (MySqlDataReader)await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync()) ids.Add(r.GetInt32(0));
            return ids;
        }

        private async Task<Dictionary<int, int>> GetCountsAsync(string table, IEnumerable<int> businessIds)
        {
            var result = new Dictionary<int, int>();
            var ids = businessIds.Distinct().ToList();
            if (ids.Count == 0) return result;
            await using var conn = await OpenAsync();
            await using var cmd = new MySqlCommand { Connection = conn };
            var inList = AddInParameters(cmd, ids);
            cmd.CommandText = $"SELECT BusinessId, COUNT(*) AS Cnt FROM {table} WHERE BusinessId IN ({inList}) GROUP BY BusinessId";
            await using var r = (MySqlDataReader)await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync()) result[r.GetInt32("BusinessId")] = r.GetInt32("Cnt");
            return result;
        }
    }
}
