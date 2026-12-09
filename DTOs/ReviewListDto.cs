namespace Connect_Guru.DTOs
{
    /// <summary>Reviews tab: summary + breakdown + the list, plus the caller's own review if any.</summary>
    public class ReviewListDto
    {
        public decimal AverageRating { get; set; }
        public int ReviewCount { get; set; }
        /// <summary>Count per star value, keys "1".."5".</summary>
        public Dictionary<string, int> RatingBreakdown { get; set; } = new();
        public ReviewDto? MyReview { get; set; }
        public List<ReviewDto> Reviews { get; set; } = new();
    }
}
