namespace Connect_Guru.DTOs
{
    public class DailyCountDto
    {
        /// <summary>yyyy-MM-dd</summary>
        public string Date { get; set; } = string.Empty;
        public int Views { get; set; }
        public int Inquiries { get; set; }
    }
}
