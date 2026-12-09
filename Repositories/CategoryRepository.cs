using Connect_Guru.DTOs;
using Connect_Guru.Models;
using MySql.Data.MySqlClient;

namespace Connect_Guru.Repositories
{
    public class CategoryRepository
    {
        private readonly string _connectionString;

        public CategoryRepository(IConfiguration configuration)
        {
            _connectionString = configuration.GetConnectionString("DefaultConnection")
                ?? throw new InvalidOperationException("Connection string 'DefaultConnection' is not configured.");
        }

        private MySqlConnection CreateConnection() => new MySqlConnection(_connectionString);

        private static Category MapCategory(MySqlDataReader reader)
        {
            return new Category
            {
                CategoryId   = reader.GetInt32("CategoryId"),
                CategoryName = reader.GetString("CategoryName"),
                Description  = reader.IsDBNull(reader.GetOrdinal("Description")) ? null : reader.GetString("Description"),
                ImageUrl     = reader.IsDBNull(reader.GetOrdinal("ImageUrl"))    ? null : reader.GetString("ImageUrl"),
                IsActive     = reader.GetBoolean("IsActive"),
                CreatedAt    = reader.GetDateTime("CreatedAt"),
                UpdatedAt    = reader.GetDateTime("UpdatedAt"),
            };
        }

        public async Task<bool> CategoryNameExistsAsync(string categoryName, int? excludeId = null)
        {
            var sql = excludeId.HasValue
                ? "SELECT COUNT(*) FROM Categories WHERE CategoryName = @CategoryName AND CategoryId != @ExcludeId"
                : "SELECT COUNT(*) FROM Categories WHERE CategoryName = @CategoryName";

            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("@CategoryName", categoryName);
            if (excludeId.HasValue)
                cmd.Parameters.AddWithValue("@ExcludeId", excludeId.Value);

            var count = Convert.ToInt64(await cmd.ExecuteScalarAsync());
            return count > 0;
        }

        /// <summary>Returns the subset of the given CategoryIds that exist and are active.</summary>
        public async Task<List<int>> GetExistingCategoryIdsAsync(IEnumerable<int> categoryIds)
        {
            var ids = categoryIds.Distinct().ToList();
            if (ids.Count == 0) return new List<int>();

            var paramNames = ids.Select((_, i) => $"@id{i}").ToList();
            var sql = $"SELECT CategoryId FROM Categories WHERE IsActive = TRUE AND CategoryId IN ({string.Join(",", paramNames)})";

            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);
            for (int i = 0; i < ids.Count; i++)
                cmd.Parameters.AddWithValue(paramNames[i], ids[i]);

            var result = new List<int>();
            await using var reader = (MySqlDataReader)await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
                result.Add(reader.GetInt32("CategoryId"));

            return result;
        }

        public async Task<List<Category>> GetAllCategoriesAsync(bool onlyActive)
        {
            var sql = onlyActive
                ? "SELECT * FROM Categories WHERE IsActive = TRUE ORDER BY CategoryName"
                : "SELECT * FROM Categories ORDER BY CategoryName";

            var categories = new List<Category>();
            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);

            await using var reader = (MySqlDataReader)await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                categories.Add(MapCategory(reader));
            }

            return categories;
        }

        public async Task<Category?> GetCategoryByIdAsync(int categoryId)
        {
            const string sql = "SELECT * FROM Categories WHERE CategoryId = @CategoryId LIMIT 1";
            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("@CategoryId", categoryId);

            await using var reader = (MySqlDataReader)await cmd.ExecuteReaderAsync();
            if (await reader.ReadAsync())
                return MapCategory(reader);

            return null;
        }

        public async Task<int> CreateCategoryAsync(Category category)
        {
            const string sql = @"
                INSERT INTO Categories (CategoryName, Description, ImageUrl, IsActive, CreatedAt, UpdatedAt)
                VALUES (@CategoryName, @Description, @ImageUrl, @IsActive, NOW(), NOW());
                SELECT LAST_INSERT_ID();";

            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);

            cmd.Parameters.AddWithValue("@CategoryName", category.CategoryName);
            cmd.Parameters.AddWithValue("@Description",  (object?)category.Description ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@ImageUrl",     (object?)category.ImageUrl    ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@IsActive",     category.IsActive);

            return Convert.ToInt32(await cmd.ExecuteScalarAsync());
        }

        public async Task<bool> UpdateCategoryAsync(int categoryId, UpdateCategoryRequestDto dto, string? imageUrl)
        {
            const string sql = @"
                UPDATE Categories SET
                    CategoryName = @CategoryName,
                    Description  = @Description,
                    ImageUrl     = @ImageUrl,
                    UpdatedAt    = NOW()
                WHERE CategoryId = @CategoryId";

            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);

            cmd.Parameters.AddWithValue("@CategoryName", dto.CategoryName);
            cmd.Parameters.AddWithValue("@Description",  (object?)dto.Description ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@ImageUrl",     (object?)imageUrl        ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@CategoryId",   categoryId);

            var rows = await cmd.ExecuteNonQueryAsync();
            return rows > 0;
        }

        public async Task<bool> UpdateCategoryStatusAsync(int categoryId, bool isActive)
        {
            const string sql = @"
                UPDATE Categories SET
                    IsActive  = @IsActive,
                    UpdatedAt = NOW()
                WHERE CategoryId = @CategoryId";

            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);

            cmd.Parameters.AddWithValue("@IsActive",   isActive);
            cmd.Parameters.AddWithValue("@CategoryId", categoryId);

            var rows = await cmd.ExecuteNonQueryAsync();
            return rows > 0;
        }

        public async Task<bool> DeleteCategoryAsync(int categoryId)
        {
            const string sql = "DELETE FROM Categories WHERE CategoryId = @CategoryId";
            
            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);
            
            cmd.Parameters.AddWithValue("@CategoryId", categoryId);
            
            try
            {
                var rows = await cmd.ExecuteNonQueryAsync();
                return rows > 0;
            }
            catch (MySqlException ex)
            {
                // Typically hits here if there's a foreign key constraint violation (e.g., Demands or Businesses using this category)
                throw new InvalidOperationException("Cannot delete category because it is in use by other records.", ex);
            }
        }
            /// <summary>Approved-business count per CategoryId (for "1250+ Businesses" on All Categories).</summary>
        public async Task<Dictionary<int, int>> GetApprovedBusinessCountsAsync()
        {
            const string sql = @"
                SELECT bc.CategoryId, COUNT(DISTINCT bc.BusinessId) AS Cnt
                FROM BusinessCategories bc
                INNER JOIN Businesses b ON b.BusinessId = bc.BusinessId AND b.Status = 'Approved'
                GROUP BY bc.CategoryId";
            var result = new Dictionary<int, int>();
            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);
            await using var reader = (MySqlDataReader)await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
                result[reader.GetInt32("CategoryId")] = reader.GetInt32("Cnt");
            return result;
        }
    }
}
