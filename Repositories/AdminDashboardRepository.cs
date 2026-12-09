using Connect_Guru.Models;
using Connect_Guru.Models.AdminPanel;
using MySql.Data.MySqlClient;

namespace Connect_Guru.Repositories
{
    /// <summary>
    /// Knows which tables exist in the connected database (cached for 5 minutes), so the admin
    /// dashboard keeps working when an optional table (e.g. DemandLikes before migration 003) is missing.
    /// </summary>
    public class AdminSchemaInfo
    {
        private readonly string _connectionString;
        private HashSet<string> _tables = new(StringComparer.OrdinalIgnoreCase);
        private DateTime _loadedAt = DateTime.MinValue;
        private readonly SemaphoreSlim _lock = new(1, 1);

        public static readonly string[] Optional =
        {
            "BusinessReviews", "BusinessFollowers", "SavedBusinesses", "BusinessInquiries", "BusinessViews",
            "BusinessProducts", "DemandImages", "DemandLikes", "DemandComments", "Notifications",
        };

        public AdminSchemaInfo(IConfiguration configuration)
        {
            _connectionString = configuration.GetConnectionString("DefaultConnection")
                ?? throw new InvalidOperationException("Connection string 'DefaultConnection' is not configured.");
        }

        public async Task<HashSet<string>> GetTablesAsync()
        {
            if (DateTime.UtcNow - _loadedAt < TimeSpan.FromMinutes(5)) return _tables;
            await _lock.WaitAsync();
            try
            {
                if (DateTime.UtcNow - _loadedAt < TimeSpan.FromMinutes(5)) return _tables;
                var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                await using var conn = new MySqlConnection(_connectionString);
                await conn.OpenAsync();
                await using var cmd = new MySqlCommand(
                    "SELECT TABLE_NAME FROM information_schema.TABLES WHERE TABLE_SCHEMA = DATABASE()", conn);
                await using var r = await cmd.ExecuteReaderAsync();
                while (await r.ReadAsync()) set.Add(r.GetString(0));
                _tables = set;
                _loadedAt = DateTime.UtcNow;
                return _tables;
            }
            finally { _lock.Release(); }
        }
    }

    /// <summary>
    /// All queries behind the admin web dashboard (/admin). Uses only the existing tables —
    /// it never creates or alters tables. Writes are limited to admin moderation actions
    /// (user status/password, demand status, review delete, comment hide).
    /// </summary>
    public class AdminDashboardRepository
    {
        private readonly string _connectionString;
        private readonly AdminSchemaInfo _schema;
        private HashSet<string> _tables = new(StringComparer.OrdinalIgnoreCase);

        public AdminDashboardRepository(IConfiguration configuration, AdminSchemaInfo schema)
        {
            _connectionString = configuration.GetConnectionString("DefaultConnection")
                ?? throw new InvalidOperationException("Connection string 'DefaultConnection' is not configured.");
            _schema = schema;
        }

        // ── plumbing ────────────────────────────────────────────────────────────

        private async Task LoadSchemaAsync() => _tables = await _schema.GetTablesAsync();

        private bool Has(string table) => _tables.Contains(table);

        /// <summary>SQL expression when the table exists, otherwise the fallback (default "0").</summary>
        private string Opt(string table, string expr, string fallback = "0") => Has(table) ? expr : fallback;

        /// <summary>Normalises a text expression's collation so UNIONs over different tables never clash.</summary>
        private static string Txt(string expr) => $"CONVERT({expr} USING utf8mb4) COLLATE utf8mb4_unicode_ci";

        private async Task<List<T>> QueryAsync<T>(string sql, Func<MySqlDataReader, T> map, params (string Name, object? Value)[] ps)
        {
            var list = new List<T>();
            await using var conn = new MySqlConnection(_connectionString);
            await conn.OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);
            foreach (var (n, v) in ps) cmd.Parameters.AddWithValue(n, v ?? DBNull.Value);
            await using var r = (MySqlDataReader)await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync()) list.Add(map(r));
            return list;
        }

        private async Task<long> CountAsync(string sql, params (string Name, object? Value)[] ps)
        {
            await using var conn = new MySqlConnection(_connectionString);
            await conn.OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);
            foreach (var (n, v) in ps) cmd.Parameters.AddWithValue(n, v ?? DBNull.Value);
            var o = await cmd.ExecuteScalarAsync();
            return o == null || o == DBNull.Value ? 0 : Convert.ToInt64(o);
        }

        private async Task<int> ExecAsync(string sql, params (string Name, object? Value)[] ps)
        {
            await using var conn = new MySqlConnection(_connectionString);
            await conn.OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);
            foreach (var (n, v) in ps) cmd.Parameters.AddWithValue(n, v ?? DBNull.Value);
            return await cmd.ExecuteNonQueryAsync();
        }

        private static bool IsNull(MySqlDataReader r, string c) => r.IsDBNull(r.GetOrdinal(c));
        private static string S(MySqlDataReader r, string c) => IsNull(r, c) ? "" : Convert.ToString(r[c]) ?? "";
        private static string? SN(MySqlDataReader r, string c) => IsNull(r, c) ? null : Convert.ToString(r[c]);
        private static int I(MySqlDataReader r, string c) => IsNull(r, c) ? 0 : Convert.ToInt32(r[c]);
        private static int? IN(MySqlDataReader r, string c) => IsNull(r, c) ? null : Convert.ToInt32(r[c]);
        private static decimal D(MySqlDataReader r, string c) => IsNull(r, c) ? 0 : Convert.ToDecimal(r[c]);
        private static decimal? DN(MySqlDataReader r, string c) => IsNull(r, c) ? null : Convert.ToDecimal(r[c]);
        private static DateTime T(MySqlDataReader r, string c) => IsNull(r, c) ? DateTime.MinValue : Convert.ToDateTime(r[c]);
        private static DateTime? TN(MySqlDataReader r, string c) => IsNull(r, c) ? null : Convert.ToDateTime(r[c]);
        private static bool B(MySqlDataReader r, string c) => !IsNull(r, c) && Convert.ToBoolean(r[c]);

        private static string Like(string? q) => "%" + (q ?? "").Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";

        // ── shared SELECTs ──────────────────────────────────────────────────────

        private const string RoleExpr =
            "(SELECT r.RoleName FROM UserRoles ur INNER JOIN Roles r ON r.RoleId = ur.RoleId WHERE ur.UserId = u.UserId LIMIT 1)";

        private string UserSelect => $@"
            SELECT u.UserId, u.FullName, u.Email, u.PhoneNumber, u.City, u.State, u.Status, u.CreatedAt,
                   COALESCE({RoleExpr}, 'User') AS Role,
                   (SELECT COUNT(*) FROM Demands d WHERE d.UserId = u.UserId) AS DemandCount,
                   (SELECT b.BusinessId   FROM Businesses b WHERE b.OwnerUserId = u.UserId ORDER BY b.BusinessId LIMIT 1) AS BusinessId,
                   (SELECT b.BusinessName FROM Businesses b WHERE b.OwnerUserId = u.UserId ORDER BY b.BusinessId LIMIT 1) AS BusinessName
            FROM Users u";

        private static UserRow MapUser(MySqlDataReader r) => new()
        {
            UserId = I(r, "UserId"), FullName = S(r, "FullName"), Email = S(r, "Email"), PhoneNumber = S(r, "PhoneNumber"),
            City = SN(r, "City"), State = SN(r, "State"), Status = S(r, "Status"), CreatedAt = T(r, "CreatedAt"),
            Role = S(r, "Role"), DemandCount = I(r, "DemandCount"), BusinessId = IN(r, "BusinessId"), BusinessName = SN(r, "BusinessName"),
        };

        private const string ActivePlanJoin =
            "FROM BusinessSubscriptions s INNER JOIN Plans p ON p.PlanId = s.PlanId WHERE s.BusinessId = b.BusinessId AND s.Status = 'Active' ORDER BY s.EndDate DESC LIMIT 1";

        private string BusinessSelect => $@"
            SELECT b.BusinessId, b.BusinessName, b.OwnerUserId, COALESCE(u.FullName, '') AS OwnerName, b.Email, b.PhoneNumber,
                   b.City, b.State, b.Status, b.Description, b.CreatedAt,
                   (SELECT GROUP_CONCAT(c.CategoryName ORDER BY c.CategoryName SEPARATOR ', ')
                      FROM BusinessCategories bc INNER JOIN Categories c ON c.CategoryId = bc.CategoryId
                     WHERE bc.BusinessId = b.BusinessId) AS Categories,
                   (SELECT bi.ImageUrl FROM BusinessImages bi WHERE bi.BusinessId = b.BusinessId
                     ORDER BY bi.DisplayOrder, bi.BusinessImageId LIMIT 1) AS CoverImage,
                   {Opt("BusinessReviews", "(SELECT COALESCE(AVG(rv.Rating), 0) FROM BusinessReviews rv WHERE rv.BusinessId = b.BusinessId)")} AS Rating,
                   {Opt("BusinessReviews", "(SELECT COUNT(*) FROM BusinessReviews rv WHERE rv.BusinessId = b.BusinessId)")} AS ReviewCount,
                   (SELECT COUNT(*) FROM DemandResponses dr WHERE dr.BusinessId = b.BusinessId) AS ResponseCount,
                   {Opt("BusinessFollowers", "(SELECT COUNT(*) FROM BusinessFollowers f WHERE f.BusinessId = b.BusinessId)")} AS FollowerCount,
                   {Opt("BusinessInquiries", "(SELECT COUNT(*) FROM BusinessInquiries iq WHERE iq.BusinessId = b.BusinessId)")} AS InquiryCount,
                   {Opt("BusinessViews", "(SELECT COUNT(*) FROM BusinessViews bv WHERE bv.BusinessId = b.BusinessId)")} AS ViewCount,
                   (SELECT p.PlanName {ActivePlanJoin}) AS PlanName,
                   (SELECT p.Price {ActivePlanJoin}) AS PlanPrice
            FROM Businesses b
            LEFT JOIN Users u ON u.UserId = b.OwnerUserId";

        private static BusinessRow MapBusiness(MySqlDataReader r) => new()
        {
            BusinessId = I(r, "BusinessId"), BusinessName = S(r, "BusinessName"), OwnerUserId = I(r, "OwnerUserId"),
            OwnerName = S(r, "OwnerName"), Email = S(r, "Email"), PhoneNumber = S(r, "PhoneNumber"), City = S(r, "City"),
            State = S(r, "State"), Status = S(r, "Status"), Description = SN(r, "Description"), CreatedAt = T(r, "CreatedAt"),
            Categories = SN(r, "Categories"), CoverImage = SN(r, "CoverImage"), Rating = Math.Round(D(r, "Rating"), 1),
            ReviewCount = I(r, "ReviewCount"), ResponseCount = I(r, "ResponseCount"), FollowerCount = I(r, "FollowerCount"),
            InquiryCount = I(r, "InquiryCount"), ViewCount = I(r, "ViewCount"), PlanName = SN(r, "PlanName"), PlanPrice = D(r, "PlanPrice"),
        };

        private string DemandSelect => $@"
            SELECT d.DemandId, d.Title, d.Description, d.UserId, COALESCE(u.FullName, '') AS UserName, d.CategoryId,
                   COALESCE(c.CategoryName, '') AS CategoryName, d.City, d.State, d.Budget, d.Status, d.CreatedAt,
                   {Opt("DemandImages", "(SELECT di.ImageUrl FROM DemandImages di WHERE di.DemandId = d.DemandId ORDER BY di.DisplayOrder, di.DemandImageId LIMIT 1)", "NULL")} AS CoverImage,
                   {Opt("DemandImages", "(SELECT COUNT(*) FROM DemandImages di WHERE di.DemandId = d.DemandId)")} AS ImageCount,
                   (SELECT COUNT(*) FROM DemandResponses dr WHERE dr.DemandId = d.DemandId) AS ResponseCount,
                   {Opt("DemandLikes", "(SELECT COUNT(*) FROM DemandLikes dl WHERE dl.DemandId = d.DemandId)")} AS LikeCount,
                   {Opt("DemandComments", "(SELECT COUNT(*) FROM DemandComments dc WHERE dc.DemandId = d.DemandId AND dc.IsDeleted = 0)")} AS CommentCount,
                   (SELECT COUNT(*) FROM DemandViews dv WHERE dv.DemandId = d.DemandId) AS ViewCount
            FROM Demands d
            LEFT JOIN Users u ON u.UserId = d.UserId
            LEFT JOIN Categories c ON c.CategoryId = d.CategoryId";

        private static DemandCard MapDemand(MySqlDataReader r) => new()
        {
            DemandId = I(r, "DemandId"), Title = S(r, "Title"), Description = SN(r, "Description"), UserId = I(r, "UserId"),
            UserName = S(r, "UserName"), CategoryId = I(r, "CategoryId"), CategoryName = S(r, "CategoryName"), City = S(r, "City"),
            State = S(r, "State"), Budget = DN(r, "Budget"), Status = S(r, "Status"), CreatedAt = T(r, "CreatedAt"),
            CoverImage = SN(r, "CoverImage"), ImageCount = I(r, "ImageCount"), ResponseCount = I(r, "ResponseCount"),
            LikeCount = I(r, "LikeCount"), CommentCount = I(r, "CommentCount"), ViewCount = I(r, "ViewCount"),
        };

        private const string ResponseSelect = @"
            SELECT dr.ResponseId, dr.DemandId, COALESCE(d.Title, '') AS DemandTitle, COALESCE(d.UserId, 0) AS CustomerId,
                   COALESCE(cu.FullName, '') AS CustomerName, dr.BusinessId, COALESCE(b.BusinessName, '') AS BusinessName,
                   dr.Message, dr.Status, dr.CreatedAt
            FROM DemandResponses dr
            LEFT JOIN Demands d     ON d.DemandId = dr.DemandId
            LEFT JOIN Users cu      ON cu.UserId = d.UserId
            LEFT JOIN Businesses b  ON b.BusinessId = dr.BusinessId";

        private static ResponseRow MapResponse(MySqlDataReader r) => new()
        {
            ResponseId = I(r, "ResponseId"), DemandId = I(r, "DemandId"), DemandTitle = S(r, "DemandTitle"),
            CustomerId = I(r, "CustomerId"), CustomerName = S(r, "CustomerName"), BusinessId = I(r, "BusinessId"),
            BusinessName = S(r, "BusinessName"), Message = SN(r, "Message"), Status = S(r, "Status"), CreatedAt = T(r, "CreatedAt"),
        };

        private const string ReviewSelect = @"
            SELECT rv.ReviewId, rv.BusinessId, COALESCE(b.BusinessName, '') AS BusinessName, rv.UserId,
                   COALESCE(u.FullName, '') AS UserName, rv.Rating, rv.Comment, rv.CreatedAt
            FROM BusinessReviews rv
            LEFT JOIN Businesses b ON b.BusinessId = rv.BusinessId
            LEFT JOIN Users u      ON u.UserId = rv.UserId";

        private static ReviewRow MapReview(MySqlDataReader r) => new()
        {
            ReviewId = I(r, "ReviewId"), BusinessId = I(r, "BusinessId"), BusinessName = S(r, "BusinessName"), UserId = I(r, "UserId"),
            UserName = S(r, "UserName"), Rating = I(r, "Rating"), Comment = SN(r, "Comment"), CreatedAt = T(r, "CreatedAt"),
        };

        private const string InquirySelect = @"
            SELECT iq.InquiryId, iq.BusinessId, COALESCE(b.BusinessName, '') AS BusinessName, iq.UserId,
                   COALESCE(u.FullName, '') AS UserName, u.PhoneNumber AS UserPhone, iq.Message, iq.Status, iq.CreatedAt
            FROM BusinessInquiries iq
            LEFT JOIN Businesses b ON b.BusinessId = iq.BusinessId
            LEFT JOIN Users u      ON u.UserId = iq.UserId";

        private static InquiryRow MapInquiry(MySqlDataReader r) => new()
        {
            InquiryId = I(r, "InquiryId"), BusinessId = I(r, "BusinessId"), BusinessName = S(r, "BusinessName"), UserId = I(r, "UserId"),
            UserName = S(r, "UserName"), UserPhone = SN(r, "UserPhone"), Message = S(r, "Message"), Status = S(r, "Status"), CreatedAt = T(r, "CreatedAt"),
        };

        private const string CommentSelect = @"
            SELECT dc.CommentId, dc.DemandId, COALESCE(d.Title, '') AS DemandTitle, dc.UserId, COALESCE(u.FullName, '') AS UserName,
                   dc.Comment, dc.CreatedAt
            FROM DemandComments dc
            LEFT JOIN Demands d ON d.DemandId = dc.DemandId
            LEFT JOIN Users u   ON u.UserId = dc.UserId";

        private static CommentRow MapComment(MySqlDataReader r) => new()
        {
            CommentId = I(r, "CommentId"), DemandId = I(r, "DemandId"), DemandTitle = S(r, "DemandTitle"), UserId = I(r, "UserId"),
            UserName = S(r, "UserName"), Comment = S(r, "Comment"), CreatedAt = T(r, "CreatedAt"),
        };

        private const string PaymentSelect = @"
            SELECT py.PaymentId, py.BusinessId, COALESCE(b.BusinessName, '') AS BusinessName, p.PlanName, py.Amount, py.Currency,
                   py.PaymentGateway, py.OrderId, py.PaymentIdFromGateway, py.Status, py.PaidAt, py.CreatedAt
            FROM Payments py
            LEFT JOIN Businesses b             ON b.BusinessId = py.BusinessId
            LEFT JOIN BusinessSubscriptions s  ON s.SubscriptionId = py.SubscriptionId
            LEFT JOIN Plans p                  ON p.PlanId = s.PlanId";

        private static PaymentRow MapPayment(MySqlDataReader r) => new()
        {
            PaymentId = I(r, "PaymentId"), BusinessId = I(r, "BusinessId"), BusinessName = S(r, "BusinessName"), PlanName = SN(r, "PlanName"),
            Amount = D(r, "Amount"), Currency = S(r, "Currency"), Gateway = S(r, "PaymentGateway"), OrderId = SN(r, "OrderId"),
            GatewayPaymentId = SN(r, "PaymentIdFromGateway"), Status = S(r, "Status"), PaidAt = TN(r, "PaidAt"), CreatedAt = T(r, "CreatedAt"),
        };

        private const string SubscriptionSelect = @"
            SELECT s.SubscriptionId, s.BusinessId, COALESCE(b.BusinessName, '') AS BusinessName, COALESCE(p.PlanName, '') AS PlanName,
                   COALESCE(p.Price, 0) AS Price, s.StartDate, s.EndDate, s.Status
            FROM BusinessSubscriptions s
            LEFT JOIN Businesses b ON b.BusinessId = s.BusinessId
            LEFT JOIN Plans p      ON p.PlanId = s.PlanId";

        private static SubscriptionRow MapSubscription(MySqlDataReader r) => new()
        {
            SubscriptionId = I(r, "SubscriptionId"), BusinessId = I(r, "BusinessId"), BusinessName = S(r, "BusinessName"),
            PlanName = S(r, "PlanName"), Price = D(r, "Price"), StartDate = T(r, "StartDate"), EndDate = T(r, "EndDate"), Status = S(r, "Status"),
        };

        // ── overview ────────────────────────────────────────────────────────────

        public async Task<OverviewVm> GetOverviewAsync()
        {
            await LoadSchemaAsync();
            var vm = new OverviewVm
            {
                MissingTables = AdminSchemaInfo.Optional.Where(t => !Has(t)).ToList(),
            };

            string Role(string name) =>
                $"(SELECT COUNT(DISTINCT ur.UserId) FROM UserRoles ur INNER JOIN Roles r ON r.RoleId = ur.RoleId WHERE r.RoleName = '{name}')";

            var sql = $@"SELECT
                {Role("User")} AS Customers,
                {Role("Business")} AS Owners,
                (SELECT COUNT(*) FROM Users) AS TotalUsers,
                (SELECT COUNT(*) FROM Users WHERE CreatedAt >= NOW() - INTERVAL 7 DAY) AS NewUsers7,
                (SELECT COUNT(*) FROM Users WHERE CreatedAt >= NOW() - INTERVAL 14 DAY AND CreatedAt < NOW() - INTERVAL 7 DAY) AS NewUsersPrev7,
                (SELECT COUNT(*) FROM Businesses) AS Businesses,
                (SELECT COUNT(*) FROM Businesses WHERE Status = 'Pending') AS PendingBusinesses,
                (SELECT COUNT(*) FROM Businesses WHERE CreatedAt >= NOW() - INTERVAL 7 DAY) AS NewBiz7,
                (SELECT COUNT(*) FROM Businesses WHERE CreatedAt >= NOW() - INTERVAL 14 DAY AND CreatedAt < NOW() - INTERVAL 7 DAY) AS NewBizPrev7,
                (SELECT COUNT(*) FROM Demands) AS Demands,
                (SELECT COUNT(*) FROM Demands WHERE Status = 'Open') AS OpenDemands,
                (SELECT COUNT(*) FROM Demands WHERE CreatedAt >= NOW() - INTERVAL 7 DAY) AS NewDemands7,
                (SELECT COUNT(*) FROM Demands WHERE CreatedAt >= NOW() - INTERVAL 14 DAY AND CreatedAt < NOW() - INTERVAL 7 DAY) AS NewDemandsPrev7,
                (SELECT COUNT(*) FROM DemandResponses) AS Responses,
                (SELECT COUNT(*) FROM DemandResponses WHERE Status = 'Accepted') AS AcceptedResponses,
                {Opt("BusinessInquiries", "(SELECT COUNT(*) FROM BusinessInquiries)")} AS Inquiries,
                {Opt("BusinessReviews", "(SELECT COUNT(*) FROM BusinessReviews)")} AS Reviews,
                {Opt("BusinessReviews", "(SELECT COALESCE(AVG(Rating), 0) FROM BusinessReviews)")} AS AvgRating,
                (SELECT COALESCE(SUM(Amount), 0) FROM Payments WHERE Status = 'Success') AS RevenueTotal,
                (SELECT COALESCE(SUM(Amount), 0) FROM Payments WHERE Status = 'Success'
                    AND COALESCE(PaidAt, CreatedAt) >= DATE_FORMAT(CURDATE(), '%Y-%m-01')) AS RevenueThisMonth,
                (SELECT COALESCE(SUM(Amount), 0) FROM Payments WHERE Status = 'Success'
                    AND COALESCE(PaidAt, CreatedAt) >= DATE_FORMAT(CURDATE() - INTERVAL 1 MONTH, '%Y-%m-01')
                    AND COALESCE(PaidAt, CreatedAt) <  DATE_FORMAT(CURDATE(), '%Y-%m-01')) AS RevenueLastMonth,
                (SELECT COUNT(*) FROM BusinessSubscriptions s INNER JOIN Plans p ON p.PlanId = s.PlanId
                    WHERE s.Status = 'Active' AND p.Price > 0) AS PaidSubs";

            await QueryAsync(sql, r =>
            {
                vm.Customers = I(r, "Customers"); vm.BusinessOwners = I(r, "Owners"); vm.TotalUsers = I(r, "TotalUsers");
                vm.NewUsers7 = I(r, "NewUsers7"); vm.NewUsersPrev7 = I(r, "NewUsersPrev7");
                vm.Businesses = I(r, "Businesses"); vm.PendingBusinesses = I(r, "PendingBusinesses");
                vm.NewBusinesses7 = I(r, "NewBiz7"); vm.NewBusinessesPrev7 = I(r, "NewBizPrev7");
                vm.Demands = I(r, "Demands"); vm.OpenDemands = I(r, "OpenDemands");
                vm.NewDemands7 = I(r, "NewDemands7"); vm.NewDemandsPrev7 = I(r, "NewDemandsPrev7");
                vm.Responses = I(r, "Responses"); vm.AcceptedResponses = I(r, "AcceptedResponses");
                vm.Inquiries = I(r, "Inquiries"); vm.Reviews = I(r, "Reviews"); vm.AverageRating = Math.Round(D(r, "AvgRating"), 1);
                vm.RevenueTotal = D(r, "RevenueTotal"); vm.RevenueThisMonth = D(r, "RevenueThisMonth"); vm.RevenueLastMonth = D(r, "RevenueLastMonth");
                vm.ActivePaidSubscriptions = I(r, "PaidSubs");
                return 0;
            });

            vm.BusinessStatus = (await QueryAsync("SELECT Status, COUNT(*) AS C FROM Businesses GROUP BY Status",
                r => (S(r, "Status"), I(r, "C")))).ToDictionary(x => x.Item1, x => x.Item2);

            vm.Daily = await GetDailyAsync(30);
            vm.RevenueByMonth = await GetRevenueByMonthAsync(6);
            vm.TopCategories = (await GetCategoriesAsync())
                .OrderByDescending(c => c.DemandCount + c.BusinessCount).Take(6).ToList();
            vm.PendingList = await QueryAsync($"{BusinessSelect} WHERE b.Status = 'Pending' ORDER BY b.CreatedAt DESC LIMIT 6", MapBusiness);
            vm.Activity = await GetActivityAsync(null, 1, 12);
            vm.LatestDemands = await QueryAsync($"{DemandSelect} ORDER BY d.CreatedAt DESC LIMIT 8", MapDemand);
            vm.TopBusinesses = await QueryAsync(
                $"SELECT * FROM ({BusinessSelect} WHERE b.Status = 'Approved') x ORDER BY (x.ResponseCount * 3 + x.ReviewCount * 2 + x.FollowerCount + x.InquiryCount) DESC, x.Rating DESC LIMIT 5",
                MapBusiness);
            return vm;
        }

        public async Task<List<DailyPoint>> GetDailyAsync(int days)
        {
            await LoadSchemaAsync();
            var start = Connect_Guru.Controllers.AdminPanel.AdminUi.Now.Date.AddDays(-(days - 1));
            var map = Enumerable.Range(0, days).Select(i => new DailyPoint { Date = start.AddDays(i) })
                                .ToDictionary(p => p.Date);

            async Task Fill(string table, string col, Action<DailyPoint, int> set, string where = "")
            {
                var rows = await QueryAsync(
                    $"SELECT DATE({col}) AS Dt, COUNT(*) AS C FROM {table} WHERE {col} >= @Start {where} GROUP BY DATE({col})",
                    r => (T(r, "Dt").Date, I(r, "C")), ("@Start", start));
                foreach (var (dt, c) in rows) if (map.TryGetValue(dt, out var p)) set(p, c);
            }

            await Fill("Users", "CreatedAt", (p, c) => p.Signups = c);
            await Fill("Demands", "CreatedAt", (p, c) => p.Demands = c);
            await Fill("DemandResponses", "CreatedAt", (p, c) => p.Responses = c);
            if (Has("BusinessInquiries")) await Fill("BusinessInquiries", "CreatedAt", (p, c) => p.Inquiries = c);
            return map.Values.OrderBy(p => p.Date).ToList();
        }

        public async Task<List<MonthPoint>> GetRevenueByMonthAsync(int months)
        {
            var today = Connect_Guru.Controllers.AdminPanel.AdminUi.Now.Date;
            var first = new DateTime(today.Year, today.Month, 1).AddMonths(-(months - 1));
            var rows = await QueryAsync(@"
                SELECT DATE_FORMAT(COALESCE(PaidAt, CreatedAt), '%Y-%m') AS Ym, SUM(Amount) AS Amt, COUNT(*) AS C
                FROM Payments WHERE Status = 'Success' AND COALESCE(PaidAt, CreatedAt) >= @First
                GROUP BY Ym", r => (S(r, "Ym"), D(r, "Amt"), I(r, "C")), ("@First", first));
            return Enumerable.Range(0, months).Select(i =>
            {
                var m = first.AddMonths(i);
                var hit = rows.FirstOrDefault(x => x.Item1 == m.ToString("yyyy-MM"));
                return new MonthPoint { Label = m.ToString("MMM"), Amount = hit.Item2, Count = hit.Item3 };
            }).ToList();
        }

        // ── activity timeline ───────────────────────────────────────────────────

        public static readonly string[] ActivityKinds =
            { "signup", "business", "demand", "response", "review", "inquiry", "payment", "comment", "follow" };

        public async Task<List<ActivityItem>> GetActivityAsync(string? kind, int page, int pageSize)
        {
            await LoadSchemaAsync();
            var take = page * pageSize;
            var parts = new List<string>();
            string Part(string k, string uid, string uname, string bid, string bname, string refId, string refText, string at, string from) =>
                $@"(SELECT {Txt($"'{k}'")} AS Kind, {uid} AS UserId, {Txt(uname)} AS UserName, {bid} AS BusinessId, {Txt(bname)} AS BusinessName,
                           {refId} AS RefId, {Txt(refText)} AS RefText, {at} AS At {from} ORDER BY {at} DESC LIMIT {take})";

            bool Want(string k) => string.IsNullOrEmpty(kind) || kind == k;

            if (Want("signup"))
                parts.Add(Part("signup", "u.UserId", "u.FullName", "NULL", "NULL", "NULL", "COALESCE(" + RoleExpr + ", 'User')", "u.CreatedAt", "FROM Users u"));
            if (Want("business"))
                parts.Add(Part("business", "b.OwnerUserId", "ou.FullName", "b.BusinessId", "b.BusinessName", "NULL", "b.City", "b.CreatedAt",
                    "FROM Businesses b LEFT JOIN Users ou ON ou.UserId = b.OwnerUserId"));
            if (Want("demand"))
                parts.Add(Part("demand", "d.UserId", "u.FullName", "NULL", "NULL", "d.DemandId", "d.Title", "d.CreatedAt",
                    "FROM Demands d LEFT JOIN Users u ON u.UserId = d.UserId"));
            if (Want("response"))
                parts.Add(Part("response", "d.UserId", "cu.FullName", "dr.BusinessId", "b.BusinessName", "dr.DemandId", "d.Title", "dr.CreatedAt",
                    "FROM DemandResponses dr LEFT JOIN Businesses b ON b.BusinessId = dr.BusinessId LEFT JOIN Demands d ON d.DemandId = dr.DemandId LEFT JOIN Users cu ON cu.UserId = d.UserId"));
            if (Want("review") && Has("BusinessReviews"))
                parts.Add(Part("review", "rv.UserId", "u.FullName", "rv.BusinessId", "b.BusinessName", "rv.Rating", "rv.Comment", "rv.CreatedAt",
                    "FROM BusinessReviews rv LEFT JOIN Users u ON u.UserId = rv.UserId LEFT JOIN Businesses b ON b.BusinessId = rv.BusinessId"));
            if (Want("inquiry") && Has("BusinessInquiries"))
                parts.Add(Part("inquiry", "iq.UserId", "u.FullName", "iq.BusinessId", "b.BusinessName", "iq.InquiryId", "iq.Message", "iq.CreatedAt",
                    "FROM BusinessInquiries iq LEFT JOIN Users u ON u.UserId = iq.UserId LEFT JOIN Businesses b ON b.BusinessId = iq.BusinessId"));
            if (Want("payment"))
                parts.Add(Part("payment", "NULL", "NULL", "py.BusinessId", "b.BusinessName", "py.PaymentId", "CAST(py.Amount AS CHAR)", "COALESCE(py.PaidAt, py.CreatedAt)",
                    "FROM Payments py LEFT JOIN Businesses b ON b.BusinessId = py.BusinessId WHERE py.Status = 'Success'"));
            if (Want("comment") && Has("DemandComments"))
                parts.Add(Part("comment", "dc.UserId", "u.FullName", "NULL", "NULL", "dc.DemandId", "d.Title", "dc.CreatedAt",
                    "FROM DemandComments dc LEFT JOIN Users u ON u.UserId = dc.UserId LEFT JOIN Demands d ON d.DemandId = dc.DemandId WHERE dc.IsDeleted = 0"));
            if (Want("follow") && Has("BusinessFollowers"))
                parts.Add(Part("follow", "f.UserId", "u.FullName", "f.BusinessId", "b.BusinessName", "NULL", "NULL", "f.CreatedAt",
                    "FROM BusinessFollowers f LEFT JOIN Users u ON u.UserId = f.UserId LEFT JOIN Businesses b ON b.BusinessId = f.BusinessId"));

            if (parts.Count == 0) return new();
            var sql = $"SELECT * FROM ({string.Join(" UNION ALL ", parts)}) x ORDER BY x.At DESC LIMIT {pageSize} OFFSET {(page - 1) * pageSize}";
            return await QueryAsync(sql, r => new ActivityItem
            {
                Kind = S(r, "Kind"), UserId = IN(r, "UserId"), UserName = SN(r, "UserName"), BusinessId = IN(r, "BusinessId"),
                BusinessName = SN(r, "BusinessName"), RefId = IN(r, "RefId"), RefText = SN(r, "RefText"), At = T(r, "At"),
            });
        }

        // ── users / customers ───────────────────────────────────────────────────

        public async Task<PagedResult<UserRow>> GetUsersAsync(string? q, string? role, string? status, string sort, int page, int pageSize)
        {
            await LoadSchemaAsync();
            var where = new List<string>();
            var ps = new List<(string, object?)>();
            if (!string.IsNullOrWhiteSpace(q))
            {
                where.Add("(u.FullName LIKE @Q OR u.Email LIKE @Q OR u.PhoneNumber LIKE @Q OR u.City LIKE @Q)");
                ps.Add(("@Q", Like(q)));
            }
            if (!string.IsNullOrWhiteSpace(role))
            {
                where.Add("EXISTS (SELECT 1 FROM UserRoles ur INNER JOIN Roles r ON r.RoleId = ur.RoleId WHERE ur.UserId = u.UserId AND r.RoleName = @Role)");
                ps.Add(("@Role", role));
            }
            if (!string.IsNullOrWhiteSpace(status)) { where.Add("u.Status = @Status"); ps.Add(("@Status", status)); }
            var w = where.Count > 0 ? " WHERE " + string.Join(" AND ", where) : "";
            var order = sort switch
            {
                "name" => "u.FullName ASC",
                "oldest" => "u.CreatedAt ASC",
                "demands" => "DemandCount DESC, u.CreatedAt DESC",
                _ => "u.CreatedAt DESC",
            };
            var total = (int)await CountAsync($"SELECT COUNT(*) FROM Users u{w}", ps.ToArray());
            var items = await QueryAsync($"{UserSelect}{w} ORDER BY {order} LIMIT {pageSize} OFFSET {(page - 1) * pageSize}", MapUser, ps.ToArray());
            return new PagedResult<UserRow> { Items = items, Total = total, Page = page, PageSize = pageSize };
        }

        public async Task<Dictionary<string, int>> GetRoleCountsAsync()
        {
            var rows = await QueryAsync(@"SELECT r.RoleName, COUNT(DISTINCT ur.UserId) AS C FROM UserRoles ur
                                          INNER JOIN Roles r ON r.RoleId = ur.RoleId GROUP BY r.RoleName",
                r => (S(r, "RoleName"), I(r, "C")));
            var d = rows.ToDictionary(x => x.Item1, x => x.Item2, StringComparer.OrdinalIgnoreCase);
            d[""] = (int)await CountAsync("SELECT COUNT(*) FROM Users");
            return d;
        }

        public async Task<UserDetailVm?> GetUserDetailAsync(int userId)
        {
            await LoadSchemaAsync();
            var user = (await QueryAsync($"{UserSelect} WHERE u.UserId = @Id", MapUser, ("@Id", userId))).FirstOrDefault();
            if (user == null) return null;

            var vm = new UserDetailVm { User = user };
            await QueryAsync("SELECT Address, Pincode, Country, Gender, DateOfBirth, UpdatedAt, PasswordHash FROM Users WHERE UserId = @Id", r =>
            {
                vm.Address = SN(r, "Address"); vm.Pincode = SN(r, "Pincode"); vm.Country = SN(r, "Country");
                vm.Gender = SN(r, "Gender"); vm.DateOfBirth = TN(r, "DateOfBirth"); vm.UpdatedAt = T(r, "UpdatedAt");
                var stored = S(r, "PasswordHash");
                vm.PasswordIsLegacy = Services.PasswordHelper.IsLegacyHash(stored);
                vm.IsOtpAccount = stored.StartsWith("otp-");
                return 0;
            }, ("@Id", userId));

            if (user.BusinessId.HasValue)
                vm.OwnedBusiness = (await QueryAsync($"{BusinessSelect} WHERE b.BusinessId = @B", MapBusiness, ("@B", user.BusinessId.Value))).FirstOrDefault();

            vm.Demands = await QueryAsync($"{DemandSelect} WHERE d.UserId = @Id ORDER BY d.CreatedAt DESC", MapDemand, ("@Id", userId));
            vm.ResponsesReceived = await QueryAsync($"{ResponseSelect} WHERE d.UserId = @Id ORDER BY dr.CreatedAt DESC LIMIT 100", MapResponse, ("@Id", userId));
            if (Has("BusinessReviews"))
                vm.Reviews = await QueryAsync($"{ReviewSelect} WHERE rv.UserId = @Id ORDER BY rv.CreatedAt DESC", MapReview, ("@Id", userId));
            if (Has("BusinessInquiries"))
                vm.Inquiries = await QueryAsync($"{InquirySelect} WHERE iq.UserId = @Id ORDER BY iq.CreatedAt DESC", MapInquiry, ("@Id", userId));
            if (Has("BusinessFollowers"))
                vm.Following = await QueryAsync($"{BusinessSelect} WHERE b.BusinessId IN (SELECT BusinessId FROM BusinessFollowers WHERE UserId = @Id) ORDER BY b.BusinessName", MapBusiness, ("@Id", userId));
            if (Has("SavedBusinesses"))
                vm.Saved = await QueryAsync($"{BusinessSelect} WHERE b.BusinessId IN (SELECT BusinessId FROM SavedBusinesses WHERE UserId = @Id) ORDER BY b.BusinessName", MapBusiness, ("@Id", userId));
            if (Has("DemandComments"))
                vm.Comments = await QueryAsync($"{CommentSelect} WHERE dc.UserId = @Id AND dc.IsDeleted = 0 ORDER BY dc.CreatedAt DESC LIMIT 100", MapComment, ("@Id", userId));
            if (Has("DemandLikes"))
                vm.LikesGiven = (int)await CountAsync("SELECT COUNT(*) FROM DemandLikes WHERE UserId = @Id", ("@Id", userId));
            return vm;
        }

        public Task<int> SetUserStatusAsync(int userId, string status) =>
            ExecAsync("UPDATE Users SET Status = @S, UpdatedAt = NOW() WHERE UserId = @Id", ("@S", status), ("@Id", userId));

        // ── businesses / companies ──────────────────────────────────────────────

        public async Task<PagedResult<BusinessRow>> GetBusinessesAsync(string? q, string? status, int? categoryId, string? plan, string sort, int page, int pageSize)
        {
            await LoadSchemaAsync();
            var where = new List<string>();
            var ps = new List<(string, object?)>();
            if (!string.IsNullOrWhiteSpace(q))
            {
                where.Add("(b.BusinessName LIKE @Q OR b.City LIKE @Q OR b.Email LIKE @Q OR b.PhoneNumber LIKE @Q OR u.FullName LIKE @Q)");
                ps.Add(("@Q", Like(q)));
            }
            if (!string.IsNullOrWhiteSpace(status)) { where.Add("b.Status = @Status"); ps.Add(("@Status", status)); }
            if (categoryId.HasValue)
            {
                where.Add("EXISTS (SELECT 1 FROM BusinessCategories bc WHERE bc.BusinessId = b.BusinessId AND bc.CategoryId = @Cat)");
                ps.Add(("@Cat", categoryId.Value));
            }
            if (plan == "pro")  where.Add($"COALESCE((SELECT p.Price {ActivePlanJoin}), 0) > 0");
            if (plan == "free") where.Add($"COALESCE((SELECT p.Price {ActivePlanJoin}), 0) = 0");
            var w = where.Count > 0 ? " WHERE " + string.Join(" AND ", where) : "";
            var order = sort switch
            {
                "name" => "x.BusinessName ASC",
                "rating" => "x.Rating DESC, x.ReviewCount DESC",
                "responses" => "x.ResponseCount DESC",
                "oldest" => "x.CreatedAt ASC",
                _ => "x.CreatedAt DESC",
            };
            var total = (int)await CountAsync($"SELECT COUNT(*) FROM Businesses b LEFT JOIN Users u ON u.UserId = b.OwnerUserId{w}", ps.ToArray());
            var items = await QueryAsync($"SELECT * FROM ({BusinessSelect}{w}) x ORDER BY {order} LIMIT {pageSize} OFFSET {(page - 1) * pageSize}", MapBusiness, ps.ToArray());
            return new PagedResult<BusinessRow> { Items = items, Total = total, Page = page, PageSize = pageSize };
        }

        public async Task<Dictionary<string, int>> GetBusinessStatusCountsAsync()
        {
            var d = (await QueryAsync("SELECT Status, COUNT(*) AS C FROM Businesses GROUP BY Status", r => (S(r, "Status"), I(r, "C"))))
                .ToDictionary(x => x.Item1, x => x.Item2, StringComparer.OrdinalIgnoreCase);
            d[""] = d.Values.Sum();
            return d;
        }

        public async Task<BusinessDetailVm?> GetBusinessDetailAsync(int businessId, BusinessRepository businessRepository)
        {
            await LoadSchemaAsync();
            var business = await businessRepository.GetBusinessByIdAsync(businessId);
            if (business == null) return null;
            var row = (await QueryAsync($"{BusinessSelect} WHERE b.BusinessId = @Id", MapBusiness, ("@Id", businessId))).First();

            var vm = new BusinessDetailVm
            {
                Business = business,
                Row = row,
                Images = (await businessRepository.GetImagesForBusinessAsync(businessId)).Select(i => i.ImageUrl).ToList(),
                Services = await businessRepository.GetServicesForBusinessAsync(businessId),
            };
            if (business.ApprovedBy.HasValue)
                vm.ApprovedByName = (await QueryAsync("SELECT FullName FROM Users WHERE UserId = @Id", r => S(r, "FullName"), ("@Id", business.ApprovedBy.Value))).FirstOrDefault();

            if (Has("BusinessProducts"))
                vm.Products = await QueryAsync("SELECT * FROM BusinessProducts WHERE BusinessId = @Id ORDER BY CreatedAt DESC", r => new BusinessProduct
                {
                    ProductId = I(r, "ProductId"), BusinessId = I(r, "BusinessId"), ProductName = S(r, "ProductName"),
                    Description = SN(r, "Description"), Price = DN(r, "Price"), ImageUrl = SN(r, "ImageUrl"),
                    IsActive = B(r, "IsActive"), CreatedAt = T(r, "CreatedAt"), UpdatedAt = T(r, "UpdatedAt"),
                }, ("@Id", businessId));
            if (Has("BusinessViews"))
            {
                vm.ViewsTotal = row.ViewCount;
                vm.Views30 = (int)await CountAsync("SELECT COUNT(*) FROM BusinessViews WHERE BusinessId = @Id AND ViewedAt >= NOW() - INTERVAL 30 DAY", ("@Id", businessId));
            }
            if (Has("SavedBusinesses"))
                vm.Saves = (int)await CountAsync("SELECT COUNT(*) FROM SavedBusinesses WHERE BusinessId = @Id", ("@Id", businessId));
            if (Has("BusinessReviews"))
                vm.Reviews = await QueryAsync($"{ReviewSelect} WHERE rv.BusinessId = @Id ORDER BY rv.CreatedAt DESC", MapReview, ("@Id", businessId));
            if (Has("BusinessInquiries"))
                vm.Inquiries = await QueryAsync($"{InquirySelect} WHERE iq.BusinessId = @Id ORDER BY iq.CreatedAt DESC LIMIT 200", MapInquiry, ("@Id", businessId));
            if (Has("BusinessFollowers"))
                vm.Followers = await QueryAsync($"{UserSelect} WHERE u.UserId IN (SELECT UserId FROM BusinessFollowers WHERE BusinessId = @Id) ORDER BY u.FullName", MapUser, ("@Id", businessId));
            vm.Responses = await QueryAsync($"{ResponseSelect} WHERE dr.BusinessId = @Id ORDER BY dr.CreatedAt DESC LIMIT 200", MapResponse, ("@Id", businessId));
            vm.Subscriptions = await QueryAsync($"{SubscriptionSelect} WHERE s.BusinessId = @Id ORDER BY s.StartDate DESC", MapSubscription, ("@Id", businessId));
            vm.Payments = await QueryAsync($"{PaymentSelect} WHERE py.BusinessId = @Id ORDER BY py.CreatedAt DESC", MapPayment, ("@Id", businessId));
            return vm;
        }

        // ── demands / requirements ──────────────────────────────────────────────

        public async Task<PagedResult<DemandCard>> GetDemandsAsync(string? q, string? status, int? categoryId, string sort, int page, int pageSize)
        {
            await LoadSchemaAsync();
            var where = new List<string>();
            var ps = new List<(string, object?)>();
            if (!string.IsNullOrWhiteSpace(q))
            {
                where.Add("(d.Title LIKE @Q OR d.Description LIKE @Q OR d.City LIKE @Q OR u.FullName LIKE @Q)");
                ps.Add(("@Q", Like(q)));
            }
            if (!string.IsNullOrWhiteSpace(status)) { where.Add("d.Status = @Status"); ps.Add(("@Status", status)); }
            if (categoryId.HasValue) { where.Add("d.CategoryId = @Cat"); ps.Add(("@Cat", categoryId.Value)); }
            var w = where.Count > 0 ? " WHERE " + string.Join(" AND ", where) : "";
            var order = sort switch
            {
                "responses" => "x.ResponseCount DESC, x.CreatedAt DESC",
                "budget" => "x.Budget IS NULL, x.Budget DESC",
                "popular" => "(x.LikeCount + x.CommentCount) DESC, x.CreatedAt DESC",
                "oldest" => "x.CreatedAt ASC",
                _ => "x.CreatedAt DESC",
            };
            var total = (int)await CountAsync($"SELECT COUNT(*) FROM Demands d LEFT JOIN Users u ON u.UserId = d.UserId{w}", ps.ToArray());
            var items = await QueryAsync($"SELECT * FROM ({DemandSelect}{w}) x ORDER BY {order} LIMIT {pageSize} OFFSET {(page - 1) * pageSize}", MapDemand, ps.ToArray());
            return new PagedResult<DemandCard> { Items = items, Total = total, Page = page, PageSize = pageSize };
        }

        public async Task<Dictionary<string, int>> GetDemandStatusCountsAsync()
        {
            var d = (await QueryAsync("SELECT Status, COUNT(*) AS C FROM Demands GROUP BY Status", r => (S(r, "Status"), I(r, "C"))))
                .ToDictionary(x => x.Item1, x => x.Item2, StringComparer.OrdinalIgnoreCase);
            d[""] = d.Values.Sum();
            return d;
        }

        public async Task<DemandDetailVm?> GetDemandDetailAsync(int demandId)
        {
            await LoadSchemaAsync();
            var card = (await QueryAsync($"{DemandSelect} WHERE d.DemandId = @Id", MapDemand, ("@Id", demandId))).FirstOrDefault();
            if (card == null) return null;
            var vm = new DemandDetailVm { Demand = card };
            await QueryAsync(@"SELECT d.Address, d.Country, d.Pincode, d.UpdatedAt, u.PhoneNumber, u.Email
                               FROM Demands d LEFT JOIN Users u ON u.UserId = d.UserId WHERE d.DemandId = @Id", r =>
            {
                vm.Address = S(r, "Address"); vm.Country = S(r, "Country"); vm.Pincode = SN(r, "Pincode"); vm.UpdatedAt = T(r, "UpdatedAt");
                vm.CustomerPhone = S(r, "PhoneNumber"); vm.CustomerEmail = S(r, "Email");
                return 0;
            }, ("@Id", demandId));

            if (Has("DemandImages"))
                vm.Images = await QueryAsync("SELECT ImageUrl FROM DemandImages WHERE DemandId = @Id ORDER BY DisplayOrder, DemandImageId", r => S(r, "ImageUrl"), ("@Id", demandId));
            vm.Responses = await QueryAsync($"{ResponseSelect} WHERE dr.DemandId = @Id ORDER BY dr.CreatedAt DESC", MapResponse, ("@Id", demandId));
            if (Has("DemandComments"))
                vm.Comments = await QueryAsync($"{CommentSelect} WHERE dc.DemandId = @Id AND dc.IsDeleted = 0 ORDER BY dc.CreatedAt ASC", MapComment, ("@Id", demandId));
            if (Has("DemandLikes"))
                vm.Likes = await QueryAsync($"{UserSelect} WHERE u.UserId IN (SELECT UserId FROM DemandLikes WHERE DemandId = @Id) ORDER BY u.FullName", MapUser, ("@Id", demandId));
            vm.ViewedBy = await QueryAsync($"{BusinessSelect} WHERE b.BusinessId IN (SELECT BusinessId FROM DemandViews WHERE DemandId = @Id) ORDER BY b.BusinessName", MapBusiness, ("@Id", demandId));
            return vm;
        }

        public Task<int> SetDemandStatusAsync(int demandId, string status) =>
            ExecAsync("UPDATE Demands SET Status = @S, UpdatedAt = NOW() WHERE DemandId = @Id", ("@S", status), ("@Id", demandId));

        public async Task<int> HideCommentAsync(int commentId)
        {
            await LoadSchemaAsync();
            if (!Has("DemandComments")) return 0;
            return await ExecAsync("UPDATE DemandComments SET IsDeleted = 1 WHERE CommentId = @Id", ("@Id", commentId));
        }

        // ── responses / reviews / inquiries ─────────────────────────────────────

        public async Task<PagedResult<ResponseRow>> GetResponsesAsync(string? q, string? status, int page, int pageSize)
        {
            var where = new List<string>();
            var ps = new List<(string, object?)>();
            if (!string.IsNullOrWhiteSpace(q))
            {
                where.Add("(d.Title LIKE @Q OR b.BusinessName LIKE @Q OR cu.FullName LIKE @Q OR dr.Message LIKE @Q)");
                ps.Add(("@Q", Like(q)));
            }
            if (!string.IsNullOrWhiteSpace(status)) { where.Add("dr.Status = @Status"); ps.Add(("@Status", status)); }
            var w = where.Count > 0 ? " WHERE " + string.Join(" AND ", where) : "";
            var total = (int)await CountAsync(@"SELECT COUNT(*) FROM DemandResponses dr LEFT JOIN Demands d ON d.DemandId = dr.DemandId
                LEFT JOIN Users cu ON cu.UserId = d.UserId LEFT JOIN Businesses b ON b.BusinessId = dr.BusinessId" + w, ps.ToArray());
            var items = await QueryAsync($"{ResponseSelect}{w} ORDER BY dr.CreatedAt DESC LIMIT {pageSize} OFFSET {(page - 1) * pageSize}", MapResponse, ps.ToArray());
            return new PagedResult<ResponseRow> { Items = items, Total = total, Page = page, PageSize = pageSize };
        }

        public async Task<Dictionary<string, int>> GetResponseStatusCountsAsync()
        {
            var d = (await QueryAsync("SELECT Status, COUNT(*) AS C FROM DemandResponses GROUP BY Status", r => (S(r, "Status"), I(r, "C"))))
                .ToDictionary(x => x.Item1, x => x.Item2, StringComparer.OrdinalIgnoreCase);
            d[""] = d.Values.Sum();
            return d;
        }

        public async Task<(PagedResult<ReviewRow> Page, Dictionary<int, int> Breakdown, bool Available)> GetReviewsAsync(string? q, int? rating, int page, int pageSize)
        {
            await LoadSchemaAsync();
            if (!Has("BusinessReviews")) return (new PagedResult<ReviewRow>(), new(), false);
            var where = new List<string>();
            var ps = new List<(string, object?)>();
            if (!string.IsNullOrWhiteSpace(q))
            {
                where.Add("(b.BusinessName LIKE @Q OR u.FullName LIKE @Q OR rv.Comment LIKE @Q)");
                ps.Add(("@Q", Like(q)));
            }
            if (rating.HasValue) { where.Add("rv.Rating = @R"); ps.Add(("@R", rating.Value)); }
            var w = where.Count > 0 ? " WHERE " + string.Join(" AND ", where) : "";
            var total = (int)await CountAsync(@"SELECT COUNT(*) FROM BusinessReviews rv LEFT JOIN Businesses b ON b.BusinessId = rv.BusinessId
                LEFT JOIN Users u ON u.UserId = rv.UserId" + w, ps.ToArray());
            var items = await QueryAsync($"{ReviewSelect}{w} ORDER BY rv.CreatedAt DESC LIMIT {pageSize} OFFSET {(page - 1) * pageSize}", MapReview, ps.ToArray());
            var breakdown = (await QueryAsync("SELECT Rating, COUNT(*) AS C FROM BusinessReviews GROUP BY Rating", r => (I(r, "Rating"), I(r, "C"))))
                .ToDictionary(x => x.Item1, x => x.Item2);
            return (new PagedResult<ReviewRow> { Items = items, Total = total, Page = page, PageSize = pageSize }, breakdown, true);
        }

        public async Task<int> DeleteReviewAsync(int reviewId)
        {
            await LoadSchemaAsync();
            if (!Has("BusinessReviews")) return 0;
            return await ExecAsync("DELETE FROM BusinessReviews WHERE ReviewId = @Id", ("@Id", reviewId));
        }

        public async Task<(PagedResult<InquiryRow> Page, Dictionary<string, int> Counts, bool Available)> GetInquiriesAsync(string? q, string? status, int page, int pageSize)
        {
            await LoadSchemaAsync();
            if (!Has("BusinessInquiries")) return (new PagedResult<InquiryRow>(), new(), false);
            var where = new List<string>();
            var ps = new List<(string, object?)>();
            if (!string.IsNullOrWhiteSpace(q))
            {
                where.Add("(b.BusinessName LIKE @Q OR u.FullName LIKE @Q OR iq.Message LIKE @Q)");
                ps.Add(("@Q", Like(q)));
            }
            if (!string.IsNullOrWhiteSpace(status)) { where.Add("iq.Status = @Status"); ps.Add(("@Status", status)); }
            var w = where.Count > 0 ? " WHERE " + string.Join(" AND ", where) : "";
            var total = (int)await CountAsync(@"SELECT COUNT(*) FROM BusinessInquiries iq LEFT JOIN Businesses b ON b.BusinessId = iq.BusinessId
                LEFT JOIN Users u ON u.UserId = iq.UserId" + w, ps.ToArray());
            var items = await QueryAsync($"{InquirySelect}{w} ORDER BY iq.CreatedAt DESC LIMIT {pageSize} OFFSET {(page - 1) * pageSize}", MapInquiry, ps.ToArray());
            var counts = (await QueryAsync("SELECT Status, COUNT(*) AS C FROM BusinessInquiries GROUP BY Status", r => (S(r, "Status"), I(r, "C"))))
                .ToDictionary(x => x.Item1, x => x.Item2, StringComparer.OrdinalIgnoreCase);
            counts[""] = counts.Values.Sum();
            return (new PagedResult<InquiryRow> { Items = items, Total = total, Page = page, PageSize = pageSize }, counts, true);
        }

        // ── payments ────────────────────────────────────────────────────────────

        public async Task<PaymentsVm> GetPaymentsAsync(string? q, string? status, int page, int pageSize)
        {
            var where = new List<string>();
            var ps = new List<(string, object?)>();
            if (!string.IsNullOrWhiteSpace(q))
            {
                where.Add("(b.BusinessName LIKE @Q OR py.OrderId LIKE @Q OR py.PaymentIdFromGateway LIKE @Q)");
                ps.Add(("@Q", Like(q)));
            }
            if (!string.IsNullOrWhiteSpace(status)) { where.Add("py.Status = @Status"); ps.Add(("@Status", status)); }
            var w = where.Count > 0 ? " WHERE " + string.Join(" AND ", where) : "";

            var vm = new PaymentsVm();
            var total = (int)await CountAsync("SELECT COUNT(*) FROM Payments py LEFT JOIN Businesses b ON b.BusinessId = py.BusinessId" + w, ps.ToArray());
            vm.Payments = new PagedResult<PaymentRow>
            {
                Items = await QueryAsync($"{PaymentSelect}{w} ORDER BY py.CreatedAt DESC LIMIT {pageSize} OFFSET {(page - 1) * pageSize}", MapPayment, ps.ToArray()),
                Total = total, Page = page, PageSize = pageSize,
            };
            await QueryAsync(@"SELECT
                    (SELECT COALESCE(SUM(Amount), 0) FROM Payments WHERE Status = 'Success') AS Total,
                    (SELECT COALESCE(SUM(Amount), 0) FROM Payments WHERE Status = 'Success' AND COALESCE(PaidAt, CreatedAt) >= DATE_FORMAT(CURDATE(), '%Y-%m-01')) AS Month,
                    (SELECT COUNT(*) FROM Payments WHERE Status = 'Success') AS Ok,
                    (SELECT COUNT(*) FROM Payments WHERE Status = 'Failed') AS Failed,
                    (SELECT COUNT(*) FROM Payments WHERE Status NOT IN ('Success', 'Failed')) AS Pending", r =>
            {
                vm.RevenueTotal = D(r, "Total"); vm.RevenueThisMonth = D(r, "Month");
                vm.SuccessCount = I(r, "Ok"); vm.FailedCount = I(r, "Failed"); vm.PendingCount = I(r, "Pending");
                return 0;
            });
            vm.RevenueByMonth = await GetRevenueByMonthAsync(12);
            vm.ActiveSubscriptions = await QueryAsync($"{SubscriptionSelect} WHERE s.Status = 'Active' ORDER BY p.Price DESC, s.EndDate ASC", MapSubscription);
            vm.PlanMix = vm.ActiveSubscriptions.GroupBy(s => s.PlanName).ToDictionary(g => g.Key, g => g.Count());
            return vm;
        }

        // ── categories ──────────────────────────────────────────────────────────

        public async Task<List<CategoryStat>> GetCategoriesAsync()
        {
            return await QueryAsync(@"
                SELECT c.CategoryId, c.CategoryName, c.Description, c.ImageUrl, c.IsActive,
                       (SELECT COUNT(*) FROM BusinessCategories bc WHERE bc.CategoryId = c.CategoryId) AS BizCount,
                       (SELECT COUNT(*) FROM BusinessCategories bc INNER JOIN Businesses b ON b.BusinessId = bc.BusinessId
                         WHERE bc.CategoryId = c.CategoryId AND b.Status = 'Approved') AS ApprovedCount,
                       (SELECT COUNT(*) FROM Demands d WHERE d.CategoryId = c.CategoryId) AS DemandCount,
                       (SELECT COUNT(*) FROM Demands d WHERE d.CategoryId = c.CategoryId AND d.Status = 'Open') AS OpenCount
                FROM Categories c ORDER BY c.CategoryName", r => new CategoryStat
            {
                CategoryId = I(r, "CategoryId"), Name = S(r, "CategoryName"), Description = SN(r, "Description"), ImageUrl = SN(r, "ImageUrl"),
                IsActive = B(r, "IsActive"), BusinessCount = I(r, "BizCount"), ApprovedCount = I(r, "ApprovedCount"),
                DemandCount = I(r, "DemandCount"), OpenDemandCount = I(r, "OpenCount"),
            });
        }

        public Task<List<Option>> GetCategoryOptionsAsync() =>
            QueryAsync("SELECT CategoryId, CategoryName FROM Categories ORDER BY CategoryName",
                r => new Option { Id = I(r, "CategoryId"), Name = S(r, "CategoryName") });

        // ── global search ───────────────────────────────────────────────────────

        public async Task<SearchVm> SearchAsync(string q)
        {
            await LoadSchemaAsync();
            var vm = new SearchVm { Query = q };
            if (string.IsNullOrWhiteSpace(q)) return vm;
            var like = Like(q);
            var idMatch = int.TryParse(q.Trim().TrimStart('#'), out var id) ? id : -1;
            vm.Users = await QueryAsync($"{UserSelect} WHERE u.UserId = @Id OR u.FullName LIKE @Q OR u.Email LIKE @Q OR u.PhoneNumber LIKE @Q ORDER BY u.CreatedAt DESC LIMIT 12",
                MapUser, ("@Q", like), ("@Id", idMatch));
            vm.Businesses = await QueryAsync($"{BusinessSelect} WHERE b.BusinessId = @Id OR b.BusinessName LIKE @Q OR b.City LIKE @Q OR b.PhoneNumber LIKE @Q OR b.Email LIKE @Q ORDER BY b.CreatedAt DESC LIMIT 12",
                MapBusiness, ("@Q", like), ("@Id", idMatch));
            vm.Demands = await QueryAsync($"{DemandSelect} WHERE d.DemandId = @Id OR d.Title LIKE @Q OR d.Description LIKE @Q OR d.City LIKE @Q ORDER BY d.CreatedAt DESC LIMIT 12",
                MapDemand, ("@Q", like), ("@Id", idMatch));
            return vm;
        }

        public async Task<Dictionary<int, (int Active, int Total)>> GetActiveSubscriberCountsAsync() =>
            (await QueryAsync(@"SELECT PlanId, SUM(Status = 'Active') AS ActiveCount, COUNT(*) AS TotalCount
                                FROM BusinessSubscriptions GROUP BY PlanId",
                r => (I(r, "PlanId"), I(r, "ActiveCount"), I(r, "TotalCount"))))
            .ToDictionary(x => x.Item1, x => (x.Item2, x.Item3));

        public async Task<int> PendingBusinessCountAsync() =>
            (int)await CountAsync("SELECT COUNT(*) FROM Businesses WHERE Status = 'Pending'");
    }
}
