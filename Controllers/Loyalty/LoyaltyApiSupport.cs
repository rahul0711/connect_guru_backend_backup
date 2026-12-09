using Connect_Guru.DTOs;
using Connect_Guru.Services;
using Connect_Guru.Services.Loyalty;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using MySql.Data.MySqlClient;

namespace Connect_Guru.Controllers.Loyalty
{
    /// <summary>
    /// Makes every loyalty endpoint answer in the usual { success, message, data } envelope:
    /// validation errors → 400, LoyaltyException → its status code, anything unexpected → 500 (logged).
    /// Runs before [ApiController]'s automatic ProblemDetails response.
    /// </summary>
    public sealed class LoyaltyApiFilter : IActionFilter, IOrderedFilter, IAsyncExceptionFilter
    {
        public int Order => -3000;

        public void OnActionExecuting(ActionExecutingContext context)
        {
            if (context.ModelState.IsValid) return;
            var errors = context.ModelState.Values.SelectMany(v => v.Errors)
                .Select(e => string.IsNullOrWhiteSpace(e.ErrorMessage) ? "Invalid value." : e.ErrorMessage).Distinct();
            context.Result = new BadRequestObjectResult(ApiResponseDto.Fail(string.Join(" | ", errors)));
        }

        public void OnActionExecuted(ActionExecutedContext context) { }

        public Task OnExceptionAsync(ExceptionContext context)
        {
            switch (context.Exception)
            {
                case LoyaltyException le:
                    context.Result = new ObjectResult(ApiResponseDto.Fail(le.Message)) { StatusCode = le.StatusCode };
                    context.ExceptionHandled = true;
                    break;
                case MySqlException { Number: 1062 }:
                    context.Result = new ConflictObjectResult(ApiResponseDto.Fail("This was already submitted."));
                    context.ExceptionHandled = true;
                    break;
                default:
                    var logger = context.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Loyalty");
                    logger.LogError(context.Exception, "Loyalty API error on {Path}.", context.HttpContext.Request.Path);
                    context.Result = new ObjectResult(ApiResponseDto.Fail("An unexpected error occurred. Please try again.")) { StatusCode = 500 };
                    context.ExceptionHandled = true;
                    break;
            }
            return Task.CompletedTask;
        }
    }

    [ApiController]
    [TypeFilter(typeof(LoyaltyApiFilter), Order = -3000)]
    public abstract class LoyaltyApiControllerBase : ControllerBase
    {
        protected int UserId => User.GetUserIdOrNull() ?? throw LoyaltyException.Forbidden("Please log in again.");
        protected string? Ip => HttpContext.Connection.RemoteIpAddress?.ToString();
        protected static (int Page, int Size) Paging(int page, int pageSize) => (Math.Max(1, page), Math.Clamp(pageSize, 1, 100));
        protected IActionResult OkData<T>(T data, string message = "Success") => Ok(ApiResponseDto<T>.Ok(data, message));
    }
}
