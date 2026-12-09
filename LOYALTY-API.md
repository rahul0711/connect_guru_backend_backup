# Connect Guru — Loyalty & Rewards API (complete reference)

Built from **Connect_Guru_Visual_Project_Brief.pdf** on the tables of `Database/Migrations/004_loyalty_rewards.sql`.
Base URL: `https://api.connectguru.in` · all paths below start with `/api`.

**Contents**
1. [How the system works (the PDF in one page)](#1-how-the-system-works)
2. [Conventions — auth, response format, errors, references, time](#2-conventions)
3. [Business rules & settings](#3-business-rules--settings)
4. [Customer API — scan, claim, wallet](#4-customer-api) (11 endpoints)
5. [Rewards marketplace API](#5-rewards-marketplace-api) (7 endpoints)
6. [Merchant API — QR, review, dues, settlement, reports](#6-merchant-api) (15 endpoints)
7. [Support API](#7-support-api) (4 endpoints)
8. [Background job (time-based rules)](#8-background-job)
9. [Notifications sent](#9-notifications)
10. [Status values](#10-status-values)
11. [Admin web dashboard (no API needed)](#11-admin-web-dashboard)
12. [End-to-end examples from the PDF](#12-end-to-end-examples)

---

## 1. How the system works

```
Customer pays merchant directly (cash/UPI/card — CG is NOT a payment gateway)
   │
   ▼
Scans merchant QR in the CG app → enters bill amount → "Get Rewards"         POST /api/loyalty/claims
   │   points are shown immediately but LOCKED (48 h)
   ▼
Merchant reviews within 48 h: approve / correct amount / roll back           /api/loyalty/merchant/claims/...
   │   no action in 48 h → system auto-approves
   ▼
After the lock ends the points become AVAILABLE                               (background job)
   │   each batch of points expires 3 months after it was credited
   ▼
Customer redeems available points for listed rewards (closed loop)           POST /api/loyalty/redemptions

Meanwhile every claim adds "dues" to the merchant's account.
If dues reach the AMOUNT LIMIT or get older than the SETTLEMENT CYCLE → merchant becomes INACTIVE
(customers who scan see "Merchant inactive"). Merchant pays dues in the app (Razorpay) → ACTIVE again.
```

Who is who:

| PDF | In the system | Role in JWT |
|---|---|---|
| Customer | `Users` row | `User` (a `Business` user can also earn points at *other* merchants) |
| Merchant | `Businesses` row, enrolled in `MerchantLoyaltyAccounts` | `Business` (owner of the business) |
| Connect Guru | Admin web dashboard `/admin` | `Admin` |

---

## 2. Conventions

### Authentication
Same JWT as the rest of the app: `Authorization: Bearer <token>` from `POST /api/auth/login` or `/api/auth/login-otp`.

| Marked as | Meaning |
|---|---|
| 🌐 Public | No token needed (token optional) |
| 👤 Customer | Role `User` or `Business` |
| 🏪 Merchant | Role `Business`, and the caller must own a business **enrolled** in the rewards programme |

Missing / expired token → **401** (empty body). Wrong role → **403**.

### Response format
Every response uses the usual envelope:
```json
{ "success": true,  "message": "Success", "data": { ... } }
{ "success": false, "message": "Human-readable reason" }
```
JSON is **camelCase**. Validation errors are joined with ` | ` in `message`.
Send `Content-Type: application/json` on every POST/PATCH/DELETE that has a body (when all fields are optional, send `{}`).

### Status codes used
| Code | When |
|---|---|
| 200 / 201 | OK / created |
| 400 | Invalid input (amount out of range, missing reason, bad QR text, …) |
| 401 | Not logged in |
| 403 | Not allowed (e.g. claiming at your own business) |
| 404 | Not found **or not yours** (other people's claims/tickets are reported as not found) |
| 409 | Business rule refused it (merchant inactive, duplicate claim, window closed, not enough points, out of stock, …) |
| 429 | Too many (daily claim limit, open-ticket limit) |
| 502 | Payment gateway (Razorpay) temporarily unavailable |
| 500 | Unexpected — `message`: "An unexpected error occurred. Please try again." |

### References (what the app shows users)
| Ref | Example | Used in |
|---|---|---|
| Claim | `CG-261204-7K3P9Q` | `{txnRef}` in claim URLs (the numeric claim id from a notification also works) |
| Redemption | `RD-261204-QZ8M2A` | `{redemptionRef}` |
| Settlement | `ST-261204-W4PFPW` | settlement history |
| Support ticket | `TK-261205-H2N7XD` | `{ticketRef}` |

### Time
All timestamps are **India time** without a timezone suffix, e.g. `"2026-12-04T15:01:12"`. Treat as `+05:30`.

### Money & points
Money: decimal rupees (`1000.00`). Points: whole numbers (always rounded **down**).

### Paging
List endpoints with paging take `?page=1&pageSize=20` (pageSize 1–100) and return
`{ "items": [...], "page": 1, "pageSize": 20, "total": 57 }`.

---

## 3. Business rules & settings

### Settings (Admin → Loyalty settings, table `LoyaltySettings`)
| Setting | Default | PDF | Effect |
|---|---|---|---|
| PointLockHours | 48 | p.4 final | Points can't be redeemed during this time |
| MerchantActionWindowHours | 48 | p.4 final | Merchant can approve / correct / roll back within this time |
| AutoApproveAfterHours | 48 | p.4 | No action by then → auto-approved |
| PointExpiryMonths | 3 | p.6 final | Each batch expires this long after it was credited |
| ExpiryReminderDays | 7 | p.6 | "Expiring soon" reminder before expiry (also the "expiring soon" window in the wallet) |
| PointValueInRupees | 0.10 | p.10 *TBD* | Shown to customers; also used for dues when a rule has no commission |
| MinBillAmount | 1 | — | Smallest bill that earns points (a rule's own minimum overrides it) |
| MaxClaimsPerUserPerMerchantPerDay | 3 | p.10 fraud | Daily claim limit per customer per merchant |
| DefaultMerchantAmountLimit | 2000 | p.5 example | Default dues cap for newly enrolled merchants |
| DefaultSettlementCycleDays | 7 | p.5 example | Default settlement cycle |
| ScratchCardEnabled | 1 | p.6 | Scratch card with every claim |

Effective times (so the rules can never contradict each other):
- **Review window** = min(MerchantActionWindowHours, AutoApproveAfterHours)
- **Lock** = max(PointLockHours, review window) → points **never unlock while the merchant can still roll them back**.
- Each claim stores its own `lockUntil` and `actionDeadline` at creation, so later setting changes don't affect old claims.

### Reward formula (Admin → Reward rules, table `RewardRules`)
The most specific **active, currently valid** rule is used: **Company rule → Category rule → Global rule** (newest wins within a level).
```
points            = floor(billAmount × pointsPerRupee)          capped at maxPointsPerClaim (if set)
merchant dues     = billAmount × commissionPercent / 100         (if the rule has a commission)
                  = points × PointValueInRupees                  (if it doesn't)
```
Default rule (placeholder until the BRD decides): **20 points per ₹100** (`pointsPerRupee = 0.20`, so ₹1,000 → 200 points, as in the PDF) and **5 % commission**.

### Merchant limits (PDF p.5)
A merchant is **Inactive** when either is true:
- **Amount limit:** outstanding dues ≥ `amountLimit`
- **Date limit:** dues have been unpaid for longer than `settlementCycleDays` (counted from the oldest unsettled claim)

A claim is accepted while the merchant is Active (dues below the limit). If that claim pushes dues to/over the limit, the merchant becomes Inactive **after** it. Settlement (or a rollback/correction that lowers dues) brings it back to Active automatically. `Suspended` is set by an admin and is never changed automatically.

---

## 4. Customer API

### 4.1 `GET /api/loyalty/qr/preview?code=…` — what the customer sees after scanning 🌐
Call this right after the camera reads a QR, before showing the "Enter bill amount" screen.

| Query | Required | Rules |
|---|---|---|
| `code` | ✅ | The scanned text — the full `connectguru://reward?qr=…` payload or just the token. The system takes the trailing 16–64 characters of `[A-Za-z0-9_-]`. |

**Response `data`**
```json
{
  "businessId": 1, "businessName": "Cake Story", "city": "Vapi", "categories": "Bakery",
  "imageUrl": "/images/businesses/….jpg",
  "canEarn": true,
  "message": "Enter your bill amount and tap Get Rewards.",
  "pointsPer100Rupees": 20, "minBillAmount": 1, "lockHours": 48
}
```
`canEarn = false` with a `message` when: it's the caller's own business · the merchant isn't enrolled or the business isn't approved · merchant **Suspended** or **Inactive** ("Merchant inactive — rewards resume once the merchant settles with Connect Guru.") · no active reward rule.

**Errors:** 400 not a Connect Guru QR · 404 QR unknown or deactivated.

---

### 4.2 `POST /api/loyalty/claims` — "Get Rewards" 👤
**Body**
| Field | Type | Required | Rules |
|---|---|---|---|
| `qrCode` | string | ✅ | Scanned text (same as preview), max 300 |
| `billAmount` | number | ✅ | 0.01 – 10,00,000 (rounded to 2 decimals) |
| `billNumber` | string | | max 60 — if given, the same bill number can't be claimed twice at that merchant |
| `clientRequestId` | string | recommended | max 64 — a UUID generated **once per tap**. Retrying with the same id returns the same claim instead of creating a second one. |
| `deviceId` | string | | max 100 (stored for fraud review) |
| `latitude` / `longitude` | number | | −90…90 / −180…180 (stored for fraud review) |

```json
{ "qrCode": "connectguru://reward?qr=NHkLQ6fYYcW8cTBZA0TYTKG", "billAmount": 1000,
  "billNumber": "INV-77", "clientRequestId": "3f2b9c3e-8a1d-4c5e-9f0a-2b7d1e6c4a90" }
```

**Logic (one database transaction, merchant row locked so checks are race-free):**
1. Find the active QR → merchant; check business approved, enrolled, **Active**, an active rule exists, caller is not the owner.
2. Same `clientRequestId` already used by this customer → return that claim (no new points).
3. Bill ≥ minimum bill (rule's or global).
4. Fraud checks — **blocked** (nothing credited, a fraud flag is recorded):
   - more than *MaxClaimsPerUserPerMerchantPerDay* claims today at this merchant → **429**
   - same customer + merchant + same amount within **10 minutes** → **409** duplicate
   - same `billNumber` already claimed at this merchant → **409**
5. Points & dues per the formula (points must be ≥ 1).
6. Create the claim `Pending`, `lockUntil = now + lock`, `actionDeadline = now + review window`.
7. Create a **point batch** (Locked, unlocks at `lockUntil`, expires in 3 months) → wallet *locked* += points → points-history row "Credit".
8. Merchant dues += dues → merchant ledger row → limits re-checked (may become Inactive).
9. Scratch card (if enabled): bonus = random 1 … min(50, max(1, points/20)) — up to 5 % of the points — valid 7 days.
10. **Non-blocking** flag "AmountOutlier" when bill ≥ ₹25,000, or ≥ 5× the merchant's 90-day average (≥ 5 earlier claims and bill ≥ ₹2,000). Severity High at ≥ ₹1,00,000.
11. Notifications: customer "You earned N points 🎉", merchant owner "New reward claim to review", and "Rewards paused" if the merchant just hit a limit.

**Response 201** — `message`: "Congratulations! You received 200 points (locked for now)."; `data` = **Claim** object:
```json
{
  "txnRef": "CG-261204-7K3P9Q", "businessId": 1, "businessName": "Cake Story",
  "billAmount": 1000.00, "originalBillAmount": 1000.00, "billNumber": "INV-77", "billImageUrl": null,
  "points": 200, "originalPoints": 200, "status": "Pending",
  "claimedAt": "2026-12-04T15:01:12", "lockUntil": "2026-12-06T15:01:12", "actionDeadline": "2026-12-06T15:01:12",
  "isLocked": true, "canMerchantAct": true, "actionReason": null, "actionedAt": null,
  "scratchCard": { "scratchCardId": 12, "status": "Unscratched", "bonusPoints": null, "createdAt": "…", "expiresAt": "…" },
  "history": [ { "action": "Created", "newBillAmount": 1000.00, "newPoints": 200, "actorType": "Customer", "createdAt": "…" } ]
}
```
(`customerName`, `customerPhoneMasked`, `merchantLiability` are `null` for customers — merchant view only.)

**Errors:** 400 invalid QR / amount / below minimum / earns 0 points · 403 own business · 404 QR inactive · 409 merchant not enrolled / inactive / suspended / no rule / duplicate / bill number used / "This claim was already submitted." · 429 daily limit.

---

### 4.3 `GET /api/loyalty/claims?page=&pageSize=` — my claims 👤
Paged list (default 20) of Claim objects, newest first (without `history`).

### 4.4 `GET /api/loyalty/claims/{txnRef}` — claim detail 👤
`{txnRef}` = `CG-…` reference **or** the numeric id from a notification's `referenceId`. Returns the Claim with `history` (Created → Approved / Corrected / RolledBack / AutoApproved) and the `scratchCard`. 404 if it isn't the caller's claim.

### 4.5 `POST /api/loyalty/claims/{txnRef}/bill-image` — attach a bill photo 👤
`multipart/form-data`, field **`image`**: JPG/PNG/WEBP/GIF, max 5 MB (file content is checked, not just the extension).
Allowed only while the merchant can still act on the claim (`canMerchantAct = true`). Saved under `/images/bills/`. Returns the updated Claim.
**Errors:** 400 bad/too large image · 404 not yours or no longer changeable.

---

### 4.6 `GET /api/loyalty/wallet` — wallet screen (PDF p.6) 👤
```json
{
  "availablePoints": 2450, "lockedPoints": 350, "expiringSoonPoints": 200,
  "nextExpiryAt": "2027-02-01T10:15:00", "nextUnlockAt": "2026-12-06T15:01:12",
  "pointValueInRupees": 0.10, "availableValueInRupees": 245.00,
  "lifetimeEarned": 5200, "lifetimeRedeemed": 2300, "lifetimeExpired": 100, "lifetimeReversed": 350,
  "unscratchedCards": 1, "lockHours": 48, "expiryMonths": 3, "expiryReminderDays": 7
}
```
- **available** = redeemable now · **locked** = still inside the 48 h window
- **expiringSoon** = available points in batches expiring within *ExpiryReminderDays* days
- A wallet that doesn't exist yet returns zeros.

### 4.7 `GET /api/loyalty/wallet/history?page=&pageSize=` — recent transactions 👤
Paged (default 30), newest first. Every change to the wallet is one row:
```json
{ "entryType": "Credit", "title": "Purchase at Cake Story (locked until 6 Dec, 3:01 PM)", "points": 200,
  "availableAfter": 0, "lockedAfter": 200, "referenceType": "RewardTransaction", "reference": "CG-261204-7K3P9Q",
  "createdAt": "…" }
```
| entryType | points | Meaning |
|---|---|---|
| Credit | + | Purchase claim (locked) |
| Correction | ± | Merchant/admin changed the bill amount |
| Reversal | − | Claim rolled back (or its scratch bonus) |
| Unlock | + | Locked → available (`points` = amount moved) |
| Bonus | + | Scratch card |
| Adjustment | + | Goodwill points from Connect Guru |
| Redeem | − | Spent in the marketplace |
| Refund | + | Cancelled redemption |
| Expiry | − | Batch reached its 3-month expiry |

### 4.8 `GET /api/loyalty/scratch-cards` — my scratch cards 👤
Up to 100, unscratched first. `bonusPoints` is `null` until scratched.

### 4.9 `POST /api/loyalty/scratch-cards/{id}/scratch` — scratch it 👤
Reveals the bonus and credits it. The bonus stays **locked until the purchase's points unlock** (so a rolled-back fake claim can't keep its bonus). Calling it again returns the same result.
**Response:** card with `bonusPoints`, `message`: "You won 7 bonus points!"
**Errors:** 404 not yours · 409 expired / cancelled / its purchase was rolled back.

### 4.10 `POST /api/loyalty/devices` — register for push 👤
Body `{ "platform": "android" | "ios" | "web", "pushToken": "…" }` (max 255). Re-registering moves the token to the current user. *(Tokens are stored now; actual push sending needs Firebase credentials — in-app notifications already work.)*

### 4.11 `DELETE /api/loyalty/devices` — on logout 👤
Body `{ "pushToken": "…" }`.

---

## 5. Rewards marketplace API

### 5.1 `GET /api/loyalty/rewards/categories` 🌐
Active categories with a count of live rewards: Movie Tickets, Food & Dining, Gift Vouchers, Products & Merchandise, Lifestyle Services, Experiences.
```json
[ { "rewardCategoryId": 1, "name": "Movie Tickets", "iconUrl": null, "itemCount": 4 } ]
```

### 5.2 `GET /api/loyalty/rewards?categoryId=&maxPoints=&q=` 🌐
Live rewards only (active, category active, inside their date window), max 200, ordered by display order then points. `maxPoints` = "what can I afford" filter.

### 5.3 `GET /api/loyalty/rewards/{id}` 🌐
**Reward object**
```json
{
  "rewardItemId": 3, "rewardCategoryId": 1, "categoryName": "Movie Tickets",
  "title": "PVR movie voucher", "description": "…", "imageUrl": "/images/rewards/….jpg",
  "pointsCost": 1000, "mrpAmount": 250.00,
  "fulfilmentType": "VoucherCode", "needsDeliveryAddress": false,
  "remaining": 37, "inStock": true, "perUserLimit": 2, "validTo": "2027-03-31T23:59:00",
  "terms": "…", "partnerName": null
}
```
| fulfilmentType | What happens after redeeming |
|---|---|
| `VoucherCode` | Code (+PIN) given **instantly** — status `Fulfilled` |
| `Physical` | Needs delivery name/phone/address; team ships it — `Confirmed` → `Fulfilled` |
| `PartnerRedeem` | Redeemed at a partner merchant — `Confirmed` → `Fulfilled` |
| `Digital` | Sent by the team — `Confirmed` → `Fulfilled` |

`remaining`: `null` = unlimited; for voucher rewards = available codes (capped by stock if set).

### 5.4 `POST /api/loyalty/redemptions` — redeem points 👤
| Field | Required | Rules |
|---|---|---|
| `rewardItemId` | ✅ | ≥ 1 |
| `quantity` | | 1–10, default 1 |
| `deliveryName` / `deliveryPhone` / `deliveryAddress` | ✅ for `Physical` | max 150 / 20 / 500 |

**Logic (one transaction, wallet + reward locked):**
1. Reward must be live; stock and per-customer limit checked (cancelled redemptions don't count).
2. Total = pointsCost × quantity; must be ≤ **available** points (locked points can't be spent — PDF p.4).
3. Voucher rewards reserve the codes first (soonest-expiring codes first), so an empty pool fails before any points move.
4. Points are taken from the **soonest-expiring batches first** (so customers lose as little as possible to expiry); which batches paid is recorded for refunds.
5. Wallet available −= total → history "Redeem"; stock −= quantity; notification "Reward redeemed 🎉".

**Response 201** — **Redemption object**
```json
{
  "redemptionRef": "RD-261204-QZ8M2A", "rewardItemId": 3, "rewardTitle": "PVR movie voucher",
  "rewardImageUrl": "…", "fulfilmentType": "VoucherCode", "quantity": 1, "pointsSpent": 1000,
  "status": "Fulfilled", "canCancel": false,
  "deliveryName": null, "deliveryPhone": null, "deliveryAddress": null,
  "createdAt": "…", "fulfilledAt": "…", "cancelledAt": null, "cancelReason": null,
  "vouchers": [ { "code": "PVR-8F2K-91QZ", "pin": "4821", "expiresAt": null } ]
}
```
**Errors:** 400 missing delivery details / bad quantity · 404 reward not found · 409 not available / out of stock / "Only N left." / per-customer limit / "You need X available points — you have Y." / points just expired.

### 5.5 `GET /api/loyalty/redemptions` — my rewards 👤 (max 200, newest first, with voucher codes)
### 5.6 `GET /api/loyalty/redemptions/{redemptionRef}` 👤

### 5.7 `POST /api/loyalty/redemptions/{redemptionRef}/cancel` 👤
Body `{ "reason": "…" }` (reason optional, max 500 — send `{}` if none). Only while status is `Confirmed` (`canCancel = true`) — voucher codes already delivered can't be cancelled.
**Refund logic:** points go back into the **same batches** that paid; if one of those batches has expired meanwhile, those points come back in a new batch valid **30 days**. Voucher codes are voided, stock is restored, history row "Refund".
**Errors:** 404 · 409 already fulfilled / cancelled.

---

## 6. Merchant API
All 🏪: role `Business`; the business is the one the caller owns. Except `account`, every call returns **404** "Your business is not enrolled in Connect Guru rewards yet. Please contact Connect Guru." until an admin enrols the business (Admin → Merchants & dues → Enroll).

### 6.1 `GET /api/loyalty/merchant/account` — dues & status card
```json
{
  "businessId": 1, "businessName": "Cake Story",
  "loyaltyStatus": "Active",            // Active | Inactive | Suspended | NotEnrolled
  "inactiveReason": null,               // AmountLimit | DateLimit | Admin
  "statusMessage": "Active — ₹200.00 room left before your limit.",
  "outstandingAmount": 1800.00, "amountLimit": 2000.00, "roomLeft": 200.00,
  "settlementCycleDays": 7, "outstandingSince": "2026-12-01T11:00:00", "dueBy": "2026-12-08T11:00:00",
  "lastSettledAt": "2026-11-30T18:20:00", "pendingReviewCount": 3,
  "pointsPer100Rupees": 20, "commissionPercent": 5.00, "actionWindowHours": 48
}
```
This is exactly the PDF p.5 card ("Outstanding ₹1,800 / ₹2,000 limit · cycle 7 days · Active · only ₹200 room left"). 404 only if the business has never been enrolled.

### 6.2 QR codes (PDF p.9 "merchant profile and QR")
| Method & path | Body | Result |
|---|---|---|
| `GET /api/loyalty/merchant/qr-codes` | — | Active QR codes |
| `POST /api/loyalty/merchant/qr-codes` | `{ "label": "Counter 2" }` (label optional, max 100 — send `{}` for an automatic "Counter N") | **201** new QR (max 20 active) |
| `DELETE /api/loyalty/merchant/qr-codes/{qrCodeId}` | — | Deactivated — printed copies stop working immediately |

QR object: `{ "qrCodeId": 1, "label": "Main counter", "qrToken": "NHkLQ6fYYcW8cTBZA0TYTKG", "qrPayload": "connectguru://reward?qr=NHkLQ6fYYcW8cTBZA0TYTKG", "isActive": true, "createdAt": "…" }`
→ **Render `qrPayload` as the QR image.** The token is 24 random characters (not guessable). One QR is created automatically at enrolment. Admins can also print a poster from the dashboard.

### 6.3 `GET /api/loyalty/merchant/claims?status=&page=&pageSize=` — pending approvals
| status | Shows |
|---|---|
| `ToReview` | Everything the merchant can still act on (Pending / Approved / Corrected **inside** the window) — use this for the "Pending approvals" tab |
| `Pending`, `Approved`, `AutoApproved`, `Corrected`, `RolledBack`, `Rejected` | That status |
| *(empty)* | All |

Claim objects include merchant-only fields: `customerName`, `customerPhoneMasked` (e.g. `••••••3210`), `merchantLiability` (dues for this claim).

### 6.4 `GET /api/loyalty/merchant/claims/{txnRef}` — detail with history (ref or numeric id)

### 6.5 `POST /api/loyalty/merchant/claims/{txnRef}/approve`
Body `{ "note": "…" }` (note optional — send `{}` if none). Only a `Pending` claim inside the window. Approving does **not** unlock points early — they unlock at `lockUntil` (PDF: locked 48 h).

### 6.6 `POST /api/loyalty/merchant/claims/{txnRef}/correct` — fix a wrong amount (PDF p.8)
| Field | Required | Rules |
|---|---|---|
| `correctBillAmount` | ✅ | 0.01 – 10,00,000, different from the current amount |
| `reason` | ✅ | max 500 — shown to the customer |

**Logic:** allowed for `Pending` / `Approved` / `Corrected` claims, **inside the window**, while the points are still **locked**.
New points = floor(new amount × the **same rate used at claim time**) (rule changes since then don't matter), capped as before. Must be ≥ 1 point (otherwise use rollback). The batch, wallet (locked ± difference), points history ("Correction"), merchant dues (± difference, ledger "Correction") and limits are all updated together. The customer gets "Your reward points were corrected: ₹10,000 → ₹1,000. Points: 2,000 → 200 (1,800 reversed)."

### 6.7 `POST /api/loyalty/merchant/claims/{txnRef}/rollback`
Body `{ "reason": "…" }` (required, max 500). Same conditions as correct. All points reversed (batch → Reversed, history "Reversal"), the scratch card is cancelled (or its locked bonus reversed), the claim's dues are removed (ledger "Rollback") and limits re-checked — **a rollback can reactivate a merchant**. Customer is notified.

**Errors for 6.5–6.7:** 400 bad input · 404 not this merchant's claim · 409 "already rolled back/auto-approved…", "The review window for this claim has ended.", "These points are no longer locked…".

### 6.8 `GET /api/loyalty/merchant/reports?days=30` — reports & status (PDF p.9)
`days` 1–365.jjj
```json
{ "days": 30, "claims": 42, "uniqueCustomers": 31, "billTotal": 58200.00, "pointsIssued": 11640,
  "duesAdded": 2910.00, "corrected": 2, "rolledBack": 1, "pendingReview": 3, "repeatCustomers": 9,
  "daily": [ { "date": "2026-11-06", "claims": 1, "billTotal": 1200.00, "points": 240 } ] }
```
(`billTotal` excludes rolled-back claims; `daily` has one row per day, zeros included.)

### 6.9 `GET /api/loyalty/merchant/ledger?page=&pageSize=` — dues statement
Every change to the dues with the running balance:
`{ "entryType": "Liability" | "Correction" | "Rollback" | "Settlement", "amount": 50.00, "balanceAfter": 1800.00, "reference": "CG-…" | "ST-…", "note": "…", "createdAt": "…" }` (+ increases dues, − reduces).

### 6.10 Settlement — app only, no offline collection (PDF p.5)

**Step 1 — `POST /api/loyalty/merchant/settlements`** (no body)
Creates a Razorpay order for the **full outstanding amount** (computed on the server — the app never sends an amount).
```json
{ "settlementRef": "ST-261204-W4PFPW", "razorpayOrderId": "order_U7v94hDaCDuimd", "razorpayKeyId": "rzp_…",
  "amount": 1800.00, "amountInPaise": 180000, "currency": "INR", "transactionCount": 36 }
```
→ open Razorpay Checkout with `razorpayKeyId`, `razorpayOrderId`, `amountInPaise` (same as plan payments).
Tapping "Pay" again within 30 minutes for the same amount returns the **same** open order (prevents paying twice).
**Errors:** 409 "Nothing to settle" / dues below ₹1 · 502 "The payment gateway is busy right now…".

**Step 2 — `POST /api/loyalty/merchant/settlements/verify`**
Body `{ "razorpayOrderId": "…", "razorpayPaymentId": "…", "razorpaySignature": "…" }` (all required — from Razorpay's success callback).
**Logic:** signature verified on the server (HMAC with the secret key). On success: settlement `Paid`; all unsettled claims up to the order time are linked to it; dues −= amount (ledger "Settlement"); `lastSettledAt` set; limits re-checked → **merchant reactivated**; notifications "Settlement received ✅" and "Rewards active". Calling verify again for a paid order just returns it (safe to retry).
**Errors:** 400 "Payment verification failed." (settlement marked Failed) · 404 order not found · 409 order already failed/cancelled.

**Step 2b — `POST /api/loyalty/merchant/settlements/fail`**
Body `{ "razorpayOrderId": "…", "reason": "…" }` — call when Checkout is dismissed/fails. Marks it Failed so the merchant can try again. (Unpaid orders are also cancelled automatically after 24 h.)

**`GET /api/loyalty/merchant/settlements`** — history (max 200):
`{ "settlementRef", "amount", "transactionCount", "status": "Created|Paid|Failed|Cancelled", "razorpayOrderId", "razorpayPaymentId", "periodFrom", "periodTo", "paidAt", "createdAt" }`

---

## 7. Support API
Customers **and** merchants (👤). FAQ and chatbot are on hold.

### 7.1 `POST /api/support/tickets`
| Field | Required | Rules |
|---|---|---|
| `subject` | ✅ | max 200 |
| `message` | ✅ | max 4000 |
| `category` | | `Points` · `Rollback` · `Redemption` · `Settlement` · `Account` · `General` (default) |
| `txnRef` | | a claim of yours (or of your business) — links the ticket to it |
| `redemptionRef` | | one of your redemptions |
| `asMerchant` | | `true` when a business owner raises it for their business |

Max **10 open** tickets per person (429). **201** returns the ticket with its first message.

### 7.2 `GET /api/support/tickets` — mine (max 100, recently updated first)
### 7.3 `GET /api/support/tickets/{ticketRef}` — with the conversation
### 7.4 `POST /api/support/tickets/{ticketRef}/messages` — reply
Body `{ "message": "…" }`. A reply re-opens a `Resolved` ticket; `Closed` tickets can't be replied to (409 — open a new one).

**Ticket object**
```json
{ "ticketRef": "TK-261205-H2N7XD", "category": "Points", "subject": "Points reduced", "status": "Open",
  "priority": "Normal", "txnRef": "CG-…", "redemptionRef": null, "businessName": null, "messageCount": 2,
  "createdAt": "…", "updatedAt": "…", "closedAt": null,
  "messages": [ { "senderType": "Customer", "senderName": "Jay", "message": "…", "isMine": true, "createdAt": "…" },
                { "senderType": "Admin", "senderName": "Connect Guru Support", "message": "…", "isMine": false, "createdAt": "…" } ] }
```

---

## 8. Background job
Runs inside the API every **60 seconds** (`Loyalty:JobIntervalSeconds`; disable with `Loyalty:JobsEnabled=false`). Every step is safe to repeat.

| Step | Rule (PDF) | What it does |
|---|---|---|
| Auto-approve | p.4 | `Pending` claims past `actionDeadline` → `AutoApproved` (history row by "System") |
| Unlock | p.4, p.6 | Locked batches past `unlockAt` → Available; wallet locked → available; history "Unlock"; notification "N points are ready to use ✅" |
| Expire | p.6 | Batches past `expiresAt` → Expired; remaining points removed; history "Expiry"; notification |
| Reminders | p.6 | Once per batch, *ExpiryReminderDays* before expiry: "N points expire soon ⏳" |
| Merchant limits | p.5 | Re-checks amount and date limits → Inactive / Active + notification to the owner |
| Housekeeping | — | Expires old scratch cards (7 days) and voucher codes; cancels unpaid settlement orders after 24 h |

---

## 9. Notifications
Delivered through the existing `GET /api/notifications` (in-app). `referenceId` is numeric.

| type | To | Open in the app |
|---|---|---|
| `PointsEarned` | customer | claim detail (`GET /api/loyalty/claims/{referenceId}`) |
| `PointsCorrected` / `PointsReversed` | customer | claim detail |
| `PointsAvailable` / `PointsExpiring` / `PointsExpired` / `PointsBonus` | customer | wallet |
| `Redemption` | customer | My rewards |
| `SupportReply` | customer / merchant | My tickets |
| `RewardClaim` | merchant owner | merchant claim detail (`/api/loyalty/merchant/claims/{referenceId}`) |
| `MerchantInactive` / `MerchantReactivated` / `MerchantEnrolled` | merchant owner | merchant rewards dashboard |
| `Settlement` | merchant owner | settlement history |

---

## 10. Status values

| Thing | Values |
|---|---|
| Claim | `Pending` → `Approved` (merchant) / `Corrected` / `RolledBack` / `AutoApproved` (system) |
| Point batch | `Locked` → `Available` → `Consumed` · or `Reversed` · or `Expired` |
| Merchant | `Active` · `Inactive` (reason `AmountLimit` / `DateLimit`) · `Suspended` (admin) |
| Redemption | `Confirmed` → `Fulfilled` · or `Cancelled` |
| Settlement | `Created` → `Paid` · or `Failed` / `Cancelled` |
| Scratch card | `Unscratched` → `Scratched` · or `Expired` / `Cancelled` |
| Ticket | `Open` → `InProgress` → `Resolved` → `Closed` |

---

## 11. Admin web dashboard
Connect Guru's side (PDF p.9 "CG Admin Panel") is in the web dashboard at `https://api.connectguru.in/admin` (Admin login) — no mobile API needed:

| PDF item | Page |
|---|---|
| Merchant onboarding | **Merchants & dues** — enrol approved companies, set amount limit & cycle, suspend/lift, QR codes + printable poster, dues statement, status history, unenrol |
| Reward formula management | **Reward rules** — global / category / company rules, points per ₹100, commission, min bill, max points, validity |
| Settlement controls | **Merchants & dues**, **Settlements** |
| Transaction audit | **Reward claims** — every claim with its full timeline; admin can approve / correct / roll back inside the window |
| Marketplace management | **Rewards marketplace** (categories, rewards, images, stock, voucher codes) and **Redemptions** (fulfil / cancel & refund) |
| Analytics & fraud monitoring | **Rewards overview**, **Fraud monitor**, **Audit log** |
| Support | **Support tickets** (reply, status, priority) · **Wallets** + customer page (goodwill points) · **Loyalty settings** |

---

## 12. End-to-end examples

### A. Jay buys a ₹1,000 cake at Cake Story (PDF p.3–4)
1. App scans QR → `GET /api/loyalty/qr/preview?code=…` → `canEarn: true`, 20 pts / ₹100.
2. Jay enters 1000 → `POST /api/loyalty/claims` → **200 points, locked until +48 h**, scratch card.
3. Cake Story sees it in `GET /api/loyalty/merchant/claims?status=ToReview` → approves (or does nothing).
4. 48 h later the job auto-approves (if needed) and unlocks → wallet available = 200.
5. Jay redeems → `POST /api/loyalty/redemptions`.

### B. Wrong amount (PDF p.8)
Jay typed ₹10,000 → 2,000 locked points. Cake Story calls
`POST /api/loyalty/merchant/claims/CG-…/correct` `{ "correctBillAmount": 1000, "reason": "Extra zero" }`
→ claim 200 points, 1,800 reversed, dues recalculated, Jay notified, history keeps both values.

### C. Merchant hits the limit and settles (PDF p.5)
Dues reach ₹2,000 → merchant **Inactive (AmountLimit)** → customers scanning see "Merchant inactive" and claims return 409.
Merchant app: `POST /api/loyalty/merchant/settlements` → Razorpay Checkout → `POST …/settlements/verify` → dues ₹0 → **Active** again.

### D. Points expiring (PDF p.6)
A batch credited on 1 Sep expires 1 Dec. On 24 Nov (7 days before) Jay gets "N points expire soon ⏳"; on 1 Dec unspent points are removed (history "Expiry").

---

*Placeholders to replace once the BRD is final (PDF p.10): point formula (20 pts / ₹100), commission (5 %), point value (₹0.10). Change them in Admin → Reward rules / Loyalty settings — no code change needed.*
