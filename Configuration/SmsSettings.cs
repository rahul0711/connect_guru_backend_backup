namespace Connect_Guru.Configuration
{
    /// <summary>Strongly-typed binding of the "ArihantSms" appsettings section. ApiKey/ClientId are backend-only.</summary>
    public class SmsSettings
    {
        public string BaseUrl { get; set; } = "https://api.arihantsms.com/api/v2/SendSMS";
        public string SenderId { get; set; } = string.Empty;
        public string ApiKey { get; set; } = string.Empty;
        public string ClientId { get; set; } = string.Empty;
    }
}
