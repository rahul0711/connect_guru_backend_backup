using Connect_Guru.Models;
using MySql.Data.MySqlClient;

namespace Connect_Guru.Repositories
{
    public class PaymentRepository
    {
        private readonly string _connectionString;

        public PaymentRepository(IConfiguration configuration)
        {
            _connectionString = configuration.GetConnectionString("DefaultConnection")
                ?? throw new InvalidOperationException("Connection string 'DefaultConnection' is not configured.");
        }

        private MySqlConnection CreateConnection() => new MySqlConnection(_connectionString);

        private static Payment MapPayment(MySqlDataReader reader)
        {
            return new Payment
            {
                PaymentId            = reader.GetInt32("PaymentId"),
                BusinessId           = reader.GetInt32("BusinessId"),
                SubscriptionId       = reader.GetInt32("SubscriptionId"),
                Amount               = reader.GetDecimal("Amount"),
                Currency             = reader.GetString("Currency"),
                PaymentGateway       = reader.GetString("PaymentGateway"),
                OrderId              = reader.IsDBNull(reader.GetOrdinal("OrderId"))              ? null : reader.GetString("OrderId"),
                PaymentIdFromGateway = reader.IsDBNull(reader.GetOrdinal("PaymentIdFromGateway"))  ? null : reader.GetString("PaymentIdFromGateway"),
                Signature            = reader.IsDBNull(reader.GetOrdinal("Signature"))             ? null : reader.GetString("Signature"),
                Status               = reader.GetString("Status"),
                PaidAt               = reader.IsDBNull(reader.GetOrdinal("PaidAt"))                ? null : reader.GetDateTime("PaidAt"),
                CreatedAt            = reader.GetDateTime("CreatedAt"),
            };
        }

        /// <summary>Used during verification to find the pending payment by the Razorpay OrderId the client reports.</summary>
        public async Task<Payment?> GetPaymentByOrderIdAsync(string orderId)
        {
            const string sql = "SELECT * FROM Payments WHERE OrderId = @OrderId LIMIT 1";
            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("@OrderId", orderId);

            await using var reader = (MySqlDataReader)await cmd.ExecuteReaderAsync();
            if (await reader.ReadAsync())
                return MapPayment(reader);

            return null;
        }

        public async Task<Payment?> GetPaymentByIdAsync(int paymentId)
        {
            const string sql = "SELECT * FROM Payments WHERE PaymentId = @PaymentId LIMIT 1";
            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("@PaymentId", paymentId);

            await using var reader = (MySqlDataReader)await cmd.ExecuteReaderAsync();
            if (await reader.ReadAsync())
                return MapPayment(reader);

            return null;
        }

        public async Task<List<Payment>> GetPaymentsByBusinessIdAsync(int businessId)
        {
            const string sql = "SELECT * FROM Payments WHERE BusinessId = @BusinessId ORDER BY CreatedAt DESC";
            var payments = new List<Payment>();

            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("@BusinessId", businessId);

            await using var reader = (MySqlDataReader)await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
                payments.Add(MapPayment(reader));

            return payments;
        }

        public async Task<List<Payment>> GetAllPaymentsAsync()
        {
            const string sql = "SELECT * FROM Payments ORDER BY CreatedAt DESC";
            var payments = new List<Payment>();

            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);

            await using var reader = (MySqlDataReader)await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
                payments.Add(MapPayment(reader));

            return payments;
        }

        /// <summary>
        /// Marks the Payment Success and the linked Subscription Active in a single transaction, so a signature
        /// that verified correctly can never result in a payment marked Success with its subscription left Pending (or vice versa).
        /// Any other subscription currently Active for the same business (e.g. the Free plan being upgraded from)
        /// is superseded (marked Cancelled) in the same transaction, so the business never ends up with two Active rows.
        /// </summary>
        public async Task MarkPaymentSuccessAndActivateSubscriptionAsync(
            int paymentId, string paymentIdFromGateway, string signature, DateTime paidAt,
            int subscriptionId, int businessId, DateTime subStartDate, DateTime subEndDate)
        {
            const string paySql = @"
                UPDATE Payments SET
                    PaymentIdFromGateway = @PaymentIdFromGateway,
                    Signature            = @Signature,
                    Status               = 'Success',
                    PaidAt               = @PaidAt
                WHERE PaymentId = @PaymentId";

            const string supersedeSql = @"
                UPDATE BusinessSubscriptions SET
                    Status    = 'Cancelled',
                    UpdatedAt = NOW()
                WHERE BusinessId = @BusinessId AND Status = 'Active' AND SubscriptionId != @SubscriptionId";

            const string subSql = @"
                UPDATE BusinessSubscriptions SET
                    Status    = 'Active',
                    StartDate = @StartDate,
                    EndDate   = @EndDate,
                    UpdatedAt = NOW()
                WHERE SubscriptionId = @SubscriptionId";

            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await using var transaction = await conn.BeginTransactionAsync();

            try
            {
                await using (var cmd = new MySqlCommand(paySql, conn, (MySqlTransaction)transaction))
                {
                    cmd.Parameters.AddWithValue("@PaymentIdFromGateway", paymentIdFromGateway);
                    cmd.Parameters.AddWithValue("@Signature",            signature);
                    cmd.Parameters.AddWithValue("@PaidAt",               paidAt);
                    cmd.Parameters.AddWithValue("@PaymentId",            paymentId);
                    await cmd.ExecuteNonQueryAsync();
                }

                await using (var cmd = new MySqlCommand(supersedeSql, conn, (MySqlTransaction)transaction))
                {
                    cmd.Parameters.AddWithValue("@BusinessId",     businessId);
                    cmd.Parameters.AddWithValue("@SubscriptionId", subscriptionId);
                    await cmd.ExecuteNonQueryAsync();
                }

                await using (var cmd = new MySqlCommand(subSql, conn, (MySqlTransaction)transaction))
                {
                    cmd.Parameters.AddWithValue("@StartDate",      subStartDate);
                    cmd.Parameters.AddWithValue("@EndDate",        subEndDate);
                    cmd.Parameters.AddWithValue("@SubscriptionId", subscriptionId);
                    await cmd.ExecuteNonQueryAsync();
                }

                await transaction.CommitAsync();
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }

        /// <summary>Records a failed verification attempt for audit -- the linked subscription is left untouched.</summary>
        public async Task<bool> MarkPaymentFailedAsync(int paymentId, string? paymentIdFromGateway, string? signature)
        {
            const string sql = @"
                UPDATE Payments SET
                    PaymentIdFromGateway = @PaymentIdFromGateway,
                    Signature            = @Signature,
                    Status               = 'Failed'
                WHERE PaymentId = @PaymentId";

            await using var conn = CreateConnection();
            await conn.OpenAsync();
            await using var cmd = new MySqlCommand(sql, conn);

            cmd.Parameters.AddWithValue("@PaymentIdFromGateway", (object?)paymentIdFromGateway ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@Signature",            (object?)signature ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@PaymentId",            paymentId);

            var rows = await cmd.ExecuteNonQueryAsync();
            return rows > 0;
        }
    }
}
