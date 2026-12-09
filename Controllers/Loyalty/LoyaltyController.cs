using Connect_Guru.DTOs;
using Connect_Guru.DTOs.Loyalty;
using Connect_Guru.Services;
using Connect_Guru.Services.Loyalty;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Connect_Guru.Controllers.Loyalty
{
    /// <summary>Customer app: scan merchant QR → Get Rewards → wallet (PDF p.3, p.6).</summary>
    [Route("api/loyalty")]
    [Authorize(Roles = "User,Business")]
    public class LoyaltyController : LoyaltyApiControllerBase
    {
        private readonly ClaimService _claims;
        private readonly WalletService _wallet;
        private readonly DeviceService _devices;
        private readonly ImageStorageService _images;

        public LoyaltyController(ClaimService claims, WalletService wallet, DeviceService devices, ImageStorageService images)
        {
            _claims = claims; _wallet = wallet; _devices = devices; _images = images;
        }

        /// <summary>What the customer sees right after scanning (merchant name, earn rate, or "Merchant inactive").</summary>
        [HttpGet("qr/preview")]
        [AllowAnonymous]
        public async Task<IActionResult> Preview([FromQuery] string code) =>
            OkData(await _claims.PreviewAsync(code, User.GetUserIdOrNull()));

        /// <summary>"Get Rewards": creates the claim; points are credited immediately but locked.</summary>
        [HttpPost("claims")]
        public async Task<IActionResult> Claim([FromBody] CreateClaimRequestDto dto)
        {
            var claim = await _claims.CreateClaimAsync(UserId, dto, Ip);
            return StatusCode(StatusCodes.Status201Created, ApiResponseDto<ClaimDto>.Ok(claim,
                $"Congratulations! You received {claim.Points:N0} points (locked for now)."));
        }

        [HttpGet("claims")]
        public async Task<IActionResult> MyClaims([FromQuery] int page = 1, [FromQuery] int pageSize = 20)
        {
            var (p, s) = Paging(page, pageSize);
            return OkData(await _claims.ListCustomerClaimsAsync(UserId, p, s));
        }

        [HttpGet("claims/{txnRef}")]
        public async Task<IActionResult> MyClaim(string txnRef) =>
            await _claims.GetCustomerClaimAsync(UserId, txnRef) is { } c ? OkData(c) : NotFound(ApiResponseDto.Fail("Claim not found."));

        /// <summary>Optional photo of the bill while the claim is still under review (helps the merchant verify).</summary>
        [HttpPost("claims/{txnRef}/bill-image")]
        [Consumes("multipart/form-data")]
        [RequestSizeLimit(6 * 1024 * 1024)]
        public async Task<IActionResult> BillImage(string txnRef, IFormFile? image)
        {
            if (ImageStorageService.Validate(image) is string err) return BadRequest(ApiResponseDto.Fail(err));
            if (await _claims.GetCustomerClaimAsync(UserId, txnRef) is not { CanMerchantAct: true })
                return NotFound(ApiResponseDto.Fail("Claim not found, or it can no longer be changed."));
            var url = await _images.SaveAsync(image!, "bills");
            try { await _claims.AttachBillImageAsync(UserId, txnRef, url); }
            catch { _images.Delete(url); throw; }
            return OkData(await _claims.GetCustomerClaimAsync(UserId, txnRef), "Bill photo added.");
        }

        [HttpGet("wallet")]
        public async Task<IActionResult> Wallet() => OkData(await _wallet.GetWalletAsync(UserId));

        [HttpGet("wallet/history")]
        public async Task<IActionResult> History([FromQuery] int page = 1, [FromQuery] int pageSize = 30)
        {
            var (p, s) = Paging(page, pageSize);
            return OkData(await _wallet.GetHistoryAsync(UserId, p, s));
        }

        [HttpGet("scratch-cards")]
        public async Task<IActionResult> ScratchCards() => OkData(await _wallet.GetScratchCardsAsync(UserId));

        [HttpPost("scratch-cards/{id:long}/scratch")]
        public async Task<IActionResult> Scratch(long id)
        {
            var card = await _wallet.ScratchAsync(UserId, id);
            return OkData(card, $"You won {card.BonusPoints} bonus points!");
        }

        [HttpPost("devices")]
        public async Task<IActionResult> RegisterDevice([FromBody] RegisterDeviceRequestDto dto)
        {
            await _devices.RegisterAsync(UserId, dto.Platform, dto.PushToken);
            return Ok(ApiResponseDto.Ok("Device registered."));
        }

        [HttpDelete("devices")]
        public async Task<IActionResult> UnregisterDevice([FromBody] UnregisterDeviceRequestDto dto)
        {
            await _devices.UnregisterAsync(UserId, dto.PushToken);
            return Ok(ApiResponseDto.Ok("Device removed."));
        }
    }

    /// <summary>Redemption marketplace (PDF p.7).</summary>
    [Route("api/loyalty")]
    [Authorize(Roles = "User,Business")]
    public class RewardsController : LoyaltyApiControllerBase
    {
        private readonly MarketplaceService _market;
        public RewardsController(MarketplaceService market) { _market = market; }

        [HttpGet("rewards/categories")]
        [AllowAnonymous]
        public async Task<IActionResult> Categories() => OkData(await _market.GetCategoriesAsync());

        [HttpGet("rewards")]
        [AllowAnonymous]
        public async Task<IActionResult> Rewards([FromQuery] int? categoryId, [FromQuery] int? maxPoints, [FromQuery] string? q) =>
            OkData(await _market.GetLiveItemsAsync(categoryId, maxPoints, q));

        [HttpGet("rewards/{id:int}")]
        [AllowAnonymous]
        public async Task<IActionResult> Reward(int id) =>
            await _market.GetLiveItemAsync(id) is { } r ? OkData(r) : NotFound(ApiResponseDto.Fail("Reward not found."));

        [HttpPost("redemptions")]
        public async Task<IActionResult> Redeem([FromBody] RedeemRequestDto dto)
        {
            var r = await _market.RedeemAsync(UserId, dto);
            return StatusCode(StatusCodes.Status201Created, ApiResponseDto<RedemptionDto>.Ok(r, "Reward redeemed."));
        }

        [HttpGet("redemptions")]
        public async Task<IActionResult> MyRedemptions() => OkData(await _market.GetRedemptionsAsync(UserId));

        [HttpGet("redemptions/{redemptionRef}")]
        public async Task<IActionResult> MyRedemption(string redemptionRef) =>
            (await _market.GetRedemptionsAsync(UserId)).FirstOrDefault(r => r.RedemptionRef == redemptionRef) is { } r
                ? OkData(r) : NotFound(ApiResponseDto.Fail("Redemption not found."));

        [HttpPost("redemptions/{redemptionRef}/cancel")]
        public async Task<IActionResult> Cancel(string redemptionRef, [FromBody] CancelRedemptionRequestDto? dto)
        {
            await _market.CancelAsync(redemptionRef, UserId, null, dto?.Reason, Ip);
            return Ok(ApiResponseDto.Ok("Redemption cancelled — points are back in your wallet."));
        }
    }

    /// <summary>Support tickets for customers and merchants (FAQ / chatbot on hold).</summary>
    [Route("api/support")]
    [Authorize(Roles = "User,Business")]
    public class SupportController : LoyaltyApiControllerBase
    {
        private readonly SupportService _support;
        public SupportController(SupportService support) { _support = support; }

        [HttpPost("tickets")]
        public async Task<IActionResult> Create([FromBody] CreateTicketRequestDto dto)
        {
            var t = await _support.CreateAsync(UserId, dto);
            return StatusCode(StatusCodes.Status201Created, ApiResponseDto<TicketDto>.Ok(t, "Ticket created. Our team will reply soon."));
        }

        [HttpGet("tickets")]
        public async Task<IActionResult> Mine() => OkData(await _support.ListMineAsync(UserId));

        [HttpGet("tickets/{ticketRef}")]
        public async Task<IActionResult> Get(string ticketRef) =>
            await _support.GetMineAsync(ticketRef, UserId) is { } t ? OkData(t) : NotFound(ApiResponseDto.Fail("Ticket not found."));

        [HttpPost("tickets/{ticketRef}/messages")]
        public async Task<IActionResult> Reply(string ticketRef, [FromBody] TicketReplyRequestDto dto) =>
            OkData(await _support.ReplyAsUserAsync(ticketRef, UserId, dto.Message), "Message sent.");
    }
}
