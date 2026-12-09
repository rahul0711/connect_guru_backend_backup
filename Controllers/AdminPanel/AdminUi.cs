using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.WebUtilities;

namespace Connect_Guru.Controllers.AdminPanel
{
    /// <summary>Cookie scheme name for the admin web dashboard.</summary>
    public static class AdminAuth
    {
        public const string Scheme = "AdminCookie";
    }

    /// <summary>Small formatting helpers used by the admin dashboard views.</summary>
    public static class AdminUi
    {
        private static readonly CultureInfo India = CultureInfo.GetCultureInfo("en-IN");
        private static TimeZoneInfo? _ist;

        private static TimeZoneInfo Ist => _ist ??= FindIst();

        private static TimeZoneInfo FindIst()
        {
            foreach (var id in new[] { "Asia/Kolkata", "India Standard Time" })
            {
                try { return TimeZoneInfo.FindSystemTimeZoneById(id); } catch { /* try next */ }
            }
            return TimeZoneInfo.CreateCustomTimeZone("IST", TimeSpan.FromMinutes(330), "IST", "IST");
        }

        /// <summary>Current India time (the database stores India-local timestamps).</summary>
        public static DateTime Now => TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, Ist);

        public static string Ago(DateTime? value)
        {
            if (value == null || value == DateTime.MinValue) return "—";
            var span = Now - value.Value;
            if (span.TotalSeconds < 0) span = TimeSpan.Zero;
            if (span.TotalSeconds < 60) return "just now";
            if (span.TotalMinutes < 60) return $"{(int)span.TotalMinutes}m ago";
            if (span.TotalHours < 24) return $"{(int)span.TotalHours}h ago";
            if (span.TotalDays < 7) return $"{(int)span.TotalDays}d ago";
            return Date(value);
        }

        public static string Date(DateTime? value) =>
            value == null || value == DateTime.MinValue ? "—" : value.Value.ToString("d MMM yyyy", India);

        public static string DateTimeText(DateTime? value) =>
            value == null || value == DateTime.MinValue ? "—" : value.Value.ToString("d MMM yyyy, h:mm tt", India);

        public static string Money(decimal? amount, bool compact = false)
        {
            if (amount == null) return "—";
            var a = amount.Value;
            if (compact)
            {
                if (a >= 10_000_000) return "₹" + (a / 10_000_000m).ToString("0.#", India) + " Cr";
                if (a >= 100_000) return "₹" + (a / 100_000m).ToString("0.#", India) + " L";
                if (a >= 1_000) return "₹" + (a / 1_000m).ToString("0.#", India) + "K";
            }
            return "₹" + a.ToString(a % 1 == 0 ? "#,##0" : "#,##0.00", India);
        }

        public static string Num(int n) => n.ToString("#,##0", India);

        public static string Initials(string? name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "?";
            var parts = name.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            return parts.Length == 1
                ? parts[0][..Math.Min(2, parts[0].Length)].ToUpperInvariant()
                : (parts[0][0].ToString() + parts[^1][0]).ToUpperInvariant();
        }

        /// <summary>Stable hue (0–359) for avatar / cover colours.</summary>
        public static int Hue(int seed) => (int)((uint)(seed * 2654435761u) % 360);

        public static string Hue(string? s)
        {
            var h = 0;
            foreach (var c in s ?? "") h = unchecked(h * 31 + c);
            return Hue(Math.Abs(h)).ToString();
        }

        public static string Name(string? name, string? fallback = null) =>
            string.IsNullOrWhiteSpace(name) ? (string.IsNullOrWhiteSpace(fallback) ? "Unnamed user" : fallback!) : name!;

        /// <summary>Turns a stored image path into a URL the browser can load.</summary>
        public static string? Img(string? url, string folder = "businesses")
        {
            if (string.IsNullOrWhiteSpace(url)) return null;
            if (url.StartsWith("http", StringComparison.OrdinalIgnoreCase) || url.StartsWith("/")) return url;
            return $"/images/{folder}/{url}";
        }

        /// <summary>CSS modifier for a status pill.</summary>
        public static string Tone(string? status) => (status ?? "").ToLowerInvariant() switch
        {
            "approved" or "active" or "success" or "accepted" or "open" or "replied" or "autoapproved" or "paid"
                or "fulfilled" or "available" or "resolved" or "scratched" or "live" => "green",
            "pending" or "new" or "created" or "confirmed" or "locked" or "unscratched" => "amber",
            "rejected" or "failed" or "cancelled" or "inactive" or "blocked" or "rolledback" or "reversed" => "red",
            "suspended" or "expired" or "corrected" => "violet",
            "inprogress" => "blue",
            "closed" or "read" or "consumed" or "refunded" or "dismissed" or "void" => "grey",
            _ => "grey",
        };

        public static string RoleLabel(string? role) => (role ?? "").ToLowerInvariant() switch
        {
            "business" => "Company owner",
            "admin" => "Admin",
            _ => "Customer",
        };

        /// <summary>"+12%" style change between two periods.</summary>
        public static (string Text, string Tone) Delta(decimal current, decimal previous)
        {
            if (previous == 0) return current == 0 ? ("—", "flat") : ("new", "up");
            var pct = (current - previous) / previous * 100m;
            return ($"{(pct >= 0 ? "+" : "")}{pct:0}%", pct > 0 ? "up" : pct < 0 ? "down" : "flat");
        }

        /// <summary>SVG polyline points for a sparkline in a 120×36 box.</summary>
        public static string Spark(IReadOnlyList<int> values, int w = 120, int h = 36)
        {
            if (values.Count == 0) return "";
            var max = Math.Max(1, values.Max());
            var sb = new StringBuilder();
            for (var i = 0; i < values.Count; i++)
            {
                var x = values.Count == 1 ? 0 : i * (w / (double)(values.Count - 1));
                var y = h - 3 - values[i] / (double)max * (h - 6);
                sb.Append(x.ToString("0.#", CultureInfo.InvariantCulture)).Append(',')
                  .Append(y.ToString("0.#", CultureInfo.InvariantCulture)).Append(' ');
            }
            return sb.ToString().Trim();
        }

        private static string E(string? s) => HtmlEncoder.Default.Encode(s ?? "");

        public static IHtmlContent Pill(string? status, string? label = null) =>
            new HtmlString($"<span class=\"pill {Tone(status)}\">{E(label ?? StatusText(status))}</span>");

        /// <summary>"RolledBack" → "Rolled back", "AutoApproved" → "Auto-approved", "InProgress" → "In progress".</summary>
        public static string StatusText(string? s) => s switch
        {
            null or "" => "",
            "AutoApproved" => "Auto-approved",
            "RolledBack" => "Rolled back",
            "InProgress" => "In progress",
            "ToReview" => "To review",
            "AmountLimit" => "Amount limit",
            "DateLimit" => "Date limit",
            _ => System.Text.RegularExpressions.Regex.Replace(s, "(?<=[a-z])([A-Z])", " $1") is var x && x.Length > 1
                    ? x[..1] + x[1..].ToLowerInvariant() : s,
        };

        public static string Points(int p) => p.ToString("#,##0", India);
        public static string Points(long p) => p.ToString("#,##0", India);

        public static IHtmlContent Stars(decimal rating)
        {
            var full = (int)Math.Round(rating, MidpointRounding.AwayFromZero);
            full = Math.Clamp(full, 0, 5);
            return new HtmlString($"<span class=\"stars\" title=\"{rating:0.0} / 5\">{new string('★', full)}<span class=\"off\">{new string('★', 5 - full)}</span></span>");
        }

        /// <summary>Current URL with some query values replaced (null/empty removes the key). Resets paging unless "page" is set.</summary>
        public static string With(HttpRequest req, params (string Key, string? Value)[] set)
        {
            var q = QueryHelpers.ParseQuery(req.QueryString.Value)
                .ToDictionary(k => k.Key, v => v.Value.ToString(), StringComparer.OrdinalIgnoreCase);
            if (!set.Any(s => s.Key == "page")) q.Remove("page");
            foreach (var (k, v) in set)
            {
                if (string.IsNullOrEmpty(v)) q.Remove(k); else q[k] = v!;
            }
            var qs = string.Join("&", q.Where(kv => !string.IsNullOrEmpty(kv.Value))
                .Select(kv => Uri.EscapeDataString(kv.Key) + "=" + Uri.EscapeDataString(kv.Value)));
            return req.Path + (qs.Length > 0 ? "?" + qs : "");
        }

        public static string Greeting()
        {
            var h = Now.Hour;
            return h < 12 ? "Good morning" : h < 17 ? "Good afternoon" : "Good evening";
        }

        public static string Truncate(string? s, int max) =>
            string.IsNullOrEmpty(s) ? "" : s.Length <= max ? s : s[..max].TrimEnd() + "…";

        public static string Hours(TimeSpan? open, TimeSpan? close, string? days)
        {
            if (open == null || close == null) return "Not set";
            string F(TimeSpan t) => DateTime.Today.Add(t).ToString("h:mm tt", India);
            return $"{(string.IsNullOrWhiteSpace(days) ? "" : days.Replace(",", " · ") + "  ")}{F(open.Value)} – {F(close.Value)}";
        }
    }
}
