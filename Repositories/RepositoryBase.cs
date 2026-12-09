using MySql.Data.MySqlClient;

namespace Connect_Guru.Repositories
{
    /// <summary>Shared connection + small reader helpers for the newer repositories.</summary>
    public abstract class RepositoryBase
    {
        private readonly string _connectionString;

        protected RepositoryBase(IConfiguration configuration)
        {
            _connectionString = configuration.GetConnectionString("DefaultConnection")
                ?? throw new InvalidOperationException("Connection string 'DefaultConnection' is not configured.");
        }

        protected MySqlConnection CreateConnection() => new MySqlConnection(_connectionString);

        protected async Task<MySqlConnection> OpenAsync()
        {
            var conn = CreateConnection();
            await conn.OpenAsync();
            return conn;
        }

        protected static string? GetStringOrNull(MySqlDataReader r, string col)
            => r.IsDBNull(r.GetOrdinal(col)) ? null : r.GetString(col);

        protected static decimal? GetDecimalOrNull(MySqlDataReader r, string col)
            => r.IsDBNull(r.GetOrdinal(col)) ? null : r.GetDecimal(col);

        protected static DateTime? GetDateTimeOrNull(MySqlDataReader r, string col)
            => r.IsDBNull(r.GetOrdinal(col)) ? null : r.GetDateTime(col);

        protected static int? GetInt32OrNull(MySqlDataReader r, string col)
            => r.IsDBNull(r.GetOrdinal(col)) ? null : r.GetInt32(col);

        /// <summary>Builds "@p0,@p1,..." and adds the parameters to the command. Returns "NULL" for an empty list.</summary>
        protected static string AddInParameters(MySqlCommand cmd, IEnumerable<int> ids, string prefix = "p")
        {
            var list = ids.Distinct().ToList();
            if (list.Count == 0) return "NULL";
            var names = new List<string>();
            for (int i = 0; i < list.Count; i++)
            {
                var name = $"@{prefix}{i}";
                names.Add(name);
                cmd.Parameters.AddWithValue(name, list[i]);
            }
            return string.Join(",", names);
        }
    }
}
