using Connect_Guru.Models;
using MySql.Data.MySqlClient;

namespace Connect_Guru.Repositories
{
    public class SubscriptionRepository
    {
        private readonly string _connectionString;

        public SubscriptionRepository(IConfiguration configuration)
        {
            _connectionString = configuration.GetConnectionString("DefaultConnection")
                ?? throw new InvalidOperationException("Connection string 'DefaultConnection' is not configured.");
        }

        private MySqlConnection CreateConnection() => new MySqlConnection(_connectionString);

        private static BusinessSubscription MapSubscription(MySqlDataReader reader)
        {
            return new BusinessSubscription
            {
                SubscriptionId = reader.GetInt32("SubscriptionId"),
                BusinessId     = reader.GetInt32("BusinessId"),
                PlanId         = reader.GetInt32("PlanId"),
                StartDate      = reader.GetDateTime("StartDate"),
                EndDate        = reader.GetDateTime("EndDate"),
                Status         = reader.GetString("Status"),
                CreatedAt      = reader.GetDateTime("CreatedAt"),
                UpdatedAt      = reader.GetDateTime("UpdatedAt"),
            };
        }

        public async Task<BusinessSubscription?> GetActiveSubscriptionByBusinessIdAsync(int businessId)
        {
            const string sql = "SELECT * FROM BusinessSubscriptions WHERE BusinessId = @BusinessId AND Status = 'Active' ORDER BY CreatedAt DESC LIMIT 1";
            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("@BusinessId", businessId);

            await using var reader = (MySqlDataReader)await cmd.ExecuteReaderAsync();
            if (await reader.ReadAsync())
                return MapSubscription(reader);

            return null;
        }

        public async Task<BusinessSubscription?> GetSubscriptionByIdAsync(int subscriptionId)
        {
            const string sql = "SELECT * FROM BusinessSubscriptions WHERE SubscriptionId = @SubscriptionId LIMIT 1";
            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("@SubscriptionId", subscriptionId);

            await using var reader = (MySqlDataReader)await cmd.ExecuteReaderAsync();
            if (await reader.ReadAsync())
                return MapSubscription(reader);

            return null;
        }

        public async Task<List<BusinessSubscription>> GetSubscriptionsByBusinessIdAsync(int businessId)
        {
            const string sql = "SELECT * FROM BusinessSubscriptions WHERE BusinessId = @BusinessId ORDER BY CreatedAt DESC";
            var subs = new List<BusinessSubscription>();

            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("@BusinessId", businessId);

            await using var reader = (MySqlDataReader)await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
                subs.Add(MapSubscription(reader));

            return subs;
        }

        public async Task<List<BusinessSubscription>> GetAllSubscriptionsAsync()
        {
            const string sql = "SELECT * FROM BusinessSubscriptions ORDER BY CreatedAt DESC";
            var subs = new List<BusinessSubscription>();

            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);

            await using var reader = (MySqlDataReader)await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
                subs.Add(MapSubscription(reader));

            return subs;
        }

        /// <summary>
        /// Free-plan path: no payment needed, the subscription is Active immediately. Any other subscription
        /// currently Active for the same business is superseded (marked Cancelled) in the same transaction --
        /// this is what makes switching plans (e.g. Pro -> Free) safe without ever having two Active rows at once.
        /// </summary>
        public async Task<int> CreateActiveSubscriptionAsync(BusinessSubscription subscription)
        {
            const string supersedeSql = @"
                UPDATE BusinessSubscriptions SET
                    Status    = 'Cancelled',
                    UpdatedAt = NOW()
                WHERE BusinessId = @BusinessId AND Status = 'Active'";

            const string insertSql = @"
                INSERT INTO BusinessSubscriptions (BusinessId, PlanId, StartDate, EndDate, Status, CreatedAt, UpdatedAt)
                VALUES (@BusinessId, @PlanId, @StartDate, @EndDate, @Status, NOW(), NOW());
                SELECT LAST_INSERT_ID();";

            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await using var transaction = await conn.BeginTransactionAsync();

            try
            {
                await using (var cmd = new MySqlCommand(supersedeSql, conn, (MySqlTransaction)transaction))
                {
                    cmd.Parameters.AddWithValue("@BusinessId", subscription.BusinessId);
                    await cmd.ExecuteNonQueryAsync();
                }

                int subscriptionId;
                await using (var cmd = new MySqlCommand(insertSql, conn, (MySqlTransaction)transaction))
                {
                    cmd.Parameters.AddWithValue("@BusinessId", subscription.BusinessId);
                    cmd.Parameters.AddWithValue("@PlanId",     subscription.PlanId);
                    cmd.Parameters.AddWithValue("@StartDate",  subscription.StartDate);
                    cmd.Parameters.AddWithValue("@EndDate",    subscription.EndDate);
                    cmd.Parameters.AddWithValue("@Status",     subscription.Status);
                    subscriptionId = Convert.ToInt32(await cmd.ExecuteScalarAsync());
                }

                await transaction.CommitAsync();
                return subscriptionId;
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }

        /// <summary>
        /// Paid-plan path: inserts a Pending subscription and its Pending payment together in one transaction.
        /// The Razorpay order must already exist -- its OrderId is carried in `payment.OrderId`.
        /// </summary>
        public async Task<(int SubscriptionId, int PaymentId)> CreatePendingSubscriptionWithPaymentAsync(
            BusinessSubscription subscription, Payment payment)
        {
            const string subSql = @"
                INSERT INTO BusinessSubscriptions (BusinessId, PlanId, StartDate, EndDate, Status, CreatedAt, UpdatedAt)
                VALUES (@BusinessId, @PlanId, @StartDate, @EndDate, @Status, NOW(), NOW());
                SELECT LAST_INSERT_ID();";

            const string paySql = @"
                INSERT INTO Payments (BusinessId, SubscriptionId, Amount, Currency, PaymentGateway, OrderId, Status, CreatedAt)
                VALUES (@BusinessId, @SubscriptionId, @Amount, @Currency, @PaymentGateway, @OrderId, @Status, NOW());
                SELECT LAST_INSERT_ID();";

            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await using var transaction = await conn.BeginTransactionAsync();

            try
            {
                int subscriptionId;
                await using (var cmd = new MySqlCommand(subSql, conn, (MySqlTransaction)transaction))
                {
                    cmd.Parameters.AddWithValue("@BusinessId", subscription.BusinessId);
                    cmd.Parameters.AddWithValue("@PlanId",     subscription.PlanId);
                    cmd.Parameters.AddWithValue("@StartDate",  subscription.StartDate);
                    cmd.Parameters.AddWithValue("@EndDate",    subscription.EndDate);
                    cmd.Parameters.AddWithValue("@Status",     subscription.Status);
                    subscriptionId = Convert.ToInt32(await cmd.ExecuteScalarAsync());
                }

                int paymentId;
                await using (var cmd = new MySqlCommand(paySql, conn, (MySqlTransaction)transaction))
                {
                    cmd.Parameters.AddWithValue("@BusinessId",     payment.BusinessId);
                    cmd.Parameters.AddWithValue("@SubscriptionId", subscriptionId);
                    cmd.Parameters.AddWithValue("@Amount",         payment.Amount);
                    cmd.Parameters.AddWithValue("@Currency",       payment.Currency);
                    cmd.Parameters.AddWithValue("@PaymentGateway", payment.PaymentGateway);
                    cmd.Parameters.AddWithValue("@OrderId",        (object?)payment.OrderId ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("@Status",         payment.Status);
                    paymentId = Convert.ToInt32(await cmd.ExecuteScalarAsync());
                }

                await transaction.CommitAsync();
                return (subscriptionId, paymentId);
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }
    }
}
