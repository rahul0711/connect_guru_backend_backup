using Connect_Guru.Models;
using MySql.Data.MySqlClient;

namespace Connect_Guru.Repositories
{
    public class ReviewRepository : RepositoryBase
    {
        public ReviewRepository(IConfiguration configuration) : base(configuration) { }

        private const string SelectSql = @"
            SELECT r.*, u.FullName AS UserName
            FROM BusinessReviews r
            INNER JOIN Users u ON u.UserId = r.UserId";

        private static BusinessReview Map(MySqlDataReader r) => new()
        {
            ReviewId   = r.GetInt32("ReviewId"),
            BusinessId = r.GetInt32("BusinessId"),
            UserId     = r.GetInt32("UserId"),
            Rating     = r.GetInt32("Rating"),
            Comment    = GetStringOrNull(r, "Comment"),
            CreatedAt  = r.GetDateTime("CreatedAt"),
            UpdatedAt  = r.GetDateTime("UpdatedAt"),
            UserName   = r.GetString("UserName"),
        };

        public async Task<List<BusinessReview>> GetForBusinessAsync(int businessId, int limit = 200)
        {
            var list = new List<BusinessReview>();
            await using var conn = await OpenAsync();
            await using var cmd = new MySqlCommand(SelectSql + " WHERE r.BusinessId = @BusinessId ORDER BY r.UpdatedAt DESC LIMIT @Limit", conn);
            cmd.Parameters.AddWithValue("@BusinessId", businessId);
            cmd.Parameters.AddWithValue("@Limit", limit);
            await using var r = (MySqlDataReader)await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync()) list.Add(Map(r));
            return list;
        }

        public async Task<BusinessReview?> GetByBusinessAndUserAsync(int businessId, int userId)
        {
            await using var conn = await OpenAsync();
            await using var cmd = new MySqlCommand(SelectSql + " WHERE r.BusinessId = @BusinessId AND r.UserId = @UserId LIMIT 1", conn);
            cmd.Parameters.AddWithValue("@BusinessId", businessId);
            cmd.Parameters.AddWithValue("@UserId", userId);
            await using var r = (MySqlDataReader)await cmd.ExecuteReaderAsync();
            return await r.ReadAsync() ? Map(r) : null;
        }

        /// <summary>Creates or updates the user's single review for a business (unique key on BusinessId+UserId).</summary>
        public async Task UpsertAsync(int businessId, int userId, int rating, string? comment)
        {
            const string sql = @"
                INSERT INTO BusinessReviews (BusinessId, UserId, Rating, Comment, CreatedAt, UpdatedAt)
                VALUES (@BusinessId, @UserId, @Rating, @Comment, NOW(), NOW())
                ON DUPLICATE KEY UPDATE Rating = VALUES(Rating), Comment = VALUES(Comment), UpdatedAt = NOW()";
            await using var conn = await OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("@BusinessId", businessId);
            cmd.Parameters.AddWithValue("@UserId", userId);
            cmd.Parameters.AddWithValue("@Rating", rating);
            cmd.Parameters.AddWithValue("@Comment", string.IsNullOrWhiteSpace(comment) ? DBNull.Value : comment.Trim());
            await cmd.ExecuteNonQueryAsync();
        }

        public async Task<bool> DeleteAsync(int businessId, int userId)
        {
            await using var conn = await OpenAsync();
            await using var cmd = new MySqlCommand("DELETE FROM BusinessReviews WHERE BusinessId = @BusinessId AND UserId = @UserId", conn);
            cmd.Parameters.AddWithValue("@BusinessId", businessId);
            cmd.Parameters.AddWithValue("@UserId", userId);
            return await cmd.ExecuteNonQueryAsync() > 0;
        }

        /// <summary>Average rating (1 decimal) and count, for many businesses at once.</summary>
        public async Task<Dictionary<int, (decimal Average, int Count)>> GetSummariesAsync(IEnumerable<int> businessIds)
        {
            var result = new Dictionary<int, (decimal, int)>();
            var ids = businessIds.Distinct().ToList();
            if (ids.Count == 0) return result;
            await using var conn = await OpenAsync();
            await using var cmd = new MySqlCommand { Connection = conn };
            var inList = AddInParameters(cmd, ids);
            cmd.CommandText = $@"
                SELECT BusinessId, ROUND(AVG(Rating), 1) AS AvgRating, COUNT(*) AS Cnt
                FROM BusinessReviews WHERE BusinessId IN ({inList}) GROUP BY BusinessId";
            await using var r = (MySqlDataReader)await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync())
                result[r.GetInt32("BusinessId")] = (r.GetDecimal("AvgRating"), r.GetInt32("Cnt"));
            return result;
        }

        public async Task<Dictionary<int, int>> GetBreakdownAsync(int businessId)
        {
            var result = Enumerable.Range(1, 5).ToDictionary(i => i, _ => 0);
            await using var conn = await OpenAsync();
            await using var cmd = new MySqlCommand(
                "SELECT Rating, COUNT(*) AS Cnt FROM BusinessReviews WHERE BusinessId = @BusinessId GROUP BY Rating", conn);
            cmd.Parameters.AddWithValue("@BusinessId", businessId);
            await using var r = (MySqlDataReader)await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync())
                result[r.GetInt32("Rating")] = r.GetInt32("Cnt");
            return result;
        }
    }
}
