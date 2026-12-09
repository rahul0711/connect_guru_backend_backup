namespace Connect_Guru.DTOs
{
    /// <summary>
    /// Generic API response wrapper used across all endpoints.
    /// </summary>
    public class ApiResponseDto<T>
    {
        public bool Success { get; set; }
        public string Message { get; set; } = string.Empty;
        public T? Data { get; set; }

        public static ApiResponseDto<T> Ok(T data, string message = "Success")
            => new() { Success = true, Message = message, Data = data };

        public static ApiResponseDto<T> Fail(string message)
            => new() { Success = false, Message = message, Data = default };
    }

    /// <summary>
    /// Non-generic convenience overload for responses without data payloads.
    /// </summary>
    public class ApiResponseDto
    {
        public bool Success { get; set; }
        public string Message { get; set; } = string.Empty;

        public static ApiResponseDto Ok(string message = "Success")
            => new() { Success = true, Message = message };

        public static ApiResponseDto Fail(string message)
            => new() { Success = false, Message = message };
    }
}
