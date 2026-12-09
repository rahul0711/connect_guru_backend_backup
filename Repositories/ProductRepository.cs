using Connect_Guru.Models;
using MySql.Data.MySqlClient;

namespace Connect_Guru.Repositories
{
    public class ProductRepository : RepositoryBase
    {
        public ProductRepository(IConfiguration configuration) : base(configuration) { }

        private static BusinessProduct Map(MySqlDataReader r) => new()
        {
            ProductId   = r.GetInt32("ProductId"),
            BusinessId  = r.GetInt32("BusinessId"),
            ProductName = r.GetString("ProductName"),
            Description = GetStringOrNull(r, "Description"),
            Price       = GetDecimalOrNull(r, "Price"),
            ImageUrl    = GetStringOrNull(r, "ImageUrl"),
            IsActive    = r.GetBoolean("IsActive"),
            CreatedAt   = r.GetDateTime("CreatedAt"),
            UpdatedAt   = r.GetDateTime("UpdatedAt"),
        };

        public async Task<List<BusinessProduct>> GetForBusinessAsync(int businessId, bool activeOnly)
        {
            var sql = "SELECT * FROM BusinessProducts WHERE BusinessId = @BusinessId"
                    + (activeOnly ? " AND IsActive = 1" : "") + " ORDER BY ProductId";
            var list = new List<BusinessProduct>();
            await using var conn = await OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("@BusinessId", businessId);
            await using var r = (MySqlDataReader)await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync()) list.Add(Map(r));
            return list;
        }

        public async Task<BusinessProduct?> GetByIdAsync(int productId)
        {
            await using var conn = await OpenAsync();
            await using var cmd = new MySqlCommand("SELECT * FROM BusinessProducts WHERE ProductId = @Id LIMIT 1", conn);
            cmd.Parameters.AddWithValue("@Id", productId);
            await using var r = (MySqlDataReader)await cmd.ExecuteReaderAsync();
            return await r.ReadAsync() ? Map(r) : null;
        }

        public async Task<int> CreateAsync(BusinessProduct p)
        {
            const string sql = @"
                INSERT INTO BusinessProducts (BusinessId, ProductName, Description, Price, ImageUrl, IsActive, CreatedAt, UpdatedAt)
                VALUES (@BusinessId, @ProductName, @Description, @Price, @ImageUrl, 1, NOW(), NOW());
                SELECT LAST_INSERT_ID();";
            await using var conn = await OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("@BusinessId", p.BusinessId);
            cmd.Parameters.AddWithValue("@ProductName", p.ProductName);
            cmd.Parameters.AddWithValue("@Description", (object?)p.Description ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@Price", (object?)p.Price ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@ImageUrl", (object?)p.ImageUrl ?? DBNull.Value);
            return Convert.ToInt32(await cmd.ExecuteScalarAsync());
        }

        public async Task<bool> UpdateAsync(BusinessProduct p)
        {
            const string sql = @"
                UPDATE BusinessProducts SET
                    ProductName = @ProductName, Description = @Description, Price = @Price,
                    ImageUrl = @ImageUrl, IsActive = @IsActive, UpdatedAt = NOW()
                WHERE ProductId = @ProductId AND BusinessId = @BusinessId";
            await using var conn = await OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("@ProductId", p.ProductId);
            cmd.Parameters.AddWithValue("@BusinessId", p.BusinessId);
            cmd.Parameters.AddWithValue("@ProductName", p.ProductName);
            cmd.Parameters.AddWithValue("@Description", (object?)p.Description ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@Price", (object?)p.Price ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@ImageUrl", (object?)p.ImageUrl ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@IsActive", p.IsActive);
            return await cmd.ExecuteNonQueryAsync() > 0;
        }

        public async Task<bool> DeleteAsync(int productId, int businessId)
        {
            await using var conn = await OpenAsync();
            await using var cmd = new MySqlCommand("DELETE FROM BusinessProducts WHERE ProductId = @Id AND BusinessId = @BusinessId", conn);
            cmd.Parameters.AddWithValue("@Id", productId);
            cmd.Parameters.AddWithValue("@BusinessId", businessId);
            return await cmd.ExecuteNonQueryAsync() > 0;
        }
    }
}
