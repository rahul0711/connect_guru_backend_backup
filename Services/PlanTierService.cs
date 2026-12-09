using Connect_Guru.Repositories;

namespace Connect_Guru.Services
{
    /// <summary>
    /// Same rule as DemandResponsesController.IsProTierAsync: a business is "Pro" when its currently
    /// Active subscription is on a paid plan (Price > 0). No active subscription = Free (most restricted).
    /// Shared so the feed and inquiry endpoints apply the same Free/Pro visibility as demand responses.
    /// </summary>
    public class PlanTierService
    {
        private readonly SubscriptionRepository _subscriptionRepository;
        private readonly PlanRepository _planRepository;
        private readonly BusinessRepository _businessRepository;

        public PlanTierService(SubscriptionRepository subscriptionRepository, PlanRepository planRepository, BusinessRepository businessRepository)
        {
            _subscriptionRepository = subscriptionRepository;
            _planRepository = planRepository;
            _businessRepository = businessRepository;
        }

        public async Task<bool> IsProBusinessAsync(int businessId)
        {
            var activeSub = await _subscriptionRepository.GetActiveSubscriptionByBusinessIdAsync(businessId);
            if (activeSub == null) return false;
            var plan = await _planRepository.GetPlanByIdAsync(activeSub.PlanId);
            return plan != null && plan.Price > 0;
        }

        /// <summary>True when the user owns an approved business on a paid plan.</summary>
        public async Task<bool> IsProOwnerAsync(int ownerUserId)
        {
            var business = await _businessRepository.GetBusinessByOwnerIdAsync(ownerUserId);
            return business != null && business.Status == "Approved" && await IsProBusinessAsync(business.BusinessId);
        }
    }
}
