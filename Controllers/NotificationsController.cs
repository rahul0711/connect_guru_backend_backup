using Connect_Guru.DTOs;
using Connect_Guru.Models;
using Connect_Guru.Repositories;
using Connect_Guru.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Connect_Guru.Controllers
{
    /// <summary>In-app notifications for the bell icon. Every user only ever sees their own.</summary>
    [ApiController]
    [Route("api/[controller]")]
    [Authorize]
    public class NotificationsController : ControllerBase
    {
        private readonly NotificationRepository _repository;
        private readonly ILogger<NotificationsController> _logger;

        public NotificationsController(NotificationRepository repository, ILogger<NotificationsController> logger)
        {
            _repository = repository;
            _logger = logger;
        }

        private int Me => User.GetUserIdOrNull() ?? 0;

        private static NotificationDto Map(Notification n) => new()
        {
            NotificationId = n.NotificationId,
            Title          = n.Title,
            Message        = n.Message,
            Type           = n.Type,
            ReferenceType  = n.ReferenceType,
            ReferenceId    = n.ReferenceId,
            IsRead         = n.IsRead,
            CreatedAt      = n.CreatedAt
        };

        /// <summary>Newest first. ?page=1&amp;pageSize=20&amp;unreadOnly=false</summary>
        [HttpGet]
        public async Task<IActionResult> Get([FromQuery] int page = 1, [FromQuery] int pageSize = 20, [FromQuery] bool unreadOnly = false)
        {
            try
            {
                page = Math.Max(1, page);
                pageSize = Math.Clamp(pageSize, 1, 100);
                var list = await _repository.GetForUserAsync(Me, page, pageSize, unreadOnly);
                return Ok(ApiResponseDto<List<NotificationDto>>.Ok(list.Select(Map).ToList()));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error fetching notifications.");
                return StatusCode(StatusCodes.Status500InternalServerError, ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }

        [HttpGet("unread-count")]
        public async Task<IActionResult> UnreadCount()
        {
            try
            {
                var count = await _repository.GetUnreadCountAsync(Me);
                return Ok(ApiResponseDto<object>.Ok(new { UnreadCount = count }));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error fetching unread notification count.");
                return StatusCode(StatusCodes.Status500InternalServerError, ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }

        [HttpPatch("{id:long}/read")]
        public async Task<IActionResult> MarkRead(long id)
        {
            try
            {
                return await _repository.MarkReadAsync(id, Me)
                    ? Ok(ApiResponseDto.Ok("Marked as read."))
                    : NotFound(ApiResponseDto.Fail("Notification not found."));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error marking notification {Id} read.", id);
                return StatusCode(StatusCodes.Status500InternalServerError, ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }

        [HttpPatch("read-all")]
        public async Task<IActionResult> MarkAllRead()
        {
            try
            {
                var n = await _repository.MarkAllReadAsync(Me);
                return Ok(ApiResponseDto<object>.Ok(new { Updated = n }, "All notifications marked as read."));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error marking all notifications read.");
                return StatusCode(StatusCodes.Status500InternalServerError, ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }
    }
}
