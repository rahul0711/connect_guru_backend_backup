using System.Globalization;
using Connect_Guru.Models.Loyalty;
using Microsoft.Extensions.Caching.Memory;
using static Connect_Guru.Services.Loyalty.LoyaltyDb;

namespace Connect_Guru.Services.Loyalty
{
    /// <summary>Reads / updates the LoyaltySettings table. Values are cached for 60 seconds.</summary>
    public class LoyaltySettingsService
    {
        private const string CacheKey = "loyalty-config";
        private readonly LoyaltyDb _db;
        private readonly IMemoryCache _cache;

        /// <summary>Allowed keys with their validation rules (min, max). Unknown keys cannot be written.</summary>
        public static readonly Dictionary<string, (decimal Min, decimal Max, bool Integer)> Rules = new()
        {
            ["PointLockHours"]                   = (0, 720, true),
            ["MerchantActionWindowHours"]        = (1, 720, true),
            ["AutoApproveAfterHours"]            = (1, 720, true),
            ["PointExpiryMonths"]                = (1, 60, true),
            ["ExpiryReminderDays"]               = (0, 90, true),
            ["PointValueInRupees"]               = (0, 1000, false),
            ["MinBillAmount"]                    = (0, 10_000_000, false),
            ["MaxClaimsPerUserPerMerchantPerDay"] = (1, 1000, true),
            ["DefaultMerchantAmountLimit"]       = (0, 100_000_000, false),
            ["DefaultSettlementCycleDays"]       = (1, 365, true),
            ["ScratchCardEnabled"]               = (0, 1, true),
        };

        public LoyaltySettingsService(LoyaltyDb db, IMemoryCache cache)
        {
            _db = db;
            _cache = cache;
        }

        public async Task<LoyaltyConfig> GetAsync()
        {
            if (_cache.TryGetValue(CacheKey, out LoyaltyConfig? cached) && cached != null) return cached;
            var map = (await GetAllAsync()).ToDictionary(s => s.SettingKey, s => s.SettingValue, StringComparer.OrdinalIgnoreCase);

            int Int(string k, int d) => map.TryGetValue(k, out var v) && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var x) ? x : d;
            decimal Dec(string k, decimal d) => map.TryGetValue(k, out var v) && decimal.TryParse(v, NumberStyles.Number, CultureInfo.InvariantCulture, out var x) ? x : d;

            var cfg = new LoyaltyConfig
            {
                PointLockHours = Int("PointLockHours", 48),
                MerchantActionWindowHours = Int("MerchantActionWindowHours", 48),
                AutoApproveAfterHours = Int("AutoApproveAfterHours", 48),
                PointExpiryMonths = Math.Max(1, Int("PointExpiryMonths", 3)),
                ExpiryReminderDays = Int("ExpiryReminderDays", 7),
                PointValueInRupees = Dec("PointValueInRupees", 0.10m),
                MinBillAmount = Dec("MinBillAmount", 1m),
                MaxClaimsPerUserPerMerchantPerDay = Math.Max(1, Int("MaxClaimsPerUserPerMerchantPerDay", 3)),
                DefaultMerchantAmountLimit = Dec("DefaultMerchantAmountLimit", 2000m),
                DefaultSettlementCycleDays = Math.Max(1, Int("DefaultSettlementCycleDays", 7)),
                ScratchCardEnabled = Int("ScratchCardEnabled", 1) == 1,
            };
            _cache.Set(CacheKey, cfg, TimeSpan.FromSeconds(60));
            return cfg;
        }

        public async Task<List<LoyaltySetting>> GetAllAsync()
        {
            await using var conn = await _db.OpenAsync();
            return await ListAsync(conn, null, "SELECT SettingKey, SettingValue, Description, UpdatedAt FROM LoyaltySettings ORDER BY SettingKey",
                r => new LoyaltySetting { SettingKey = S(r, "SettingKey"), SettingValue = S(r, "SettingValue"), Description = SN(r, "Description"), UpdatedAt = T(r, "UpdatedAt") });
        }

        /// <summary>Validates and saves the given values; returns the keys that changed (old → new) for the audit log.</summary>
        public async Task<Dictionary<string, (string Old, string New)>> UpdateAsync(IDictionary<string, string> values, int adminUserId)
        {
            var current = (await GetAllAsync()).ToDictionary(s => s.SettingKey, s => s.SettingValue, StringComparer.OrdinalIgnoreCase);
            var changes = new Dictionary<string, (string, string)>();
            foreach (var (key, raw) in values)
            {
                if (!Rules.TryGetValue(key, out var rule)) throw LoyaltyException.BadRequest($"Unknown setting '{key}'.");
                var text = (raw ?? "").Trim();
                if (!decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var value))
                    throw LoyaltyException.BadRequest($"{key} must be a number.");
                if (rule.Integer && value != Math.Floor(value)) throw LoyaltyException.BadRequest($"{key} must be a whole number.");
                if (value < rule.Min || value > rule.Max) throw LoyaltyException.BadRequest($"{key} must be between {rule.Min} and {rule.Max}.");
                var normalized = rule.Integer ? ((long)value).ToString(CultureInfo.InvariantCulture) : value.ToString("0.####", CultureInfo.InvariantCulture);
                if (current.TryGetValue(key, out var old) && old == normalized) continue;
                changes[key] = (old ?? "", normalized);
            }
            if (changes.Count == 0) return changes;

            await _db.InTransactionAsync(async (conn, tx) =>
            {
                foreach (var (key, (_, val)) in changes)
                    await ExecAsync(conn, tx, @"INSERT INTO LoyaltySettings (SettingKey, SettingValue, UpdatedBy) VALUES (@K, @V, @U)
                                               ON DUPLICATE KEY UPDATE SettingValue = @V, UpdatedBy = @U",
                        ("@K", key), ("@V", val), ("@U", adminUserId));
            });
            _cache.Remove(CacheKey);
            return changes;
        }
    }
}
