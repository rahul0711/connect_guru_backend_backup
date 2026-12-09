using Connect_Guru.Configuration;
using Microsoft.Extensions.Options;
using System.Net;
using System.Text.Json;

namespace Connect_Guru.Services
{
    /// <summary>
    /// Sends OTP SMS via the Arihant SMS gateway, using the same WebClient/OpenRead call pattern
    /// as the original implementation. ApiKey/ClientId/SenderId are read from configuration only --
    /// never hardcoded, never returned to a client.
    /// </summary>
    public class SmsService
    {
        private readonly SmsSettings _settings;
        private readonly ILogger<SmsService> _logger;

        public SmsService(IOptions<SmsSettings> options, ILogger<SmsService> logger)
        {
            _settings = options.Value;
            _logger   = logger;
        }

        public Task SendOtpAsync(string mobileNumber, string otp)
        {
            var baseurl = _settings.BaseUrl
                + "?SenderId=" + _settings.SenderId
                + "&Is_Unicode=false&Is_Flash=false"
                + "&Message=OTP%20Code%20is:" + otp + ".%20SCRIPT%20INDIA"
                + "&MobileNumbers=91" + mobileNumber
                + "&ApiKey=" + _settings.ApiKey
                + "&ClientId=" + _settings.ClientId;

            string s;
            using (var client = new WebClient())
            {
                try
                {
                    using var data = client.OpenRead(baseurl);
                    using var reader = new StreamReader(data);
                    s = reader.ReadToEnd();
                }
                catch (WebException ex)
                {
                    _logger.LogWarning(ex, "SMS gateway request failed for {MobileNumber}.", mobileNumber);
                    throw new InvalidOperationException("SMS gateway request failed.", ex);
                }
            }

            // Arihant returns HTTP 200 even for logical failures (bad key, no balance, DND, etc.) --
            // the real result is in this JSON body, which the original snippet never checked.
            try
            {
                using var doc = JsonDocument.Parse(s);
                var root = doc.RootElement;

                var errorCode = root.TryGetProperty("ErrorCode", out var ec) ? ec.GetInt32() : -1;
                if (errorCode != 0)
                {
                    // Exception message IS the gateway's own text -- surfaced as-is to the API caller.
                    var errorDesc = root.TryGetProperty("ErrorDescription", out var ed) ? ed.GetString() : null;
                    _logger.LogWarning("SMS gateway rejected the request for {MobileNumber}: {ErrorDesc}", mobileNumber, errorDesc);
                    throw new InvalidOperationException(errorDesc ?? $"SMS gateway returned ErrorCode {errorCode}.");
                }

                if (root.TryGetProperty("Data", out var dataArray) && dataArray.ValueKind == JsonValueKind.Array && dataArray.GetArrayLength() > 0)
                {
                    var first = dataArray[0];
                    var msgErrorCode = first.TryGetProperty("MessageErrorCode", out var mec) ? mec.GetInt32() : -1;
                    if (msgErrorCode != 0)
                    {
                        var msgErrorDesc = first.TryGetProperty("MessageErrorDescription", out var med) ? med.GetString() : null;
                        _logger.LogWarning("SMS gateway could not queue the message for {MobileNumber}: {ErrorDesc}", mobileNumber, msgErrorDesc);
                        throw new InvalidOperationException(msgErrorDesc ?? $"SMS gateway returned MessageErrorCode {msgErrorCode}.");
                    }
                }
            }
            catch (JsonException ex)
            {
                _logger.LogWarning(ex, "Could not parse SMS gateway response for {MobileNumber}: {Body}", mobileNumber, s);
            }

            return Task.CompletedTask;
        }
    }
}
