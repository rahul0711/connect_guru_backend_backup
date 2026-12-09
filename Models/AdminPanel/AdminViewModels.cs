namespace Connect_Guru.Models.AdminPanel
{
    // View models for the admin web dashboard (/admin). Built from the existing tables only.

    public class PagedResult<T>
    {
        public List<T> Items { get; set; } = new();
        public int Total { get; set; }
        public int Page { get; set; } = 1;
        public int PageSize { get; set; } = 25;
        public int TotalPages => Math.Max(1, (int)Math.Ceiling(Total / (double)PageSize));
        public int From => Total == 0 ? 0 : (Page - 1) * PageSize + 1;
        public int To => Math.Min(Page * PageSize, Total);
    }

    public class DailyPoint
    {
        public DateTime Date { get; set; }
        public int Signups { get; set; }
        public int Demands { get; set; }
        public int Responses { get; set; }
        public int Inquiries { get; set; }
    }

    public class MonthPoint
    {
        public string Label { get; set; } = "";
        public decimal Amount { get; set; }
        public int Count { get; set; }
    }

    public class CategoryStat
    {
        public int CategoryId { get; set; }
        public string Name { get; set; } = "";
        public string? Description { get; set; }
        public string? ImageUrl { get; set; }
        public bool IsActive { get; set; }
        public int BusinessCount { get; set; }
        public int ApprovedCount { get; set; }
        public int DemandCount { get; set; }
        public int OpenDemandCount { get; set; }
    }

    public class OverviewVm
    {
        public int Customers { get; set; }
        public int BusinessOwners { get; set; }
        public int TotalUsers { get; set; }
        public int NewUsers7 { get; set; }
        public int NewUsersPrev7 { get; set; }

        public int Businesses { get; set; }
        public int PendingBusinesses { get; set; }
        public int NewBusinesses7 { get; set; }
        public int NewBusinessesPrev7 { get; set; }

        public int Demands { get; set; }
        public int OpenDemands { get; set; }
        public int NewDemands7 { get; set; }
        public int NewDemandsPrev7 { get; set; }

        public int Responses { get; set; }
        public int AcceptedResponses { get; set; }
        public int Inquiries { get; set; }
        public int Reviews { get; set; }
        public decimal AverageRating { get; set; }

        public decimal RevenueTotal { get; set; }
        public decimal RevenueThisMonth { get; set; }
        public decimal RevenueLastMonth { get; set; }
        public int ActivePaidSubscriptions { get; set; }

        public Dictionary<string, int> BusinessStatus { get; set; } = new();
        public List<DailyPoint> Daily { get; set; } = new();
        public List<MonthPoint> RevenueByMonth { get; set; } = new();
        public List<CategoryStat> TopCategories { get; set; } = new();
        public List<BusinessRow> PendingList { get; set; } = new();
        public List<ActivityItem> Activity { get; set; } = new();
        public List<DemandCard> LatestDemands { get; set; } = new();
        public List<BusinessRow> TopBusinesses { get; set; } = new();
        public List<string> MissingTables { get; set; } = new();
    }

    public class UserRow
    {
        public int UserId { get; set; }
        public string FullName { get; set; } = "";
        public string Email { get; set; } = "";
        public string PhoneNumber { get; set; } = "";
        public string? City { get; set; }
        public string? State { get; set; }
        public string Role { get; set; } = "User";
        public string Status { get; set; } = "Active";
        public DateTime CreatedAt { get; set; }
        public int DemandCount { get; set; }
        public int? BusinessId { get; set; }
        public string? BusinessName { get; set; }
    }

    public class UserDetailVm
    {
        public UserRow User { get; set; } = new();
        public string? Address { get; set; }
        public string? Pincode { get; set; }
        public string? Country { get; set; }
        public string? Gender { get; set; }
        public DateTime? DateOfBirth { get; set; }
        public DateTime UpdatedAt { get; set; }
        public bool PasswordIsLegacy { get; set; }
        public bool IsOtpAccount { get; set; }

        public BusinessRow? OwnedBusiness { get; set; }
        public List<DemandCard> Demands { get; set; } = new();
        public List<ResponseRow> ResponsesReceived { get; set; } = new();
        public List<ReviewRow> Reviews { get; set; } = new();
        public List<InquiryRow> Inquiries { get; set; } = new();
        public List<BusinessRow> Following { get; set; } = new();
        public List<BusinessRow> Saved { get; set; } = new();
        public List<CommentRow> Comments { get; set; } = new();
        public int LikesGiven { get; set; }
    }

    public class BusinessRow
    {
        public int BusinessId { get; set; }
        public string BusinessName { get; set; } = "";
        public int OwnerUserId { get; set; }
        public string OwnerName { get; set; } = "";
        public string Email { get; set; } = "";
        public string PhoneNumber { get; set; } = "";
        public string City { get; set; } = "";
        public string State { get; set; } = "";
        public string Status { get; set; } = "";
        public string? Description { get; set; }
        public string? Categories { get; set; }
        public string? CoverImage { get; set; }
        public decimal Rating { get; set; }
        public int ReviewCount { get; set; }
        public int ResponseCount { get; set; }
        public int FollowerCount { get; set; }
        public int InquiryCount { get; set; }
        public int ViewCount { get; set; }
        public string? PlanName { get; set; }
        public decimal PlanPrice { get; set; }
        public DateTime CreatedAt { get; set; }
        public bool IsPro => PlanPrice > 0;
    }

    public class BusinessDetailVm
    {
        public Business Business { get; set; } = new();
        public BusinessRow Row { get; set; } = new();
        public List<string> Images { get; set; } = new();
        public List<BusinessService> Services { get; set; } = new();
        public List<BusinessProduct> Products { get; set; } = new();
        public int Views30 { get; set; }
        public int ViewsTotal { get; set; }
        public int Saves { get; set; }
        public List<ReviewRow> Reviews { get; set; } = new();
        public List<InquiryRow> Inquiries { get; set; } = new();
        public List<ResponseRow> Responses { get; set; } = new();
        public List<SubscriptionRow> Subscriptions { get; set; } = new();
        public List<PaymentRow> Payments { get; set; } = new();
        public List<UserRow> Followers { get; set; } = new();
        public string? ApprovedByName { get; set; }
    }

    public class DemandCard
    {
        public int DemandId { get; set; }
        public string Title { get; set; } = "";
        public string? Description { get; set; }
        public int UserId { get; set; }
        public string UserName { get; set; } = "";
        public int CategoryId { get; set; }
        public string CategoryName { get; set; } = "";
        public string City { get; set; } = "";
        public string State { get; set; } = "";
        public decimal? Budget { get; set; }
        public string Status { get; set; } = "";
        public DateTime CreatedAt { get; set; }
        public string? CoverImage { get; set; }
        public int ImageCount { get; set; }
        public int ResponseCount { get; set; }
        public int LikeCount { get; set; }
        public int CommentCount { get; set; }
        public int ViewCount { get; set; }
    }

    public class DemandDetailVm
    {
        public DemandCard Demand { get; set; } = new();
        public string Address { get; set; } = "";
        public string Country { get; set; } = "";
        public string? Pincode { get; set; }
        public DateTime UpdatedAt { get; set; }
        public string CustomerPhone { get; set; } = "";
        public string CustomerEmail { get; set; } = "";
        public List<string> Images { get; set; } = new();
        public List<ResponseRow> Responses { get; set; } = new();
        public List<CommentRow> Comments { get; set; } = new();
        public List<UserRow> Likes { get; set; } = new();
        public List<BusinessRow> ViewedBy { get; set; } = new();
    }

    public class ResponseRow
    {
        public int ResponseId { get; set; }
        public int DemandId { get; set; }
        public string DemandTitle { get; set; } = "";
        public int CustomerId { get; set; }
        public string CustomerName { get; set; } = "";
        public int BusinessId { get; set; }
        public string BusinessName { get; set; } = "";
        public string? Message { get; set; }
        public string Status { get; set; } = "";
        public DateTime CreatedAt { get; set; }
    }

    public class ReviewRow
    {
        public int ReviewId { get; set; }
        public int BusinessId { get; set; }
        public string BusinessName { get; set; } = "";
        public int UserId { get; set; }
        public string UserName { get; set; } = "";
        public int Rating { get; set; }
        public string? Comment { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    public class InquiryRow
    {
        public int InquiryId { get; set; }
        public int BusinessId { get; set; }
        public string BusinessName { get; set; } = "";
        public int UserId { get; set; }
        public string UserName { get; set; } = "";
        public string? UserPhone { get; set; }
        public string Message { get; set; } = "";
        public string Status { get; set; } = "";
        public DateTime CreatedAt { get; set; }
    }

    public class CommentRow
    {
        public int CommentId { get; set; }
        public int DemandId { get; set; }
        public string DemandTitle { get; set; } = "";
        public int UserId { get; set; }
        public string UserName { get; set; } = "";
        public string Comment { get; set; } = "";
        public DateTime CreatedAt { get; set; }
    }

    public class PaymentRow
    {
        public int PaymentId { get; set; }
        public int BusinessId { get; set; }
        public string BusinessName { get; set; } = "";
        public string? PlanName { get; set; }
        public decimal Amount { get; set; }
        public string Currency { get; set; } = "INR";
        public string Gateway { get; set; } = "";
        public string? OrderId { get; set; }
        public string? GatewayPaymentId { get; set; }
        public string Status { get; set; } = "";
        public DateTime? PaidAt { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    public class SubscriptionRow
    {
        public int SubscriptionId { get; set; }
        public int BusinessId { get; set; }
        public string BusinessName { get; set; } = "";
        public string PlanName { get; set; } = "";
        public decimal Price { get; set; }
        public DateTime StartDate { get; set; }
        public DateTime EndDate { get; set; }
        public string Status { get; set; } = "";
    }

    public class PaymentsVm
    {
        public PagedResult<PaymentRow> Payments { get; set; } = new();
        public List<SubscriptionRow> ActiveSubscriptions { get; set; } = new();
        public decimal RevenueTotal { get; set; }
        public decimal RevenueThisMonth { get; set; }
        public int SuccessCount { get; set; }
        public int FailedCount { get; set; }
        public int PendingCount { get; set; }
        public List<MonthPoint> RevenueByMonth { get; set; } = new();
        public Dictionary<string, int> PlanMix { get; set; } = new();
    }

    public class ActivityItem
    {
        public string Kind { get; set; } = "";
        public int? UserId { get; set; }
        public string? UserName { get; set; }
        public int? BusinessId { get; set; }
        public string? BusinessName { get; set; }
        public int? RefId { get; set; }
        public string? RefText { get; set; }
        public DateTime At { get; set; }
    }

    public class SearchVm
    {
        public string Query { get; set; } = "";
        public List<UserRow> Users { get; set; } = new();
        public List<BusinessRow> Businesses { get; set; } = new();
        public List<DemandCard> Demands { get; set; } = new();
    }

    public class Option
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
    }
}
