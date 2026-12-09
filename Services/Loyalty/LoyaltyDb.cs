using MySql.Data.MySqlClient;

namespace Connect_Guru.Services.Loyalty
{
    /// <summary>A business-rule failure that should reach the caller as a clean HTTP status + message.</summary>
    public class LoyaltyException : Exception
    {
        public int StatusCode { get; }
        public LoyaltyException(int statusCode, string message) : base(message) { StatusCode = statusCode; }

        public static LoyaltyException BadRequest(string m) => new(400, m);
        public static LoyaltyException Forbidden(string m) => new(403, m);
        public static LoyaltyException NotFound(string m) => new(404, m);
        public static LoyaltyException Conflict(string m) => new(409, m);
        public static LoyaltyException TooMany(string m) => new(429, m);
    }

    /// <summary>
    /// Connection + transaction plumbing for the loyalty services. Every money/points change runs inside
    /// <see cref="InTransactionAsync{T}"/> (REPEATABLE READ + row locks), retried on deadlock.
    ///
    /// Lock order used everywhere (prevents deadlocks):
    ///   MerchantLoyaltyAccounts → RewardTransactions → Wallets → PointBatches → RewardItems → RewardVoucherCodes
    /// </summary>
    public class LoyaltyDb
    {
        private readonly string _connectionString;

        public LoyaltyDb(IConfiguration configuration)
        {
            _connectionString = configuration.GetConnectionString("DefaultConnection")
                ?? throw new InvalidOperationException("Connection string 'DefaultConnection' is not configured.");
        }

        public async Task<MySqlConnection> OpenAsync()
        {
            var conn = new MySqlConnection(_connectionString);
            await conn.OpenAsync();
            return conn;
        }

        public async Task<T> InTransactionAsync<T>(Func<MySqlConnection, MySqlTransaction, Task<T>> work)
        {
            for (var attempt = 1; ; attempt++)
            {
                await using var conn = await OpenAsync();
                await using var tx = await conn.BeginTransactionAsync();
                try
                {
                    var result = await work(conn, tx);
                    await tx.CommitAsync();
                    return result;
                }
                catch (MySqlException ex) when ((ex.Number == 1213 || ex.Number == 1205) && attempt < 3)
                {
                    // 1213 deadlock / 1205 lock wait timeout: roll back and retry the whole unit of work
                    try { await tx.RollbackAsync(); } catch { /* connection may be gone */ }
                    await Task.Delay(50 * attempt);
                }
                catch
                {
                    try { await tx.RollbackAsync(); } catch { /* ignore */ }
                    throw;
                }
            }
        }

        public Task InTransactionAsync(Func<MySqlConnection, MySqlTransaction, Task> work) =>
            InTransactionAsync<bool>(async (c, t) => { await work(c, t); return true; });

        // ── command helpers ────────────────────────────────────────────────────

        public static MySqlCommand Cmd(MySqlConnection conn, MySqlTransaction? tx, string sql, params (string, object?)[] ps)
        {
            var cmd = new MySqlCommand(sql, conn, tx);
            foreach (var (n, v) in ps) cmd.Parameters.AddWithValue(n, v ?? DBNull.Value);
            return cmd;
        }

        public static async Task<int> ExecAsync(MySqlConnection conn, MySqlTransaction? tx, string sql, params (string, object?)[] ps)
        {
            await using var cmd = Cmd(conn, tx, sql, ps);
            return await cmd.ExecuteNonQueryAsync();
        }

        public static async Task<long> InsertAsync(MySqlConnection conn, MySqlTransaction? tx, string sql, params (string, object?)[] ps)
        {
            await using var cmd = Cmd(conn, tx, sql, ps);
            await cmd.ExecuteNonQueryAsync();
            return cmd.LastInsertedId;
        }

        public static async Task<object?> ScalarAsync(MySqlConnection conn, MySqlTransaction? tx, string sql, params (string, object?)[] ps)
        {
            await using var cmd = Cmd(conn, tx, sql, ps);
            var o = await cmd.ExecuteScalarAsync();
            return o == DBNull.Value ? null : o;
        }

        public static async Task<List<T>> ListAsync<T>(MySqlConnection conn, MySqlTransaction? tx, string sql,
            Func<MySqlDataReader, T> map, params (string, object?)[] ps)
        {
            var list = new List<T>();
            await using var cmd = Cmd(conn, tx, sql, ps);
            await using var r = (MySqlDataReader)await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync()) list.Add(map(r));
            return list;
        }

        public static async Task<T?> FirstAsync<T>(MySqlConnection conn, MySqlTransaction? tx, string sql,
            Func<MySqlDataReader, T> map, params (string, object?)[] ps) where T : class
            => (await ListAsync(conn, tx, sql, map, ps)).FirstOrDefault();

        /// <summary>Database "now" (India time on this server) — all loyalty timestamps come from the DB clock.</summary>
        public static async Task<DateTime> NowAsync(MySqlConnection conn, MySqlTransaction? tx) =>
            Convert.ToDateTime(await ScalarAsync(conn, tx, "SELECT NOW()"));

        // ── reader helpers ─────────────────────────────────────────────────────

        public static bool IsNull(MySqlDataReader r, string c) => r.IsDBNull(r.GetOrdinal(c));
        public static string S(MySqlDataReader r, string c) => IsNull(r, c) ? "" : Convert.ToString(r[c]) ?? "";
        public static string? SN(MySqlDataReader r, string c) => IsNull(r, c) ? null : Convert.ToString(r[c]);
        public static int I(MySqlDataReader r, string c) => IsNull(r, c) ? 0 : Convert.ToInt32(r[c]);
        public static int? IN(MySqlDataReader r, string c) => IsNull(r, c) ? null : Convert.ToInt32(r[c]);
        public static long L(MySqlDataReader r, string c) => IsNull(r, c) ? 0 : Convert.ToInt64(r[c]);
        public static long? LN(MySqlDataReader r, string c) => IsNull(r, c) ? null : Convert.ToInt64(r[c]);
        public static decimal D(MySqlDataReader r, string c) => IsNull(r, c) ? 0 : Convert.ToDecimal(r[c]);
        public static decimal? DN(MySqlDataReader r, string c) => IsNull(r, c) ? null : Convert.ToDecimal(r[c]);
        public static DateTime T(MySqlDataReader r, string c) => IsNull(r, c) ? DateTime.MinValue : Convert.ToDateTime(r[c]);
        public static DateTime? TN(MySqlDataReader r, string c) => IsNull(r, c) ? null : Convert.ToDateTime(r[c]);
        public static bool B(MySqlDataReader r, string c) => !IsNull(r, c) && Convert.ToBoolean(r[c]);

        public static bool HasColumn(MySqlDataReader r, string c)
        {
            for (var i = 0; i < r.FieldCount; i++) if (string.Equals(r.GetName(i), c, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        /// <summary>Escapes a LIKE pattern and wraps it in %…%.</summary>
        public static string Like(string? q) =>
            "%" + (q ?? "").Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";

        /// <summary>Short human reference, e.g. CG-261204-7K3P9Q (unique keys protect against the rare clash).</summary>
        public static string NewRef(string prefix, DateTime now)
        {
            const string alphabet = "23456789ABCDEFGHJKLMNPQRSTUVWXYZ";
            var bytes = System.Security.Cryptography.RandomNumberGenerator.GetBytes(6);
            var chars = bytes.Select(b => alphabet[b % alphabet.Length]).ToArray();
            return $"{prefix}-{now:yyMMdd}-{new string(chars)}";
        }

        /// <summary>Notification.ReferenceId is INT — loyalty ids are BIGINT but stay far below int.MaxValue in practice.</summary>
        public static int? RefId(long id) => id is > 0 and <= int.MaxValue ? (int)id : null;
    }
}
