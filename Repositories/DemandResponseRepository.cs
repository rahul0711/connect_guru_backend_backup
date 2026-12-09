using Connect_Guru.Models;
using MySql.Data.MySqlClient;

namespace Connect_Guru.Repositories
{
    public class DemandResponseRepository
    {
        private readonly string _connectionString;

        public DemandResponseRepository(IConfiguration configuration)
        {
            _connectionString = configuration.GetConnectionString("DefaultConnection")
                ?? throw new InvalidOperationException("Connection string 'DefaultConnection' is not configured.");
        }

        private MySqlConnection CreateConnection() => new MySqlConnection(_connectionString);

        private static DemandResponse MapResponse(MySqlDataReader reader)
        {
            return new DemandResponse
            {
                ResponseId = reader.GetInt32("ResponseId"),
                DemandId   = reader.GetInt32("DemandId"),
                BusinessId = reader.GetInt32("BusinessId"),
                Message    = reader.IsDBNull(reader.GetOrdinal("Message")) ? null : reader.GetString("Message"),
                Status     = reader.GetString("Status"),
                CreatedAt  = reader.GetDateTime("CreatedAt"),
                UpdatedAt  = reader.GetDateTime("UpdatedAt"),
            };
        }

        public async Task<int> CreateResponseAsync(DemandResponse response)
        {
            const string sql = @"
                INSERT INTO DemandResponses (DemandId, BusinessId, Message, Status, CreatedAt, UpdatedAt)
                VALUES (@DemandId, @BusinessId, @Message, @Status, NOW(), NOW());
                SELECT LAST_INSERT_ID();";

            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);

            cmd.Parameters.AddWithValue("@DemandId",   response.DemandId);
            cmd.Parameters.AddWithValue("@BusinessId", response.BusinessId);
            cmd.Parameters.AddWithValue("@Message",    (object?)response.Message ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@Status",     response.Status);

            return Convert.ToInt32(await cmd.ExecuteScalarAsync());
        }

        public async Task<DemandResponse?> GetResponseByIdAsync(int responseId)
        {
            const string sql = "SELECT * FROM DemandResponses WHERE ResponseId = @ResponseId LIMIT 1";
            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("@ResponseId", responseId);

            await using var reader = (MySqlDataReader)await cmd.ExecuteReaderAsync();
            if (await reader.ReadAsync())
                return MapResponse(reader);

            return null;
        }

        /// <summary>Used to prevent a Business from responding to the same Demand more than once.</summary>
        public async Task<DemandResponse?> GetResponseByDemandAndBusinessAsync(int demandId, int businessId)
        {
            const string sql = "SELECT * FROM DemandResponses WHERE DemandId = @DemandId AND BusinessId = @BusinessId LIMIT 1";
            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("@DemandId", demandId);
            cmd.Parameters.AddWithValue("@BusinessId", businessId);

            await using var reader = (MySqlDataReader)await cmd.ExecuteReaderAsync();
            if (await reader.ReadAsync())
                return MapResponse(reader);

            return null;
        }

        public async Task<List<DemandResponse>> GetResponsesByBusinessIdAsync(int businessId)
        {
            const string sql = "SELECT * FROM DemandResponses WHERE BusinessId = @BusinessId ORDER BY CreatedAt DESC";
            var responses = new List<DemandResponse>();

            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("@BusinessId", businessId);

            await using var reader = (MySqlDataReader)await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
                responses.Add(MapResponse(reader));

            return responses;
        }

        public async Task<List<DemandResponse>> GetResponsesByDemandIdAsync(int demandId)
        {
            const string sql = "SELECT * FROM DemandResponses WHERE DemandId = @DemandId ORDER BY CreatedAt DESC";
            var responses = new List<DemandResponse>();

            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("@DemandId", demandId);

            await using var reader = (MySqlDataReader)await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
                responses.Add(MapResponse(reader));

            return responses;
        }

        public async Task<List<DemandResponse>> GetAllResponsesAsync()
        {
            const string sql = "SELECT * FROM DemandResponses ORDER BY CreatedAt DESC";
            var responses = new List<DemandResponse>();

            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);

            await using var reader = (MySqlDataReader)await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
                responses.Add(MapResponse(reader));

            return responses;
        }

        public async Task<bool> UpdateResponseStatusAsync(int responseId, string status)
        {
            const string sql = @"
                UPDATE DemandResponses SET
                    Status    = @Status,
                    UpdatedAt = NOW()
                WHERE ResponseId = @ResponseId";

            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);

            cmd.Parameters.AddWithValue("@ResponseId", responseId);
            cmd.Parameters.AddWithValue("@Status",     status);

            var rows = await cmd.ExecuteNonQueryAsync();
            return rows > 0;
        }
    }
}
