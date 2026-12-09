namespace Connect_Guru.Models
{
    public class DemandComment
    {
        public int CommentId { get; set; }
        public int DemandId { get; set; }
        public int UserId { get; set; }
        public string Comment { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; }

        /// <summary>Commenter's FullName (joined from Users).</summary>
        public string UserName { get; set; } = string.Empty;
    }
}
