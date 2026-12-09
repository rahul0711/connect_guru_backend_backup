using Connect_Guru.Models;
using MySql.Data.MySqlClient;

namespace Connect_Guru.Repositories
{
    public class InquiryRepository : RepositoryBase
    {
        public InquiryRepository(IConfiguration configuration) : base(configuration) { }

        private const string SelectSql = @"
            SELECT i.*, b.BusinessName, u.FullName AS UserName, u.PhoneNumber AS UserPhone,
                   u.Email AS UserEmail, u.City AS UserCity
            FROM BusinessInquiries i
            INNER JOIN Businesses b ON b.BusinessId = i.BusinessId
            INNER JOIN Users u      ON u.UserId     = i.UserId";

        private static BusinessInquiry Map(MySqlDataReader r) => new()
        {
            InquiryId    = r.GetInt32("InquiryId"),
            BusinessId   = r.GetInt32("BusinessId"),
            UserId       = r.GetInt32("UserId"),
            Message      = r.GetString("Message"),
            Status       = r.GetString("Status"),
            CreatedAt    = r.GetDateTime("CreatedAt"),
            UpdatedAt    = r.GetDateTime("UpdatedAt"),
            BusinessName = r.GetString("BusinessName"),
            UserName     = r.GetString("UserName"),
            UserPhone    = r.GetString("UserPhone"),
            UserEmail    = r.GetString("UserEmail"),
            UserCity     = GetStringOrNull(r, "UserCity"),
        };

        public async Task<int> CreateAsync(int businessId, int userId, string message)
        {
            const string sql = @"
                INSERT INTO BusinessInquiries (BusinessId, UserId, Message, Status, CreatedAt, UpdatedAt)
                VALUES (@BusinessId, @UserId, @Message, 'New', NOW(), NOW());
                SELECT LAST_INSERT_ID();";
            await using var conn = await OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("@BusinessId", businessId);
            cmd.Parameters.AddWithValue("@UserId", userId);
            cmd.Parameters.AddWithValue("@Message", message);
            return Convert.ToInt32(await cmd.ExecuteScalarAsync());
        }

        /// <summary>Number of inquiries this user sent to this business in the last N minutes (anti-spam).</summary>
        public async Task<int> CountRecentAsync(int businessId, int userId, int minutes)
        {
            await using var conn = await OpenAsync();
            await using var cmd = new MySqlCommand(@"
                SELECT COUNT(*) FROM BusinessInquiries
                WHERE BusinessId = @BusinessId AND UserId = @UserId AND CreatedAt >= NOW() - INTERVAL @Minutes MINUTE", conn);
            cmd.Parameters.AddWithValue("@BusinessId", businessId);
            cmd.Parameters.AddWithValue("@UserId", userId);
            cmd.Parameters.AddWithValue("@Minutes", minutes);
            return Convert.ToInt32(await cmd.ExecuteScalarAsync());
        }

        public async Task<BusinessInquiry?> GetByIdAsync(int inquiryId)
        {
            await using var conn = await OpenAsync();
            await using var cmd = new MySqlCommand(SelectSql + " WHERE i.InquiryId = @Id LIMIT 1", conn);
            cmd.Parameters.AddWithValue("@Id", inquiryId);
            await using var r = (MySqlDataReader)await cmd.ExecuteReaderAsync();
            return await r.ReadAsync() ? Map(r) : null;
        }

        public async Task<List<BusinessInquiry>> GetSentByUserAsync(int userId)
            => await QueryAsync(SelectSql + " WHERE i.UserId = @Id ORDER BY i.CreatedAt DESC", userId);

        public async Task<List<BusinessInquiry>> GetReceivedByBusinessAsync(int businessId, string? status)
        {
            var sql = SelectSql + " WHERE i.BusinessId = @Id" + (string.IsNullOrWhiteSpace(status) ? "" : " AND i.Status = @Status")
                    + " ORDER BY i.CreatedAt DESC";
            var list = new List<BusinessInquiry>();
            await using var conn = await OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("@Id", businessId);
            if (!string.IsNullOrWhiteSpace(status)) cmd.Parameters.AddWithValue("@Status", status);
            await using var r = (MySqlDataReader)await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync()) list.Add(Map(r));
            return list;
        }

        public async Task<bool> UpdateStatusAsync(int inquiryId, string status)
        {
            await using var conn = await OpenAsync();
            await using var cmd = new MySqlCommand(
                "UPDATE BusinessInquiries SET Status = @Status, UpdatedAt = NOW() WHERE InquiryId = @Id", conn);
            cmd.Parameters.AddWithValue("@Status", status);
            cmd.Parameters.AddWithValue("@Id", inquiryId);
            return await cmd.ExecuteNonQueryAsync() > 0;
        }

        private async Task<List<BusinessInquiry>> QueryAsync(string sql, int id)
        {
            var list = new List<BusinessInquiry>();
            await using var conn = await OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("@Id", id);
            await using var r = (MySqlDataReader)await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync()) list.Add(Map(r));
            return list;
        }
    }
}
