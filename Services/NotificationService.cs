using Connect_Guru.Models;
using Connect_Guru.Repositories;

namespace Connect_Guru.Services
{
    /// <summary>
    /// Creates in-app notifications. Best-effort by design: a failure here is logged and swallowed,
    /// so a notification problem can never fail the action that triggered it (approving a business,
    /// accepting a response, etc.).
    /// </summary>
    public class NotificationService
    {
        public static class Types
        {
            public const string DemandResponse    = "DemandResponse";
            public const string ResponseAccepted  = "ResponseAccepted";
            public const string ResponseRejected  = "ResponseRejected";
            public const string Inquiry           = "Inquiry";
            public const string Review            = "Review";
            public const string Comment           = "Comment";
            public const string BusinessApproved  = "BusinessApproved";
            public const string BusinessRejected  = "BusinessRejected";
            public const string BusinessSuspended = "BusinessSuspended";
            public const string Payment           = "Payment";
            public const string Follow            = "Follow";
        }

        private readonly NotificationRepository _repository;
        private readonly ILogger<NotificationService> _logger;

        public NotificationService(NotificationRepository repository, ILogger<NotificationService> logger)
        {
            _repository = repository;
            _logger = logger;
        }

        public async Task NotifyAsync(int userId, string title, string message, string type,
                                      string? referenceType = null, int? referenceId = null)
        {
            if (userId <= 0) return;
            try
            {
                await _repository.CreateAsync(new Notification
                {
                    UserId        = userId,
                    Title         = title,
                    Message       = message,
                    Type          = type,
                    ReferenceType = referenceType,
                    ReferenceId   = referenceId,
                });
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to create {Type} notification for UserId={UserId}", type, userId);
            }
        }
    }
}
