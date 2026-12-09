using Connect_Guru.Models;
using MySql.Data.MySqlClient;

namespace Connect_Guru.Repositories
{
    /// <summary>Per-post extras for demands: photos, likes, comments, response counts and poster info.</summary>
    public class DemandSocialRepository : RepositoryBase
    {
        public const int MaxImagesPerDemand = 5;

        public DemandSocialRepository(IConfiguration configuration) : base(configuration) { }

        /// <summary>Everything a feed card needs about one demand, loaded in bulk for a page of demands.</summary>
        public class DemandExtras
        {
            public int InquiriesCount { get; set; }
            public int LikeCount { get; set; }
            public int CommentCount { get; set; }
            public bool IsLiked { get; set; }
            public string? UserName { get; set; }
            public string? UserCity { get; set; }
            public List<DemandImage> Images { get; set; } = new();
        }

        public async Task<Dictionary<int, DemandExtras>> GetExtrasAsync(IEnumerable<int> demandIds, int? currentUserId)
        {
            var ids = demandIds.Distinct().ToList();
            var result = ids.ToDictionary(id => id, _ => new DemandExtras());
            if (ids.Count == 0) return result;

            await using var conn = await OpenAsync();

            async Task ReadAsync(string sqlTemplate, Action<MySqlDataReader> apply, bool withUser = false)
            {
                await using var cmd = new MySqlCommand { Connection = conn };
                var inList = AddInParameters(cmd, ids);
                cmd.CommandText = sqlTemplate.Replace("{IDS}", inList);
                if (withUser) cmd.Parameters.AddWithValue("@CurrentUserId", currentUserId ?? 0);
                await using var r = (MySqlDataReader)await cmd.ExecuteReaderAsync();
                while (await r.ReadAsync()) apply(r);
            }

            await ReadAsync(@"SELECT d.DemandId, u.FullName, u.City FROM Demands d
                              INNER JOIN Users u ON u.UserId = d.UserId WHERE d.DemandId IN ({IDS})",
                r =>
                {
                    var e = result[r.GetInt32("DemandId")];
                    e.UserName = r.GetString("FullName");
                    e.UserCity = GetStringOrNull(r, "City");
                });

            await ReadAsync("SELECT DemandId, COUNT(*) AS C FROM DemandResponses WHERE DemandId IN ({IDS}) GROUP BY DemandId",
                r => result[r.GetInt32("DemandId")].InquiriesCount = r.GetInt32("C"));

            await ReadAsync("SELECT DemandId, COUNT(*) AS C FROM DemandLikes WHERE DemandId IN ({IDS}) GROUP BY DemandId",
                r => result[r.GetInt32("DemandId")].LikeCount = r.GetInt32("C"));

            await ReadAsync("SELECT DemandId, COUNT(*) AS C FROM DemandComments WHERE IsDeleted = 0 AND DemandId IN ({IDS}) GROUP BY DemandId",
                r => result[r.GetInt32("DemandId")].CommentCount = r.GetInt32("C"));

            if (currentUserId.HasValue)
                await ReadAsync("SELECT DemandId FROM DemandLikes WHERE UserId = @CurrentUserId AND DemandId IN ({IDS})",
                    r => result[r.GetInt32("DemandId")].IsLiked = true, withUser: true);

            await ReadAsync("SELECT * FROM DemandImages WHERE DemandId IN ({IDS}) ORDER BY DisplayOrder, DemandImageId",
                r => result[r.GetInt32("DemandId")].Images.Add(MapImage(r)));

            return result;
        }

        // ── Likes ───────────────────────────────────────────────────────

        public async Task LikeAsync(int demandId, int userId)
        {
            await using var conn = await OpenAsync();
            await using var cmd = new MySqlCommand(
                "INSERT IGNORE INTO DemandLikes (DemandId, UserId, CreatedAt) VALUES (@DemandId, @UserId, NOW())", conn);
            cmd.Parameters.AddWithValue("@DemandId", demandId);
            cmd.Parameters.AddWithValue("@UserId", userId);
            await cmd.ExecuteNonQueryAsync();
        }

        public async Task UnlikeAsync(int demandId, int userId)
        {
            await using var conn = await OpenAsync();
            await using var cmd = new MySqlCommand("DELETE FROM DemandLikes WHERE DemandId = @DemandId AND UserId = @UserId", conn);
            cmd.Parameters.AddWithValue("@DemandId", demandId);
            cmd.Parameters.AddWithValue("@UserId", userId);
            await cmd.ExecuteNonQueryAsync();
        }

        public async Task<int> GetLikeCountAsync(int demandId)
        {
            await using var conn = await OpenAsync();
            await using var cmd = new MySqlCommand("SELECT COUNT(*) FROM DemandLikes WHERE DemandId = @DemandId", conn);
            cmd.Parameters.AddWithValue("@DemandId", demandId);
            return Convert.ToInt32(await cmd.ExecuteScalarAsync());
        }

        // ── Comments ────────────────────────────────────────────────────

        private static DemandComment MapComment(MySqlDataReader r) => new()
        {
            CommentId = r.GetInt32("CommentId"),
            DemandId  = r.GetInt32("DemandId"),
            UserId    = r.GetInt32("UserId"),
            Comment   = r.GetString("Comment"),
            CreatedAt = r.GetDateTime("CreatedAt"),
            UserName  = r.GetString("UserName"),
        };

        public async Task<List<DemandComment>> GetCommentsAsync(int demandId)
        {
            var list = new List<DemandComment>();
            await using var conn = await OpenAsync();
            await using var cmd = new MySqlCommand(@"
                SELECT c.*, u.FullName AS UserName FROM DemandComments c
                INNER JOIN Users u ON u.UserId = c.UserId
                WHERE c.DemandId = @DemandId AND c.IsDeleted = 0
                ORDER BY c.CreatedAt, c.CommentId", conn);
            cmd.Parameters.AddWithValue("@DemandId", demandId);
            await using var r = (MySqlDataReader)await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync()) list.Add(MapComment(r));
            return list;
        }

        public async Task<DemandComment?> GetCommentAsync(int commentId)
        {
            await using var conn = await OpenAsync();
            await using var cmd = new MySqlCommand(@"
                SELECT c.*, u.FullName AS UserName FROM DemandComments c
                INNER JOIN Users u ON u.UserId = c.UserId
                WHERE c.CommentId = @Id AND c.IsDeleted = 0 LIMIT 1", conn);
            cmd.Parameters.AddWithValue("@Id", commentId);
            await using var r = (MySqlDataReader)await cmd.ExecuteReaderAsync();
            return await r.ReadAsync() ? MapComment(r) : null;
        }

        public async Task<int> AddCommentAsync(int demandId, int userId, string comment)
        {
            await using var conn = await OpenAsync();
            await using var cmd = new MySqlCommand(@"
                INSERT INTO DemandComments (DemandId, UserId, Comment, IsDeleted, CreatedAt)
                VALUES (@DemandId, @UserId, @Comment, 0, NOW()); SELECT LAST_INSERT_ID();", conn);
            cmd.Parameters.AddWithValue("@DemandId", demandId);
            cmd.Parameters.AddWithValue("@UserId", userId);
            cmd.Parameters.AddWithValue("@Comment", comment);
            return Convert.ToInt32(await cmd.ExecuteScalarAsync());
        }

        /// <summary>Soft delete, so moderation history is kept.</summary>
        public async Task<bool> DeleteCommentAsync(int commentId)
        {
            await using var conn = await OpenAsync();
            await using var cmd = new MySqlCommand("UPDATE DemandComments SET IsDeleted = 1 WHERE CommentId = @Id", conn);
            cmd.Parameters.AddWithValue("@Id", commentId);
            return await cmd.ExecuteNonQueryAsync() > 0;
        }

        // ── Images ──────────────────────────────────────────────────────

        private static DemandImage MapImage(MySqlDataReader r) => new()
        {
            DemandImageId = r.GetInt32("DemandImageId"),
            DemandId      = r.GetInt32("DemandId"),
            ImageUrl      = r.GetString("ImageUrl"),
            DisplayOrder  = r.GetInt32("DisplayOrder"),
            CreatedAt     = r.GetDateTime("CreatedAt"),
        };

        public async Task<List<DemandImage>> GetImagesAsync(int demandId)
        {
            var list = new List<DemandImage>();
            await using var conn = await OpenAsync();
            await using var cmd = new MySqlCommand(
                "SELECT * FROM DemandImages WHERE DemandId = @DemandId ORDER BY DisplayOrder, DemandImageId", conn);
            cmd.Parameters.AddWithValue("@DemandId", demandId);
            await using var r = (MySqlDataReader)await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync()) list.Add(MapImage(r));
            return list;
        }

        public async Task AddImagesAsync(int demandId, List<string> urls)
        {
            if (urls.Count == 0) return;
            await using var conn = await OpenAsync();
            int next;
            await using (var maxCmd = new MySqlCommand(
                "SELECT COALESCE(MAX(DisplayOrder), -1) + 1 FROM DemandImages WHERE DemandId = @DemandId", conn))
            {
                maxCmd.Parameters.AddWithValue("@DemandId", demandId);
                next = Convert.ToInt32(await maxCmd.ExecuteScalarAsync());
            }
            foreach (var url in urls)
            {
                await using var cmd = new MySqlCommand(
                    "INSERT INTO DemandImages (DemandId, ImageUrl, DisplayOrder, CreatedAt) VALUES (@DemandId, @Url, @Order, NOW())", conn);
                cmd.Parameters.AddWithValue("@DemandId", demandId);
                cmd.Parameters.AddWithValue("@Url", url);
                cmd.Parameters.AddWithValue("@Order", next++);
                await cmd.ExecuteNonQueryAsync();
            }
        }

        public async Task<bool> DeleteImageAsync(int demandId, int demandImageId)
        {
            await using var conn = await OpenAsync();
            await using var cmd = new MySqlCommand(
                "DELETE FROM DemandImages WHERE DemandImageId = @Id AND DemandId = @DemandId", conn);
            cmd.Parameters.AddWithValue("@Id", demandImageId);
            cmd.Parameters.AddWithValue("@DemandId", demandId);
            return await cmd.ExecuteNonQueryAsync() > 0;
        }
    }
}
