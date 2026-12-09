using Connect_Guru.DTOs;
using Connect_Guru.Models;
using MySql.Data.MySqlClient;

namespace Connect_Guru.Repositories
{
    public class BusinessRepository
    {
        private readonly string _connectionString;

        public BusinessRepository(IConfiguration configuration)
        {
            _connectionString = configuration.GetConnectionString("DefaultConnection")
                ?? throw new InvalidOperationException("Connection string 'DefaultConnection' is not configured.");
        }

        private MySqlConnection CreateConnection() => new MySqlConnection(_connectionString);

        private static Business MapBusiness(MySqlDataReader reader)
        {
            return new Business
            {
                BusinessId      = reader.GetInt32("BusinessId"),
                OwnerUserId     = reader.GetInt32("OwnerUserId"),
                BusinessName    = reader.GetString("BusinessName"),
                Email           = reader.GetString("Email"),
                PhoneNumber     = reader.GetString("PhoneNumber"),
                Address         = reader.GetString("Address"),
                City            = reader.GetString("City"),
                State           = reader.GetString("State"),
                Country         = reader.GetString("Country"),
                Pincode         = reader.IsDBNull(reader.GetOrdinal("Pincode"))         ? null : reader.GetString("Pincode"),
                Latitude        = reader.IsDBNull(reader.GetOrdinal("Latitude"))        ? null : reader.GetDecimal("Latitude"),
                Longitude       = reader.IsDBNull(reader.GetOrdinal("Longitude"))       ? null : reader.GetDecimal("Longitude"),
                Description     = reader.IsDBNull(reader.GetOrdinal("Description"))     ? null : reader.GetString("Description"),
                Website         = reader.IsDBNull(reader.GetOrdinal("Website"))         ? null : reader.GetString("Website"),
                WhatsAppNumber  = reader.IsDBNull(reader.GetOrdinal("WhatsAppNumber"))  ? null : reader.GetString("WhatsAppNumber"),
                OpeningTime     = reader.IsDBNull(reader.GetOrdinal("OpeningTime"))     ? null : reader.GetTimeSpan("OpeningTime"),
                ClosingTime     = reader.IsDBNull(reader.GetOrdinal("ClosingTime"))     ? null : reader.GetTimeSpan("ClosingTime"),
                WorkingDays     = reader.IsDBNull(reader.GetOrdinal("WorkingDays"))     ? null : reader.GetString("WorkingDays"),
                Status          = reader.GetString("Status"),
                RejectionReason = reader.IsDBNull(reader.GetOrdinal("RejectionReason")) ? null : reader.GetString("RejectionReason"),
                ApprovedAt      = reader.IsDBNull(reader.GetOrdinal("ApprovedAt"))      ? null : reader.GetDateTime("ApprovedAt"),
                ApprovedBy      = reader.IsDBNull(reader.GetOrdinal("ApprovedBy"))      ? null : reader.GetInt32("ApprovedBy"),
                CreatedAt       = reader.GetDateTime("CreatedAt"),
                UpdatedAt       = reader.GetDateTime("UpdatedAt"),
            };
        }

        public async Task<int> CreateBusinessAsync(Business business)
        {
            const string sql = @"
                INSERT INTO Businesses (
                    OwnerUserId, BusinessName, Email, PhoneNumber, Address, City, State, Country,
                    Pincode, Latitude, Longitude, Description, Status, CreatedAt, UpdatedAt
                ) VALUES (
                    @OwnerUserId, @BusinessName, @Email, @PhoneNumber, @Address, @City, @State, @Country,
                    @Pincode, @Latitude, @Longitude, @Description, @Status, NOW(), NOW()
                );
                SELECT LAST_INSERT_ID();";

            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);

            cmd.Parameters.AddWithValue("@OwnerUserId",  business.OwnerUserId);
            cmd.Parameters.AddWithValue("@BusinessName", business.BusinessName);
            cmd.Parameters.AddWithValue("@Email",        business.Email);
            cmd.Parameters.AddWithValue("@PhoneNumber",  business.PhoneNumber);
            cmd.Parameters.AddWithValue("@Address",      business.Address);
            cmd.Parameters.AddWithValue("@City",         business.City);
            cmd.Parameters.AddWithValue("@State",        business.State);
            cmd.Parameters.AddWithValue("@Country",      business.Country);
            cmd.Parameters.AddWithValue("@Pincode",      (object?)business.Pincode     ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@Latitude",     (object?)business.Latitude    ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@Longitude",    (object?)business.Longitude   ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@Description",  (object?)business.Description ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@Status",       business.Status);

            return Convert.ToInt32(await cmd.ExecuteScalarAsync());
        }

        public async Task<Business?> GetBusinessByOwnerIdAsync(int ownerUserId)
        {
            const string sql = "SELECT * FROM Businesses WHERE OwnerUserId = @OwnerUserId LIMIT 1";
            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("@OwnerUserId", ownerUserId);

            await using var reader = (MySqlDataReader)await cmd.ExecuteReaderAsync();
            if (await reader.ReadAsync())
                return MapBusiness(reader);

            return null;
        }

        public async Task<Business?> GetBusinessByIdAsync(int businessId)
        {
            const string sql = "SELECT * FROM Businesses WHERE BusinessId = @BusinessId LIMIT 1";
            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("@BusinessId", businessId);

            await using var reader = (MySqlDataReader)await cmd.ExecuteReaderAsync();
            if (await reader.ReadAsync())
                return MapBusiness(reader);

            return null;
        }

        public async Task<List<Business>> GetBusinessesByStatusAsync(string status)
        {
            const string sql = "SELECT * FROM Businesses WHERE Status = @Status ORDER BY CreatedAt DESC";
            var businesses = new List<Business>();
            
            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("@Status", status);

            await using var reader = (MySqlDataReader)await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                businesses.Add(MapBusiness(reader));
            }

            return businesses;
        }

        public async Task<List<Business>> GetAllBusinessesAsync()
        {
            const string sql = "SELECT * FROM Businesses ORDER BY CreatedAt DESC";
            var businesses = new List<Business>();
            
            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);

            await using var reader = (MySqlDataReader)await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                businesses.Add(MapBusiness(reader));
            }

            return businesses;
        }

        public async Task<bool> UpdateBusinessAsync(int businessId, UpdateBusinessRequestDto dto)
        {
            // We fetch existing first to handle partial updates cleanly
            var existing = await GetBusinessByIdAsync(businessId);
            if (existing == null) return false;

            const string sql = @"
                UPDATE Businesses SET
                    BusinessName = @BusinessName,
                    Email        = @Email,
                    PhoneNumber  = @PhoneNumber,
                    Address      = @Address,
                    City         = @City,
                    State        = @State,
                    Country      = @Country,
                    Pincode      = @Pincode,
                    Latitude     = @Latitude,
                    Longitude    = @Longitude,
                    Description  = @Description,
                    UpdatedAt    = NOW()
                WHERE BusinessId = @BusinessId";

            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);

            cmd.Parameters.AddWithValue("@BusinessId",   businessId);
            cmd.Parameters.AddWithValue("@BusinessName", dto.BusinessName ?? existing.BusinessName);
            cmd.Parameters.AddWithValue("@Email",        dto.Email        ?? existing.Email);
            cmd.Parameters.AddWithValue("@PhoneNumber",  dto.PhoneNumber  ?? existing.PhoneNumber);
            cmd.Parameters.AddWithValue("@Address",      dto.Address      ?? existing.Address);
            cmd.Parameters.AddWithValue("@City",         dto.City         ?? existing.City);
            cmd.Parameters.AddWithValue("@State",        dto.State        ?? existing.State);
            cmd.Parameters.AddWithValue("@Country",      dto.Country      ?? existing.Country);
            cmd.Parameters.AddWithValue("@Pincode",      (object?)(dto.Pincode ?? existing.Pincode)         ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@Latitude",     (object?)(dto.Latitude ?? existing.Latitude)       ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@Longitude",    (object?)(dto.Longitude ?? existing.Longitude)     ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@Description",  (object?)(dto.Description ?? existing.Description) ?? DBNull.Value);

            var rows = await cmd.ExecuteNonQueryAsync();
            return rows > 0;
        }

        public async Task<bool> UpdateBusinessStatusAsync(int businessId, string status, int? approvedBy, string? rejectionReason)
        {
            const string sql = @"
                UPDATE Businesses SET
                    Status          = @Status,
                    ApprovedBy      = @ApprovedBy,
                    ApprovedAt      = @ApprovedAt,
                    RejectionReason = @RejectionReason,
                    UpdatedAt       = NOW()
                WHERE BusinessId = @BusinessId";

            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);

            cmd.Parameters.AddWithValue("@BusinessId",      businessId);
            cmd.Parameters.AddWithValue("@Status",          status);
            cmd.Parameters.AddWithValue("@ApprovedBy",      (object?)approvedBy ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@ApprovedAt",      status == "Approved" ? DateTime.UtcNow : DBNull.Value);
            cmd.Parameters.AddWithValue("@RejectionReason", (object?)rejectionReason ?? DBNull.Value);

            var rows = await cmd.ExecuteNonQueryAsync();
            return rows > 0;
        }

        // ────────────────────────────────────────────────────────────
        // FULL BUSINESS LISTING: categories / services / images
        // ────────────────────────────────────────────────────────────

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

        private static BusinessService MapBusinessService(MySqlDataReader reader)
        {
            return new BusinessService
            {
                ServiceId   = reader.GetInt32("ServiceId"),
                BusinessId  = reader.GetInt32("BusinessId"),
                ServiceName = reader.GetString("ServiceName"),
                Description = reader.IsDBNull(reader.GetOrdinal("Description")) ? null : reader.GetString("Description"),
                Price       = reader.IsDBNull(reader.GetOrdinal("Price"))       ? null : reader.GetDecimal("Price"),
                IsActive    = reader.GetBoolean("IsActive"),
                CreatedAt   = reader.GetDateTime("CreatedAt"),
                UpdatedAt   = reader.GetDateTime("UpdatedAt"),
            };
        }

        private static BusinessImage MapBusinessImage(MySqlDataReader reader)
        {
            return new BusinessImage
            {
                BusinessImageId = reader.GetInt32("BusinessImageId"),
                BusinessId      = reader.GetInt32("BusinessId"),
                ImageUrl        = reader.GetString("ImageUrl"),
                DisplayOrder    = reader.GetInt32("DisplayOrder"),
                CreatedAt       = reader.GetDateTime("CreatedAt"),
            };
        }

        public async Task<List<Category>> GetCategoriesForBusinessAsync(int businessId)
        {
            const string sql = @"
                SELECT c.* FROM Categories c
                INNER JOIN BusinessCategories bc ON bc.CategoryId = c.CategoryId
                WHERE bc.BusinessId = @BusinessId
                ORDER BY c.CategoryName";

            var categories = new List<Category>();
            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("@BusinessId", businessId);

            await using var reader = (MySqlDataReader)await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
                categories.Add(MapCategory(reader));

            return categories;
        }

        public async Task<List<BusinessService>> GetServicesForBusinessAsync(int businessId)
        {
            const string sql = "SELECT * FROM BusinessServices WHERE BusinessId = @BusinessId ORDER BY ServiceId";

            var services = new List<BusinessService>();
            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("@BusinessId", businessId);

            await using var reader = (MySqlDataReader)await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
                services.Add(MapBusinessService(reader));

            return services;
        }

        public async Task<List<BusinessImage>> GetImagesForBusinessAsync(int businessId)
        {
            const string sql = "SELECT * FROM BusinessImages WHERE BusinessId = @BusinessId ORDER BY DisplayOrder, BusinessImageId";

            var images = new List<BusinessImage>();
            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("@BusinessId", businessId);

            await using var reader = (MySqlDataReader)await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
                images.Add(MapBusinessImage(reader));

            return images;
        }

        /// <summary>
        /// Inserts the Business row plus its categories, services, and images in a single transaction.
        /// Rolls back entirely (no partial rows in any of the four tables) if any step fails.
        /// </summary>
        public async Task<int> CreateBusinessWithDetailsAsync(
            Business business,
            List<int> categoryIds,
            List<BusinessServiceRequestDto> services,
            List<string> imageUrls)
        {
            const string insertBusinessSql = @"
                INSERT INTO Businesses (
                    OwnerUserId, BusinessName, Email, PhoneNumber, Address, City, State, Country,
                    Pincode, Latitude, Longitude, Description,
                    Website, WhatsAppNumber, OpeningTime, ClosingTime, WorkingDays,
                    Status, CreatedAt, UpdatedAt
                ) VALUES (
                    @OwnerUserId, @BusinessName, @Email, @PhoneNumber, @Address, @City, @State, @Country,
                    @Pincode, @Latitude, @Longitude, @Description,
                    @Website, @WhatsAppNumber, @OpeningTime, @ClosingTime, @WorkingDays,
                    @Status, NOW(), NOW()
                );
                SELECT LAST_INSERT_ID();";

            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await using var transaction = await conn.BeginTransactionAsync();

            try
            {
                int businessId;
                await using (var cmd = new MySqlCommand(insertBusinessSql, conn, (MySqlTransaction)transaction))
                {
                    cmd.Parameters.AddWithValue("@OwnerUserId",  business.OwnerUserId);
                    cmd.Parameters.AddWithValue("@BusinessName", business.BusinessName);
                    cmd.Parameters.AddWithValue("@Email",        business.Email);
                    cmd.Parameters.AddWithValue("@PhoneNumber",  business.PhoneNumber);
                    cmd.Parameters.AddWithValue("@Address",      business.Address);
                    cmd.Parameters.AddWithValue("@City",         business.City);
                    cmd.Parameters.AddWithValue("@State",        business.State);
                    cmd.Parameters.AddWithValue("@Country",      business.Country);
                    cmd.Parameters.AddWithValue("@Pincode",      (object?)business.Pincode     ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("@Latitude",     (object?)business.Latitude    ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("@Longitude",    (object?)business.Longitude   ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("@Description",  (object?)business.Description ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("@Website",        (object?)business.Website        ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("@WhatsAppNumber", (object?)business.WhatsAppNumber ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("@OpeningTime",    (object?)business.OpeningTime    ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("@ClosingTime",    (object?)business.ClosingTime    ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("@WorkingDays",    (object?)business.WorkingDays    ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("@Status",       business.Status);

                    businessId = Convert.ToInt32(await cmd.ExecuteScalarAsync());
                }

                foreach (var categoryId in categoryIds.Distinct())
                {
                    const string sql = "INSERT INTO BusinessCategories (BusinessId, CategoryId, CreatedAt) VALUES (@BusinessId, @CategoryId, NOW())";
                    await using var cmd = new MySqlCommand(sql, conn, (MySqlTransaction)transaction);
                    cmd.Parameters.AddWithValue("@BusinessId", businessId);
                    cmd.Parameters.AddWithValue("@CategoryId", categoryId);
                    await cmd.ExecuteNonQueryAsync();
                }

                foreach (var service in services)
                {
                    const string sql = @"
                        INSERT INTO BusinessServices (BusinessId, ServiceName, Description, Price, IsActive, CreatedAt, UpdatedAt)
                        VALUES (@BusinessId, @ServiceName, @Description, @Price, TRUE, NOW(), NOW())";
                    await using var cmd = new MySqlCommand(sql, conn, (MySqlTransaction)transaction);
                    cmd.Parameters.AddWithValue("@BusinessId",  businessId);
                    cmd.Parameters.AddWithValue("@ServiceName", service.ServiceName);
                    cmd.Parameters.AddWithValue("@Description", (object?)service.Description ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("@Price",       (object?)service.Price ?? DBNull.Value);
                    await cmd.ExecuteNonQueryAsync();
                }

                var displayOrder = 0;
                foreach (var url in imageUrls)
                {
                    const string sql = @"
                        INSERT INTO BusinessImages (BusinessId, ImageUrl, DisplayOrder, CreatedAt)
                        VALUES (@BusinessId, @ImageUrl, @DisplayOrder, NOW())";
                    await using var cmd = new MySqlCommand(sql, conn, (MySqlTransaction)transaction);
                    cmd.Parameters.AddWithValue("@BusinessId",   businessId);
                    cmd.Parameters.AddWithValue("@ImageUrl",     url);
                    cmd.Parameters.AddWithValue("@DisplayOrder", displayOrder++);
                    await cmd.ExecuteNonQueryAsync();
                }

                await transaction.CommitAsync();
                return businessId;
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }

        /// <summary>
        /// Updates core business fields plus (optionally) categories, services, and images in a single transaction.
        /// Never touches Status, ApprovedBy, ApprovedAt, or RejectionReason.
        /// </summary>
        public async Task<bool> UpdateBusinessWithDetailsAsync(
            int businessId,
            UpdateBusinessRequestDto dto,
            Business existing,
            List<int>? categoryIds,
            List<BusinessServiceRequestDto>? services,
            List<int>? removeImageIds,
            List<string>? newImageUrls)
        {
            const string updateBusinessSql = @"
                UPDATE Businesses SET
                    BusinessName = @BusinessName,
                    Email        = @Email,
                    PhoneNumber  = @PhoneNumber,
                    Address      = @Address,
                    City         = @City,
                    State        = @State,
                    Country      = @Country,
                    Pincode      = @Pincode,
                    Latitude     = @Latitude,
                    Longitude    = @Longitude,
                    Description  = @Description,
                    Website        = @Website,
                    WhatsAppNumber = @WhatsAppNumber,
                    OpeningTime    = @OpeningTime,
                    ClosingTime    = @ClosingTime,
                    WorkingDays    = @WorkingDays,
                    UpdatedAt    = NOW()
                WHERE BusinessId = @BusinessId";

            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await using var transaction = await conn.BeginTransactionAsync();

            try
            {
                await using (var cmd = new MySqlCommand(updateBusinessSql, conn, (MySqlTransaction)transaction))
                {
                    cmd.Parameters.AddWithValue("@BusinessId",   businessId);
                    cmd.Parameters.AddWithValue("@BusinessName", dto.BusinessName ?? existing.BusinessName);
                    cmd.Parameters.AddWithValue("@Email",        dto.Email        ?? existing.Email);
                    cmd.Parameters.AddWithValue("@PhoneNumber",  dto.PhoneNumber  ?? existing.PhoneNumber);
                    cmd.Parameters.AddWithValue("@Address",      dto.Address      ?? existing.Address);
                    cmd.Parameters.AddWithValue("@City",         dto.City         ?? existing.City);
                    cmd.Parameters.AddWithValue("@State",        dto.State        ?? existing.State);
                    cmd.Parameters.AddWithValue("@Country",      dto.Country      ?? existing.Country);
                    cmd.Parameters.AddWithValue("@Pincode",      (object?)(dto.Pincode ?? existing.Pincode)         ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("@Latitude",     (object?)(dto.Latitude ?? existing.Latitude)       ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("@Longitude",    (object?)(dto.Longitude ?? existing.Longitude)     ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("@Description",  (object?)(dto.Description ?? existing.Description) ?? DBNull.Value);
                    // For the optional profile extras: null = keep, "" = clear.
                    cmd.Parameters.AddWithValue("@Website",        (object?)KeepOrClear(dto.Website, existing.Website) ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("@WhatsAppNumber", (object?)KeepOrClear(dto.WhatsAppNumber, existing.WhatsAppNumber) ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("@OpeningTime",    (object?)KeepOrClearTime(dto.OpeningTime, existing.OpeningTime) ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("@ClosingTime",    (object?)KeepOrClearTime(dto.ClosingTime, existing.ClosingTime) ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("@WorkingDays",    (object?)KeepOrClear(dto.WorkingDays, existing.WorkingDays) ?? DBNull.Value);
                    await cmd.ExecuteNonQueryAsync();
                }

                if (categoryIds != null)
                {
                    await using (var del = new MySqlCommand("DELETE FROM BusinessCategories WHERE BusinessId = @BusinessId", conn, (MySqlTransaction)transaction))
                    {
                        del.Parameters.AddWithValue("@BusinessId", businessId);
                        await del.ExecuteNonQueryAsync();
                    }

                    foreach (var categoryId in categoryIds.Distinct())
                    {
                        const string sql = "INSERT INTO BusinessCategories (BusinessId, CategoryId, CreatedAt) VALUES (@BusinessId, @CategoryId, NOW())";
                        await using var ins = new MySqlCommand(sql, conn, (MySqlTransaction)transaction);
                        ins.Parameters.AddWithValue("@BusinessId", businessId);
                        ins.Parameters.AddWithValue("@CategoryId", categoryId);
                        await ins.ExecuteNonQueryAsync();
                    }
                }

                if (services != null)
                {
                    var existingIds = new List<int>();
                    await using (var sel = new MySqlCommand("SELECT ServiceId FROM BusinessServices WHERE BusinessId = @BusinessId", conn, (MySqlTransaction)transaction))
                    {
                        sel.Parameters.AddWithValue("@BusinessId", businessId);
                        await using var reader = (MySqlDataReader)await sel.ExecuteReaderAsync();
                        while (await reader.ReadAsync())
                            existingIds.Add(reader.GetInt32("ServiceId"));
                    }

                    // Only IDs that actually belong to this business are treated as "update"; anything else is inserted as new.
                    var submittedOwnedIds = services
                        .Where(s => s.ServiceId.HasValue && existingIds.Contains(s.ServiceId.Value))
                        .Select(s => s.ServiceId!.Value)
                        .ToList();

                    foreach (var idToDelete in existingIds.Except(submittedOwnedIds))
                    {
                        await using var del = new MySqlCommand(
                            "DELETE FROM BusinessServices WHERE ServiceId = @ServiceId AND BusinessId = @BusinessId", conn, (MySqlTransaction)transaction);
                        del.Parameters.AddWithValue("@ServiceId", idToDelete);
                        del.Parameters.AddWithValue("@BusinessId", businessId);
                        await del.ExecuteNonQueryAsync();
                    }

                    foreach (var service in services)
                    {
                        if (service.ServiceId.HasValue && submittedOwnedIds.Contains(service.ServiceId.Value))
                        {
                            const string sql = @"
                                UPDATE BusinessServices SET
                                    ServiceName = @ServiceName,
                                    Description = @Description,
                                    Price       = @Price,
                                    UpdatedAt   = NOW()
                                WHERE ServiceId = @ServiceId AND BusinessId = @BusinessId";
                            await using var upd = new MySqlCommand(sql, conn, (MySqlTransaction)transaction);
                            upd.Parameters.AddWithValue("@ServiceName", service.ServiceName);
                            upd.Parameters.AddWithValue("@Description", (object?)service.Description ?? DBNull.Value);
                            upd.Parameters.AddWithValue("@Price",       (object?)service.Price ?? DBNull.Value);
                            upd.Parameters.AddWithValue("@ServiceId",   service.ServiceId!.Value);
                            upd.Parameters.AddWithValue("@BusinessId",  businessId);
                            await upd.ExecuteNonQueryAsync();
                        }
                        else
                        {
                            const string sql = @"
                                INSERT INTO BusinessServices (BusinessId, ServiceName, Description, Price, IsActive, CreatedAt, UpdatedAt)
                                VALUES (@BusinessId, @ServiceName, @Description, @Price, TRUE, NOW(), NOW())";
                            await using var ins = new MySqlCommand(sql, conn, (MySqlTransaction)transaction);
                            ins.Parameters.AddWithValue("@BusinessId",  businessId);
                            ins.Parameters.AddWithValue("@ServiceName", service.ServiceName);
                            ins.Parameters.AddWithValue("@Description", (object?)service.Description ?? DBNull.Value);
                            ins.Parameters.AddWithValue("@Price",       (object?)service.Price ?? DBNull.Value);
                            await ins.ExecuteNonQueryAsync();
                        }
                    }
                }

                if (removeImageIds != null && removeImageIds.Count > 0)
                {
                    foreach (var imageId in removeImageIds.Distinct())
                    {
                        await using var del = new MySqlCommand(
                            "DELETE FROM BusinessImages WHERE BusinessImageId = @BusinessImageId AND BusinessId = @BusinessId", conn, (MySqlTransaction)transaction);
                        del.Parameters.AddWithValue("@BusinessImageId", imageId);
                        del.Parameters.AddWithValue("@BusinessId", businessId);
                        await del.ExecuteNonQueryAsync();
                    }
                }

                if (newImageUrls != null && newImageUrls.Count > 0)
                {
                    int nextOrder;
                    await using (var maxCmd = new MySqlCommand(
                        "SELECT COALESCE(MAX(DisplayOrder), -1) + 1 FROM BusinessImages WHERE BusinessId = @BusinessId", conn, (MySqlTransaction)transaction))
                    {
                        maxCmd.Parameters.AddWithValue("@BusinessId", businessId);
                        nextOrder = Convert.ToInt32(await maxCmd.ExecuteScalarAsync());
                    }

                    foreach (var url in newImageUrls)
                    {
                        const string sql = @"
                            INSERT INTO BusinessImages (BusinessId, ImageUrl, DisplayOrder, CreatedAt)
                            VALUES (@BusinessId, @ImageUrl, @DisplayOrder, NOW())";
                        await using var ins = new MySqlCommand(sql, conn, (MySqlTransaction)transaction);
                        ins.Parameters.AddWithValue("@BusinessId",   businessId);
                        ins.Parameters.AddWithValue("@ImageUrl",     url);
                        ins.Parameters.AddWithValue("@DisplayOrder", nextOrder++);
                        await ins.ExecuteNonQueryAsync();
                    }
                }

                await transaction.CommitAsync();
                return true;
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }
            // ────────────────────────────────────────────────────────────
        // PROFILE EXTRAS / LOOKUPS (design features)
        // ────────────────────────────────────────────────────────────

        /// <summary>null = keep existing value, "" (or whitespace) = clear it, otherwise the trimmed new value.</summary>
        private static string? KeepOrClear(string? incoming, string? existing)
            => incoming == null ? existing : (string.IsNullOrWhiteSpace(incoming) ? null : incoming.Trim());

        private static TimeSpan? KeepOrClearTime(string? incoming, TimeSpan? existing)
            => incoming == null ? existing : (string.IsNullOrWhiteSpace(incoming) ? null : TimeSpan.Parse(incoming));

        /// <summary>Owner FullName per OwnerUserId, for many businesses at once.</summary>
        public async Task<Dictionary<int, string>> GetUserNamesAsync(IEnumerable<int> userIds)
        {
            var result = new Dictionary<int, string>();
            var ids = userIds.Distinct().ToList();
            if (ids.Count == 0) return result;
            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await using var cmd = new MySqlCommand { Connection = conn };
            var names = ids.Select((_, i) => $"@u{i}").ToList();
            for (int i = 0; i < ids.Count; i++) cmd.Parameters.AddWithValue(names[i], ids[i]);
            cmd.CommandText = $"SELECT UserId, FullName FROM Users WHERE UserId IN ({string.Join(",", names)})";
            await using var reader = (MySqlDataReader)await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync()) result[reader.GetInt32("UserId")] = reader.GetString("FullName");
            return result;
        }

        /// <summary>Businesses with the given ids and status, returned in the order of <paramref name="ids"/>.</summary>
        public async Task<List<Business>> GetBusinessesByIdsAsync(List<int> ids, string status)
        {
            if (ids.Count == 0) return new List<Business>();
            var found = new Dictionary<int, Business>();
            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await using var cmd = new MySqlCommand { Connection = conn };
            var names = ids.Distinct().Select((_, i) => $"@b{i}").ToList();
            var distinct = ids.Distinct().ToList();
            for (int i = 0; i < distinct.Count; i++) cmd.Parameters.AddWithValue(names[i], distinct[i]);
            cmd.Parameters.AddWithValue("@Status", status);
            cmd.CommandText = $"SELECT * FROM Businesses WHERE Status = @Status AND BusinessId IN ({string.Join(",", names)})";
            await using var reader = (MySqlDataReader)await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                var b = MapBusiness(reader);
                found[b.BusinessId] = b;
            }
            return ids.Where(found.ContainsKey).Select(id => found[id]).ToList();
        }
    }
}
