namespace Connect_Guru.DTOs
{
    public class CommentDto
    {
        public int CommentId { get; set; }
        public int DemandId { get; set; }
        public int UserId { get; set; }
        public string UserName { get; set; } = string.Empty;
        public string Comment { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; }
        /// <summary>True when the caller wrote it (and may delete it).</summary>
        public bool IsMine { get; set; }
    }
}
