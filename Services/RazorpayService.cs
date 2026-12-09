using Connect_Guru.Configuration;
using Microsoft.Extensions.Options;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Connect_Guru.Services
{
    public class RazorpayOrderResult
    {
        public string OrderId { get; set; } = string.Empty;
        public long AmountInPaise { get; set; }
        public string Currency { get; set; } = "INR";
    }

    /// <summary>
    /// Talks to the Razorpay Orders API and performs server-side checkout signature verification.
    /// KeySecret is only ever used inside this class -- it never reaches a DTO or an API response.
    /// </summary>
    public class RazorpayService
    {
        private readonly HttpClient _httpClient;
        private readonly RazorpaySettings _settings;

        public RazorpayService(HttpClient httpClient, IOptions<RazorpaySettings> options)
        {
            _httpClient = httpClient;
            _settings   = options.Value;

            _httpClient.BaseAddress = new Uri("https://api.razorpay.com/v1/");
            var authBytes = Encoding.ASCII.GetBytes($"{_settings.KeyId}:{_settings.KeySecret}");
            _httpClient.DefaultRequestHeaders.Authorization =
                new AuthenticationHeaderValue("Basic", Convert.ToBase64String(authBytes));
        }

        /// <summary>The public KeyId the mobile app needs to launch Razorpay Checkout. Safe to expose.</summary>
        public string PublicKeyId => _settings.KeyId;

        public decimal CommissionPercent => _settings.CommissionPercent;

        /// <summary>
        /// Creates a Razorpay order for the given amount in rupees. The caller must always derive
        /// amountInRupees from Plans.Price on the server -- never from a client-supplied value.
        /// </summary>
        public async Task<RazorpayOrderResult> CreateOrderAsync(decimal amountInRupees, string receipt)
        {
            var amountInPaise = (long)Math.Round(amountInRupees * 100m, MidpointRounding.AwayFromZero);

            var payload = new
            {
                amount = amountInPaise,
                currency = "INR",
                receipt,
                payment_capture = 1
            };

            using var content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
            var response = await _httpClient.PostAsync("orders", content);
            var responseBody = await response.Content.ReadAsStringAsync();

            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException($"Razorpay order creation failed ({(int)response.StatusCode}): {responseBody}");

            using var doc = JsonDocument.Parse(responseBody);
            var orderId = doc.RootElement.GetProperty("id").GetString()
                ?? throw new InvalidOperationException("Razorpay response did not include an order id.");

            return new RazorpayOrderResult
            {
                OrderId       = orderId,
                AmountInPaise = amountInPaise,
                Currency      = "INR"
            };
        }

        /// <summary>
        /// Verifies a Razorpay checkout signature server-side: expected = HMAC_SHA256(orderId + "|" + paymentId, KeySecret).
        /// Uses a constant-time comparison to avoid timing side-channels.
        /// </summary>
        public bool VerifySignature(string orderId, string paymentId, string signature)
        {
            var payload = $"{orderId}|{paymentId}";
            using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(_settings.KeySecret));
            var hash = hmac.ComputeHash(Encoding.UTF8.GetBytes(payload));
            var expectedSignature = Convert.ToHexString(hash).ToLowerInvariant();

            return CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(expectedSignature),
                Encoding.UTF8.GetBytes(signature.ToLowerInvariant()));
        }
    }
}
