namespace Connect_Guru.DTOs
{
    public class ChoosePlanResponseDto
    {
        public SubscriptionDto Subscription { get; set; } = null!;

        /// <summary>Null for the Free plan (no payment needed) or when an existing active subscription was returned instead.</summary>
        public RazorpayOrderInfoDto? RazorpayOrder { get; set; }
    }
}
