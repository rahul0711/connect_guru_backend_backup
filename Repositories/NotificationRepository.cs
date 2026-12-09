using Connect_Guru.Models;
using MySql.Data.MySqlClient;

namespace Connect_Guru.Repositories
{
    public class NotificationRepository : RepositoryBase
    {
        public NotificationRepository(IConfiguration configuration) : base(configuration) { }

        private static Notification Map(MySqlDataReader r) => new()
        {
            NotificationId = r.GetInt64("NotificationId"),
            UserId         = r.GetInt32("UserId"),
            Title          = r.GetString("Title"),
            Message        = r.GetString("Message"),
            Type           = r.GetString("Type"),
            ReferenceType  = GetStringOrNull(r, "ReferenceType"),
            ReferenceId    = GetInt32OrNull(r, "ReferenceId"),
            IsRead         = r.GetBoolean("IsRead"),
            CreatedAt      = r.GetDateTime("CreatedAt"),
        };

        public async Task CreateAsync(Notification n)
        {
            const string sql = @"
                INSERT INTO Notifications (UserId, Title, Message, Type, ReferenceType, ReferenceId, IsRead, CreatedAt)
                VALUES (@UserId, @Title, @Message, @Type, @ReferenceType, @ReferenceId, 0, NOW())";
            await using var conn = await OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("@UserId", n.UserId);
            cmd.Parameters.AddWithValue("@Title", n.Title.Length > 200 ? n.Title[..200] : n.Title);
            cmd.Parameters.AddWithValue("@Message", n.Message.Length > 1000 ? n.Message[..1000] : n.Message);
            cmd.Parameters.AddWithValue("@Type", n.Type);
            cmd.Parameters.AddWithValue("@ReferenceType", (object?)n.ReferenceType ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@ReferenceId", (object?)n.ReferenceId ?? DBNull.Value);
            await cmd.ExecuteNonQueryAsync();
        }

        public async Task<List<Notification>> GetForUserAsync(int userId, int page, int pageSize, bool unreadOnly)
        {
            var sql = $@"
                SELECT * FROM Notifications
                WHERE UserId = @UserId {(unreadOnly ? "AND IsRead = 0" : "")}
                ORDER BY CreatedAt DESC, NotificationId DESC
                LIMIT @Limit OFFSET @Offset";
            var list = new List<Notification>();
            await using var conn = await OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("@UserId", userId);
            cmd.Parameters.AddWithValue("@Limit", pageSize);
            cmd.Parameters.AddWithValue("@Offset", (page - 1) * pageSize);
            await using var r = (MySqlDataReader)await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync()) list.Add(Map(r));
            return list;
        }

        public async Task<int> GetUnreadCountAsync(int userId)
        {
            await using var conn = await OpenAsync();
            await using var cmd = new MySqlCommand("SELECT COUNT(*) FROM Notifications WHERE UserId = @UserId AND IsRead = 0", conn);
            cmd.Parameters.AddWithValue("@UserId", userId);
            return Convert.ToInt32(await cmd.ExecuteScalarAsync());
        }

        /// <summary>Marks one notification read — only if it belongs to the user. Returns false when not found.</summary>
        public async Task<bool> MarkReadAsync(long notificationId, int userId)
        {
            await using var conn = await OpenAsync();
            await using var cmd = new MySqlCommand(
                "UPDATE Notifications SET IsRead = 1 WHERE NotificationId = @Id AND UserId = @UserId", conn);
            cmd.Parameters.AddWithValue("@Id", notificationId);
            cmd.Parameters.AddWithValue("@UserId", userId);
            await cmd.ExecuteNonQueryAsync();

            await using var check = new MySqlCommand(
                "SELECT COUNT(*) FROM Notifications WHERE NotificationId = @Id AND UserId = @UserId", conn);
            check.Parameters.AddWithValue("@Id", notificationId);
            check.Parameters.AddWithValue("@UserId", userId);
            return Convert.ToInt32(await check.ExecuteScalarAsync()) > 0;
        }

        public async Task<int> MarkAllReadAsync(int userId)
        {
            await using var conn = await OpenAsync();
            await using var cmd = new MySqlCommand("UPDATE Notifications SET IsRead = 1 WHERE UserId = @UserId AND IsRead = 0", conn);
            cmd.Parameters.AddWithValue("@UserId", userId);
            return await cmd.ExecuteNonQueryAsync();
        }
    }
}
