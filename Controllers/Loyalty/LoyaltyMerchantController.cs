using Connect_Guru.DTOs;
using Connect_Guru.DTOs.Loyalty;
using Connect_Guru.Models.Loyalty;
using Connect_Guru.Repositories;
using Connect_Guru.Services.Loyalty;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Connect_Guru.Controllers.Loyalty
{
    /// <summary>
    /// Merchant app / portal (PDF p.9): QR, pending approvals, rollback / correction,
    /// outstanding dues, online settlement, reports.
    /// </summary>
    [Route("api/loyalty/merchant")]
    [Authorize(Roles = "Business")]
    public class LoyaltyMerchantController : LoyaltyApiControllerBase
    {
        private readonly BusinessRepository _businesses;
        private readonly MerchantService _merchants;
        private readonly ClaimService _claims;

        public LoyaltyMerchantController(BusinessRepository businesses, MerchantService merchants, ClaimService claims)
        {
            _businesses = businesses; _merchants = merchants; _claims = claims;
        }

        /// <summary>The caller's business; must be enrolled for everything except the account call.</summary>
        private async Task<int> MyBusinessIdAsync(bool requireEnrolled = true)
        {
            var b = await _businesses.GetBusinessByOwnerIdAsync(UserId) ?? throw LoyaltyException.NotFound("You do not have a business registered.");
            if (requireEnrolled && await _merchants.GetAccountAsync(b.BusinessId) is not { IsEnrolled: true })
                throw LoyaltyException.NotFound("Your business is not enrolled in Connect Guru rewards yet. Please contact Connect Guru.");
            return b.BusinessId;
        }

        [HttpGet("account")]
        public async Task<IActionResult> Account() => OkData(await _merchants.GetAccountDtoAsync(await MyBusinessIdAsync(false)));

        // ── QR ──────────────────────────────────────────────────────────────────

        [HttpGet("qr-codes")]
        public async Task<IActionResult> QrCodes() =>
            OkData((await _merchants.GetQrCodesAsync(await MyBusinessIdAsync())).Select(MerchantService.ToQrDto).ToList());

        [HttpPost("qr-codes")]
        public async Task<IActionResult> CreateQr([FromBody] CreateQrRequestDto? dto)
        {
            var q = await _merchants.CreateQrAsync(await MyBusinessIdAsync(), dto?.Label, UserId, "Business", Ip);
            return StatusCode(StatusCodes.Status201Created, ApiResponseDto<QrCodeDto>.Ok(MerchantService.ToQrDto(q), "QR code created."));
        }

        [HttpDelete("qr-codes/{qrCodeId:int}")]
        public async Task<IActionResult> RevokeQr(int qrCodeId)
        {
            await _merchants.RevokeQrAsync(await MyBusinessIdAsync(), qrCodeId, UserId, "Business", Ip);
            return Ok(ApiResponseDto.Ok("QR code deactivated. Customers can no longer scan it."));
        }

        // ── claims: review / correct / roll back ───────────────────────────────

        /// <summary>status: ToReview (default view) | Pending | Approved | AutoApproved | Corrected | RolledBack | empty = all</summary>
        [HttpGet("claims")]
        public async Task<IActionResult> Claims([FromQuery] string? status, [FromQuery] int page = 1, [FromQuery] int pageSize = 20)
        {
            if (!string.IsNullOrEmpty(status) && status != "ToReview" && !ClaimStatus.All.Contains(status))
                return BadRequest(ApiResponseDto.Fail("Unknown status."));
            var (p, s) = Paging(page, pageSize);
            return OkData(await _claims.ListMerchantClaimsAsync(await MyBusinessIdAsync(), status, p, s));
        }

        [HttpGet("claims/{txnRef}")]
        public async Task<IActionResult> Claim(string txnRef) =>
            await _claims.GetMerchantClaimAsync(await MyBusinessIdAsync(), txnRef) is { } c ? OkData(c) : NotFound(ApiResponseDto.Fail("Claim not found."));

        [HttpPost("claims/{txnRef}/approve")]
        public async Task<IActionResult> Approve(string txnRef, [FromBody] ApproveClaimRequestDto? dto)
        {
            var bid = await MyBusinessIdAsync();
            await _claims.ApproveAsync(txnRef, ClaimActor.Merchant(UserId, bid), dto?.Note);
            return OkData(await _claims.GetMerchantClaimAsync(bid, txnRef), "Claim approved. Points unlock when the lock period ends.");
        }

        [HttpPost("claims/{txnRef}/correct")]
        public async Task<IActionResult> Correct(string txnRef, [FromBody] CorrectClaimRequestDto dto)
        {
            var bid = await MyBusinessIdAsync();
            var t = await _claims.CorrectAsync(txnRef, ClaimActor.Merchant(UserId, bid), dto.CorrectBillAmount, dto.Reason);
            return OkData(await _claims.GetMerchantClaimAsync(bid, txnRef), $"Corrected to ₹{t.BillAmount:N2} — {t.Points:N0} points. The customer has been notified.");
        }

        [HttpPost("claims/{txnRef}/rollback")]
        public async Task<IActionResult> Rollback(string txnRef, [FromBody] RollbackClaimRequestDto dto)
        {
            var bid = await MyBusinessIdAsync();
            await _claims.RollbackAsync(txnRef, ClaimActor.Merchant(UserId, bid), dto.Reason);
            return OkData(await _claims.GetMerchantClaimAsync(bid, txnRef), "Claim rolled back. The customer has been notified.");
        }

        // ── dues, settlement, reports ───────────────────────────────────────────

        [HttpGet("reports")]
        public async Task<IActionResult> Reports([FromQuery] int days = 30) => OkData(await _merchants.GetReportAsync(await MyBusinessIdAsync(), days));

        [HttpGet("ledger")]
        public async Task<IActionResult> Ledger([FromQuery] int page = 1, [FromQuery] int pageSize = 30)
        {
            var (p, s) = Paging(page, pageSize);
            return OkData(await _merchants.GetLedgerAsync(await MyBusinessIdAsync(), p, s));
        }

        [HttpGet("settlements")]
        public async Task<IActionResult> Settlements() => OkData(await _merchants.GetSettlementsAsync(await MyBusinessIdAsync()));

        /// <summary>Step 1 — creates a Razorpay order for the full outstanding amount (app-only settlement).</summary>
        [HttpPost("settlements")]
        public async Task<IActionResult> CreateSettlement() =>
            OkData(await _merchants.CreateSettlementAsync(await MyBusinessIdAsync(), UserId), "Settlement order created. Complete the payment in Razorpay.");

        /// <summary>Step 2 — after Razorpay checkout succeeds; reactivates the merchant when limits are back in range.</summary>
        [HttpPost("settlements/verify")]
        public async Task<IActionResult> VerifySettlement([FromBody] VerifySettlementRequestDto dto) =>
            OkData(await _merchants.VerifySettlementAsync(await MyBusinessIdAsync(), dto), "Settlement successful. Thank you!");

        [HttpPost("settlements/fail")]
        public async Task<IActionResult> FailSettlement([FromBody] FailSettlementRequestDto dto)
        {
            await _merchants.FailSettlementAsync(await MyBusinessIdAsync(), dto.RazorpayOrderId);
            return Ok(ApiResponseDto.Ok("Payment marked as failed. You can try again."));
        }
    }
}
