# Connect Guru — Admin API (for the mobile admin app)

Every feature of the admin web dashboard (`https://api.connectguru.in/admin`) is available as a JSON API listed here.
The mobile admin app can show the same screens and do the same actions with the same rules, notifications and audit log,
because these APIs call exactly the same backend code as the web pages.

> **How to use this document:** paste it into the mobile project as the API reference. Each endpoint says **what it is for**,
> **what to send**, **what comes back** and **which screen/button it belongs to**. Section 0 explains the rules that apply to all of them.

---

## 0. Rules that apply to every endpoint

### 0.1 Base URL
```
https://api.connectguru.in
```

### 0.2 Login (get the token)
`POST /api/Auth/login`

```json
{ "email": "admin@example.com", "password": "••••••" }
```
`email` can also be the phone number.

Response:
```json
{
  "success": true,
  "message": "Login successful.",
  "data": { "token": "eyJhbGciOi…", "userId": 2, "fullName": "Meet Patel", "email": "…", "role": "Admin", "expiresAt": "2026-12-14T10:00:00Z" }
}
```
- Only let the user into the admin app if `data.role == "Admin"`. Otherwise show "This account is not an admin".
- Send the token on **every** call below:
  `Authorization: Bearer <token>`
- When the token expires (`expiresAt`), or any call returns **401**, send the user back to the login screen.

### 0.3 Response envelope (always the same)
```json
{ "success": true,  "message": "Human-readable text", "data": { … } }
{ "success": false, "message": "What went wrong, ready to show to the admin" }
```
- **Show `message` to the admin** after every action (toast or snackbar). The messages are written for people, e.g.
  "Claim CG-261207-ATP3RB approved." or "Only approved companies can join the rewards programme."
- Actions that only change something return `data: null` or no `data`. Reload the screen afterwards.

### 0.4 HTTP status codes
| Code | Meaning | What the app should do |
|---|---|---|
| 200 | OK | Show `message` and refresh |
| 400 | Invalid input, e.g. missing reason or value out of range | Show `message` next to the form |
| 401 | Not logged in or token expired | Go to login |
| 403 | Logged in, but not an Admin | Show "Admin only" and log out |
| 404 | Not found | Show `message` and go back |
| 409 | Not allowed in the current state, e.g. "already approved" or "already enrolled" | Show `message` and refresh |
| 500 | Server problem | Show `message` ("An unexpected error occurred…") |

### 0.5 Lists, paging and counts
Lists come in one of two shapes. Both have the same paging fields:

**Shape A** (customers, companies, requirements, responses, inquiries, reviews, payments). The page is inside `result`:
```json
{
  "result": { "items": [ … ], "total": 57, "page": 1, "pageSize": 24, "totalPages": 3, "from": 1, "to": 24 },
  "statusCounts": { "Pending": 4, "Approved": 50, "": 57 }
}
```

**Shape B** (everything under `/loyalty` and `/support`). The page is at the top of `data`:
```json
{ "items": [ … ], "total": 12, "page": 1, "pageSize": 25, "totalPages": 1, "counts": { "Open": 3, "": 12 } }
```

- Query parameters: `page` (starts at 1) and `pageSize` (1–100; the default is noted per endpoint).
- In every `…Counts` / `counts` object, the key `""` (empty string) is **the total for "All"**. Use it for the "All" filter tab;
  use the other keys as badge numbers on each status tab.
- `q` is always a free-text search (names, phone, email, references…).

### 0.6 Data formats
- JSON property names are **camelCase**.
- Dates are ISO strings in Indian time (server time), e.g. `"2026-12-07T12:20:34"`.
- Money is a number in rupees (`999.00`). Points are whole numbers.
- Image fields hold a path like `/images/businesses/abc.png`. Show it as `https://api.connectguru.in` + path.
- Image uploads use `multipart/form-data`: JPG, PNG, WEBP or GIF, maximum 5 MB each.

---

## 1. Dashboard

### 1.1 `GET /api/admin/dashboard` — Home screen
Everything for the admin home screen in one call.

**Response `data`:**
| Field | What it is |
|---|---|
| `overview.customers`, `businessOwners`, `totalUsers` | User totals |
| `overview.newUsers7` / `newUsersPrev7` | New users in the last 7 days / the 7 days before. Use the pair for a ▲▼ trend |
| `overview.businesses`, `pendingBusinesses`, `newBusinesses7`, `newBusinessesPrev7` | Company totals |
| `overview.demands`, `openDemands`, `newDemands7`, `newDemandsPrev7` | Requirement totals |
| `overview.responses`, `acceptedResponses`, `inquiries`, `reviews`, `averageRating` | Engagement |
| `overview.revenueTotal`, `revenueThisMonth`, `revenueLastMonth`, `activePaidSubscriptions` | Money (₹) |
| `overview.businessStatus` | `{ "Approved": 40, "Pending": 3, … }` |
| `overview.daily[]` | 30-day chart: `{ date, users, businesses, demands, … }` |
| `overview.revenueByMonth[]` | `{ label: "Dec", amount, count }` |
| `overview.topCategories[]`, `pendingList[]`, `activity[]`, `latestDemands[]`, `topBusinesses[]` | Cards on the home screen |
| `overview.missingTables[]` | Database tables that are missing (normally empty) |
| `pendingCompanies` | Badge for the "Companies" menu item (waiting for approval) |
| `loyaltyBadges` | `{ toReview, openFraud, toFulfil, openTickets }`: badges for Reward claims, Fraud monitor, Redemptions and Support. `null` if loyalty isn't installed |

### 1.2 `GET /api/admin/activity` — Live activity feed
| Query | Type | Notes |
|---|---|---|
| `kind` | string, optional | One of `signup, business, demand, response, review, inquiry, payment, comment, follow`. Leave it out for everything |
| `page`, `pageSize` | int | Default size 40 |

**Response `data`:** `{ kinds: [...all kinds for the filter chips...], kind, page, hasMore, items: [ { kind, userId, userName, businessId, businessName, refId, refText, at } ] }`
Use `hasMore` for "load more". `refId` is the id of the thing (demand, review…) so you can open it.

### 1.3 `GET /api/admin/search?q=bakery` — Global search
**Response `data`:** `{ query, users: [UserRow], businesses: [BusinessRow], demands: [DemandCard] }`. The row shapes are in section 2.

---

## 2. Customers (all users)

**UserRow** = `{ userId, fullName, email, phoneNumber, city, state, role ("User"|"Business"|"Admin"), status ("Active"|"Inactive"), createdAt, demandCount, businessId, businessName }`

### 2.1 `GET /api/admin/customers` — Customer list
| Query | Notes |
|---|---|
| `q` | Name, email or phone |
| `role` | `User`, `Business`, `Admin` |
| `status` | `Active`, `Inactive` |
| `sort` | `newest` (default), `oldest`, `name` |
| `page`, `pageSize` | Default size 24 |

**Response `data`:** Shape A with `result.items: [UserRow]` and `roleCounts: { "User": 120, "Business": 40, "Admin": 2, "": 162 }`.

### 2.2 `GET /api/admin/customers/{userId}` — Customer profile
**Response `data`:**
- `detail.user`: a UserRow
- `detail.address`, `pincode`, `country`, `gender`, `dateOfBirth`, `updatedAt`
- `detail.passwordIsLegacy`: true if the password is still an old encrypted one, which converts on next login
- `detail.isOtpAccount`: true if the user signed up with OTP only
- `detail.ownedBusiness`: a BusinessRow, or null
- `detail.demands[]`, `responsesReceived[]`, `reviews[]`, `inquiries[]`, `following[]`, `saved[]`, `comments[]`, `likesGiven`
- `loyalty`: the **Rewards wallet tab**, or `null` if loyalty isn't installed:
  `{ wallet: { availablePoints, lockedPoints, lifetimeEarned, lifetimeRedeemed, lifetimeExpired, lifetimeReversed }, ledger: [...], claims: [...], redemptions: [...], openFlags }`

### 2.3 `PATCH /api/admin/customers/{userId}/status` — Activate / deactivate
```json
{ "status": "Inactive" }
```
`"Active"` or `"Inactive"`. An inactive user can't log in. You can't deactivate yourself (400).

### 2.4 `PATCH /api/admin/customers/{userId}/password` — Set a new password
```json
{ "newPassword": "NewPass99" }
```
At least 6 characters. The user can log in with it straight away.

---

## 3. Companies (businesses / shops / vendors)

**BusinessRow** = `{ businessId, businessName, ownerUserId, ownerName, email, phoneNumber, city, state, status, description, categories (comma text), coverImage, rating, reviewCount, responseCount, followerCount, inquiryCount, viewCount, planName, planPrice, isPro, createdAt }`

### 3.1 `GET /api/admin/companies` — Company list
| Query | Notes |
|---|---|
| `q` | Name, owner, phone, city |
| `status` | `Pending`, `Approved`, `Rejected`, `Suspended` |
| `categoryId` | From `categories[]` in the response |
| `plan` | `pro` (paid plan) or `free` |
| `sort` | `newest` (default), `oldest`, `name`, `rating`, `responses` |
| `page`, `pageSize` | Default size 24 |

**Response `data`:** Shape A with `result.items: [BusinessRow]`, `statusCounts`, and `categories: [{ id, name }]` (for the filter).

### 3.2 `GET /api/admin/companies/{businessId}` — Company profile
**Response `data`:**
- `detail.business`: full record (address, lat/long, website, whatsAppNumber, openingTime, closingTime, workingDays, status, rejectionReason, approvedAt…)
- `detail.row`: a BusinessRow with the counts
- `detail.images[]`, `services[]`, products, reviews, responses, followers, subscriptions…
- `loyalty`: the **Rewards card**. `null` if the company is not enrolled or loyalty isn't installed. Same shape as 9.2:
  `{ account, effectiveRule, pointsPer100Rupees, qrCodes[], recentClaims[], settlements[], ledger[], statusHistory[], pendingReview }`

### 3.3 Approve / reject / suspend (these endpoints already existed)
| Button | Call | Body |
|---|---|---|
| Approve | `PATCH /api/Businesses/admin/{businessId}/approve` | none |
| Reject | `PATCH /api/Businesses/admin/{businessId}/reject` | `{ "rejectionReason": "Documents unclear" }` (required, max 500) |
| Suspend | `PATCH /api/Businesses/admin/{businessId}/suspend` | none |

The owner gets an in-app notification for each. Approved companies appear in the app; suspended ones are hidden.

Other older company endpoints still work: `GET /api/Businesses/admin/all?status=`, `GET /api/Businesses/admin/pending`, `GET /api/Businesses/admin/{id}`.

---

## 4. Requirements (customer posts / demands)

**DemandCard** = `{ demandId, title, description, userId, userName, categoryId, categoryName, city, state, budget, status, createdAt, coverImage, imageCount, responseCount, likeCount, commentCount, viewCount }`

### 4.1 `GET /api/admin/requirements` — List
| Query | Notes |
|---|---|
| `q` | Title, description, customer |
| `status` | `Open`, `Closed`, `Cancelled` |
| `categoryId` | Category filter |
| `sort` | `newest` (default), `oldest`, `responses`, `budget`, `popular` |
| `page`, `pageSize` | Default size 24 |

**Response `data`:** Shape A with `result.items: [DemandCard]`, `statusCounts`, `categories: [{id, name}]`.

### 4.2 `GET /api/admin/requirements/{demandId}` — Detail
**Response `data`:** `{ demand: DemandCard, address, country, pincode, updatedAt, customerPhone, customerEmail, images: ["/images/demands/…"], responses: [ResponseRow], comments: [ { commentId, userId, userName, comment, createdAt, … } ], likes: [...], viewedBy: [...] }`

### 4.3 `PATCH /api/admin/requirements/{demandId}/status` — Open / close / cancel
```json
{ "status": "Closed" }
```
`"Open"`, `"Closed"` or `"Cancelled"`.

### 4.4 `DELETE /api/admin/comments/{commentId}` — Remove a comment
Hides the comment from the app (the "remove" button next to each comment).

---

## 5. Responses, inquiries, reviews

### 5.1 `GET /api/admin/responses` — Company replies to requirements
Query: `q`, `status` (`Pending`, `Accepted`, `Rejected`…), `page`, `pageSize`.
**`data`:** Shape A. Each item is a ResponseRow: `{ responseId, demandId, demandTitle, customerId, customerName, businessId, businessName, message, status, createdAt }`. Also `statusCounts`.

### 5.2 `GET /api/admin/inquiries` — Customer enquiries to companies
Query: `q`, `status`, `page`, `pageSize`.
**`data`:** Shape A. Each item: `{ inquiryId, businessId, businessName, userId, userName, userPhone, message, status, createdAt }`. Also `statusCounts` and `available` (false = the feature's table isn't installed).

### 5.3 `GET /api/admin/reviews` — Reviews
Query: `q`, `rating` (1–5), `page`, `pageSize`.
**`data`:** Shape A. Each item: `{ reviewId, businessId, businessName, userId, userName, rating, comment, createdAt }`. Also `ratingBreakdown: { "5": 10, "4": 3, … }` (for star bars) and `available`.

### 5.4 `DELETE /api/admin/reviews/{reviewId}` — Delete a review
The company's rating is recalculated automatically.

---

## 6. Payments and subscriptions

### 6.1 `GET /api/admin/payments/overview` — Payments screen
Query: `q`, `status` (`Success`, `Failed`, `Pending`…), `page`, `pageSize`.
**`data`:**
| Field | What it is |
|---|---|
| `payments` | Shape A page of `{ paymentId, businessId, businessName, planName, amount, currency, status, orderId, paymentIdFromGateway, paidAt, createdAt }` |
| `activeSubscriptions[]` | `{ subscriptionId, businessId, businessName, planName, price, startDate, endDate, status }` |
| `revenueTotal`, `revenueThisMonth` | ₹ |
| `successCount`, `failedCount`, `pendingCount` | For the status tabs |
| `revenueByMonth[]` | `{ label, amount, count }` for the chart |
| `planMix` | `{ "Free": 40, "Pro": 6 }` |

Older plain lists still work: `GET /api/admin/payments` and `GET /api/admin/subscriptions`.

---

## 7. Categories (company categories)

### 7.1 `GET /api/admin/categories/stats` — Category list with usage
**`data`:** `[ { categoryId, name, description, imageUrl, isActive, businessCount, approvedCount, demandCount, openDemandCount } ]`, hidden categories included.

### 7.2 Create / edit / hide / delete (these endpoints already existed)
| Button | Call | Body |
|---|---|---|
| Add | `POST /api/Categories` | **multipart**: `CategoryName` (required, max 150), `Description` (max 500), `Image` (file, optional) |
| Edit | `PATCH /api/Categories/{id}` | **multipart**: `CategoryName` (required), `Description`, `Image` (a new file replaces the old one) |
| Show / hide | `PATCH /api/Categories/{id}/status` | `{ "isActive": false }` |
| Delete | `DELETE /api/Categories/{id}` | none. Refused (409) while it is in use; hide it instead |

---

## 8. Advertisements and subscription plans

### 8.1 Advertisements (these endpoints already existed)
| Action | Call | Body |
|---|---|---|
| List (all, incl. hidden) | `GET /api/Advertisements/admin/all?placement=Home` | `placement` is optional |
| Create | `POST /api/Advertisements` | **multipart**: `Title` (required, max 200), `Placement` (`Home`, `Business` or `Sidebar`), `TargetUrl`, `DisplayOrder`, `IsActive`, `StartDate`, `EndDate`, `Image` (**required** banner) |
| Edit | `PATCH /api/Advertisements/{id}` | **multipart**: any of the fields above. `ClearSchedule=true` removes the start/end dates. `Image` replaces the banner |
| Show / hide | `PATCH /api/Advertisements/{id}/status` | `{ "isActive": true }` |
| Delete | `DELETE /api/Advertisements/{id}` | none |

### 8.2 `GET /api/admin/plans` — All plans (incl. hidden) with features and subscribers (**new**)
**`data`:** `[ { plan: { planId, planName, price, durationInDays, description, isActive, createdAt, updatedAt }, features: [ { planFeatureId, planId, featureName, featureValue } ], activeSubscribers, totalSubscribers } ]`

### 8.3 Plan create / edit / features (these endpoints already existed)
| Action | Call | Body |
|---|---|---|
| Create plan | `POST /api/Plans` | `{ "planName": "Pro", "price": 999, "durationInDays": 30, "description": "…" }` |
| Edit plan | `PATCH /api/Plans/{id}` | Any of the same fields |
| Show / hide | `PATCH /api/Plans/{id}/status` | `{ "isActive": false }` |
| Delete plan | `DELETE /api/Plans/{id}` | none. Refused (409) while it is in use; hide it instead |
| Add feature | `POST /api/Plans/{id}/features` | `{ "featureName": "Respond to requirements", "featureValue": "Unlimited" }` |
| Edit feature | `PATCH /api/Plans/features/{featureId}` | same body |
| Delete feature | `DELETE /api/Plans/features/{featureId}` | none |

---

## 9. Loyalty & Rewards

How the programme works (for context):
1. The customer scans the shop's QR and enters the bill amount, which creates a **claim**.
2. Points = bill × the **reward rule** (default 20 points per ₹100).
3. The points are **locked** for the review window (48 h by default). During that window the shop or the admin can **approve**, **correct** or **roll back** the claim. With no action it **auto-approves**.
4. After the lock ends, the points become **available**. The customer spends them in the **rewards marketplace**, which creates a **redemption**.
5. Each claim makes the shop owe Connect Guru a commission (**dues**). At the **amount limit** or the **settlement cycle** date, rewards at that shop pause until the shop **settles** (pays online).

### 9.1 `GET /api/admin/loyalty/overview` — Rewards overview screen
**`data`:**
- Points: `pointsIssued`, `pointsLocked`, `pointsAvailable`, `pointsRedeemed`, `pointsExpired`, `pointsReversed`, `customersWithPoints`
- Claims: `claimsToday`, `claims7`, `claims30`, `billTotal30` (₹), `pendingReview`, `rolledBack30`, `corrected30`
- Merchants: `merchantsEnrolled`, `merchantsActive`, `merchantsInactive`, `merchantsSuspended`, `totalOutstanding` (₹), `settled30` (₹)
- To-do counts: `openFraudFlags`, `redemptionsToFulfil`, `openTickets`, `liveRewards`
- `pointValue`: ₹ value of 1 point (e.g. 0.10)
- `daily[]`: 30-day chart `{ date, credited, redeemed, claims }`
- `recentClaims[]`: Claim objects (9.3)
- `atRiskMerchants[]`: shops close to their dues limit

### 9.2 `GET /api/admin/loyalty/badges` — Menu badge numbers
**`data`:** `{ toReview, openFraud, toFulfil, openTickets }`. Cheap to call; refresh it when the menu opens.

### 9.3 Claims (transaction audit)

**Claim object** = `{ rewardTransactionId, txnRef ("CG-261207-ATP3RB"), userId, customerName, customerPhone, businessId, businessName, qrCodeId, billAmount, originalBillAmount, billNumber, billImageUrl, points, originalPoints, rewardRuleId, pointsPerRupeeApplied, commissionPercentApplied, merchantLiability (₹ the shop owes), status, claimedAt, lockUntil (points unlock), actionDeadline (last moment to approve/correct/roll back), actionedAt, actionedByUserId, actionReason, autoApprovedAt, merchantSettlementId, deviceId, ipAddress }`

Claim `status` values: `Pending`, `Approved`, `AutoApproved`, `Corrected`, `RolledBack`, `Rejected`.

#### `GET /api/admin/loyalty/claims` — Claim list
| Query | Notes |
|---|---|
| `status` | One of the statuses above, or `ToReview` (still inside the review window: the "needs attention" tab) |
| `businessId` | Only claims at one shop |
| `q` | Reference, customer name or phone, shop |
| `flagged` | `true` = only claims with fraud flags |
| `page`, `pageSize` | Default size 25 |

**`data`:** Shape B, `items: [Claim]`, `counts: { "Approved": 4, "RolledBack": 1, "ToReview": 2, "": 9 }`.

#### `GET /api/admin/loyalty/claims/{txnRef}` — Claim detail
`txnRef` = the CG-reference **or** the numeric `rewardTransactionId`.
**`data`:** `{ txn: Claim, history: [ { action, oldBillAmount, newBillAmount, oldPoints, newPoints, actorName, actorType, reason, createdAt } ], batch: {points batch: pointsRemaining, unlocksAt, expiresAt…}, card: {scratch card or null}, flags: [fraud flags], ruleName, settlementRef }`

#### Claim actions
Allowed only before `actionDeadline`; after that you get 409. Each one notifies the customer.

| Button | Call | Body |
|---|---|---|
| Approve | `POST /api/admin/loyalty/claims/{txnRef}/approve` | `{ "reason": "Bill checked" }`, **optional**. Can be sent with no body |
| Correct the amount | `POST /api/admin/loyalty/claims/{txnRef}/correct` | `{ "correctBillAmount": 800, "reason": "Bill was ₹800" }`, both **required**. Points are recalculated |
| Roll back | `POST /api/admin/loyalty/claims/{txnRef}/rollback` | `{ "reason": "Fake bill" }`, **required**. The points are removed |

**`data`:** the updated Claim. `message` e.g. "Corrected to ₹800.00 — 160 points. The customer was notified."
Notes: a claim that is already corrected counts as approved, so approving it again gives 409. A rolled-back claim can't be changed.

### 9.4 Merchants (shops in the rewards programme)

**Merchant account** = `{ businessId, businessName, ownerUserId, businessStatus, isEnrolled, amountLimit (₹ dues limit), settlementCycleDays, outstandingAmount (₹ owed now), outstandingSince, dueBy, roomLeft (₹ before the limit), loyaltyStatus ("Active"|"Inactive"|"Suspended"), inactiveReason ("AmountLimit"|"DateLimit"|"Admin"), inactiveSince, lastSettledAt, createdAt }`

#### `GET /api/admin/loyalty/merchants` — Merchants & dues screen
Query: `status` (`Active`, `Inactive`, `Suspended`), `q`.
**`data`:**
- `merchants[]`: `{ account: Merchant account, pendingReview, claims30, lastClaimAt, city }`. Not paged; sorted with problems first
- `enrollable[]`: `{ businessId, businessName, city }`: approved companies **not yet enrolled** (the "Enrol" picker)
- `defaults`: `{ amountLimit, settlementCycleDays }`: pre-fill values for the enrol form

#### `GET /api/admin/loyalty/merchants/{businessId}` — Merchant detail
**`data`:** `{ account, effectiveRule (the rule this shop earns with), pointsPer100Rupees, pendingReview, qrCodes: [ { qrCodeId, label, qrToken, qrPayload, isActive, createdAt, revokedAt } ], recentClaims[], settlements[], ledger[], statusHistory[] }`
- **To show or print a QR:** draw a QR image from **`qrPayload`** (e.g. `connectguru://reward?qr=Ao4TTVal…`) with any QR library. Print the shop name under it.
- 404 if the company was never enrolled. After un-enrolling, it still opens, with `account.isEnrolled = false`.

#### Merchant actions
| Button | Call | Body | Notes |
|---|---|---|---|
| Enrol a company | `POST /api/admin/loyalty/merchants/enroll` | `{ "businessId": 6, "amountLimit": 2000, "settlementCycleDays": 7 }` | Limit and cycle are optional (defaults are used). The company must be Approved. Creates a "Main counter" QR and notifies the owner |
| Change limits | `PUT /api/admin/loyalty/merchants/{businessId}/limits` | `{ "amountLimit": 5000, "settlementCycleDays": 14 }` | Limit ₹0–10,00,00,000; cycle 1–365 days. The status is re-checked straight away (may un-pause the shop) |
| Suspend rewards | `POST /api/admin/loyalty/merchants/{businessId}/suspend` | `{ "reason": "Complaints" }` (optional) | Customers can't earn there until it's lifted |
| Lift suspension | `POST /api/admin/loyalty/merchants/{businessId}/unsuspend` | none | |
| Remove from programme | `POST /api/admin/loyalty/merchants/{businessId}/unenroll` | none | Its QR codes stop working |
| New QR code | `POST /api/admin/loyalty/merchants/{businessId}/qr-codes` | `{ "label": "Counter 2" }` (optional) | **`data`** = the new QR `{ qrCodeId, label, qrToken, qrPayload, isActive, createdAt }`. Max 20 active |
| Deactivate a QR | `POST /api/admin/loyalty/merchants/{businessId}/qr-codes/{qrCodeId}/revoke` | none | That printed QR can no longer be scanned |

#### `GET /api/admin/loyalty/settlements` — Settlements (shops paying their dues)
Query: `status` (`Created`, `Paid`, `Failed`, `Cancelled`), `q`, `page`, `pageSize`.
**`data`:** Shape B, items `{ merchantSettlementId, settlementRef, businessId, businessName, amount, transactionCount, periodFrom, periodTo, status, paymentGateway, gatewayOrderId, gatewayPaymentId, paidAt, createdAt }`.

### 9.5 Reward rules (how many points and how much commission)

**Rule** = `{ rewardRuleId, ruleName, scope ("Global"|"Category"|"Business"), categoryId, categoryName, businessId, businessName, pointsPerRupee, pointsPer100Rupees, maxPointsPerClaim, minBillAmount, commissionPercent, validFrom, validTo, isActive, createdAt }`

Which rule applies to a shop: the **Business** rule for that shop if there is one, otherwise a **Category** rule for its category, otherwise the **Global** rule. Only active rules within their dates count.
**If no rule applies, customers see "Rewards are not available at this merchant right now",** so always keep one active Global rule.

#### `GET /api/admin/loyalty/rules`
**`data`:** `{ rules: [Rule], categories: [ { categoryId, name } ], businesses: [ { businessId, name } ] }` (the last two are for the form pickers).

#### Rule actions
| Button | Call | Body |
|---|---|---|
| Add rule | `POST /api/admin/loyalty/rules` | see below |
| Edit rule | `PUT /api/admin/loyalty/rules/{ruleId}` | see below (send all fields) |
| Turn on / off | `PATCH /api/admin/loyalty/rules/{ruleId}/active` | `{ "active": false }` |
| Delete | `DELETE /api/admin/loyalty/rules/{ruleId}` | none |

Rule body:
```json
{
  "ruleName": "Bakery boost",
  "scope": "Category",            // Global | Category | Business
  "categoryId": 3,                // required when scope = Category
  "businessId": null,             // required when scope = Business
  "pointsPer100Rupees": 30,       // points for every ₹100 of bill
  "maxPointsPerClaim": 500,       // optional cap
  "minBillAmount": 100,           // optional
  "commissionPercent": 6,         // optional; shop pays this % of the bill. Empty = points × point value
  "validFrom": null, "validTo": null,   // optional dates
  "isActive": true
}
```
Changes apply to **new** claims immediately.

### 9.6 Rewards marketplace (what customers can spend points on)

**Reward item** = `{ rewardItemId, rewardCategoryId, categoryName, partnerBusinessId, partnerName, title, description, imageUrl, pointsCost, mrpAmount, fulfilmentType, stockQuantity, perUserLimit, validFrom, validTo, terms, displayOrder, isActive, codesAvailable, redeemedCount, remaining }`

`fulfilmentType`:
- `VoucherCode`: the customer gets a code instantly. Codes must be added first (see "Add codes").
- `Physical`: shipped; the customer enters an address.
- `Digital`: the team sends it, e.g. a recharge.
- `PartnerRedeem`: shown at a partner shop (`partnerBusinessId`).

#### `GET /api/admin/loyalty/rewards`
Query: `categoryId`, `q`.
**`data`:** `{ items: [Reward item], categories: [ { rewardCategoryId, name, displayOrder, isActive, … } ], businesses: [ { businessId, name } ], fulfilmentTypes: ["VoucherCode","Physical","Digital","PartnerRedeem"] }`

#### `GET /api/admin/loyalty/rewards/{rewardItemId}`
**`data`:** `{ item: Reward item, codes: { available, assigned, void, expired } }`

#### Reward actions
| Button | Call | Body |
|---|---|---|
| Add reward | `POST /api/admin/loyalty/rewards` | **multipart/form-data**, fields below |
| Edit reward | `PUT /api/admin/loyalty/rewards/{id}` | **multipart/form-data**, same fields (send them all) |
| Live / hide | `PATCH /api/admin/loyalty/rewards/{id}/active` | `{ "active": true }`. For a VoucherCode reward, add codes first; with no codes left, customers get "This reward is out of stock." |
| Delete | `DELETE /api/admin/loyalty/rewards/{id}` | none. Refused (409) once a customer has redeemed it; hide it instead |
| Add voucher codes | `POST /api/admin/loyalty/rewards/{id}/codes` | `{ "codes": "AMZ-001\nAMZ-002", "expiresAt": "2027-12-31" }`: one code per line. **`data`** `{ added, skipped }` (duplicates are skipped) |

Multipart fields for add/edit:
`RewardCategoryId` (int, required) · `Title` (required) · `Description` · `PointsCost` (int > 0) · `MrpAmount` · `FulfilmentType` (required, see above) · `PartnerBusinessId` (for PartnerRedeem) · `StockQuantity` (empty = unlimited) · `PerUserLimit` · `ValidFrom` · `ValidTo` · `Terms` · `DisplayOrder` · `IsActive` (`true`/`false`) · `Image` (file, optional, ≤5 MB) · `RemoveImage` (`true` to delete the current picture).
**`data`** = the saved Reward item.

#### Reward categories (Gift Vouchers, Food & Dining…)
| Button | Call | Body |
|---|---|---|
| Add | `POST /api/admin/loyalty/reward-categories` | `{ "name": "Gift Vouchers", "displayOrder": 1, "isActive": true }` |
| Edit | `PUT /api/admin/loyalty/reward-categories/{id}` | same |
| Delete | `DELETE /api/admin/loyalty/reward-categories/{id}` | Refused (409) while rewards use it |

### 9.7 Redemptions (rewards customers have taken)

**Redemption** = `{ redemptionId, redemptionRef ("RD-261207-LG4NGB"), userId, customerName, customerPhone, rewardItemId, rewardTitle, rewardImageUrl, fulfilmentType, quantity, pointsSpent, status ("Confirmed"|"Fulfilled"|"Cancelled"|"Refunded"), deliveryName, deliveryPhone, deliveryAddress, fulfilledAt, cancelledAt, cancelReason, createdAt, codes[] }`

#### `GET /api/admin/loyalty/redemptions`
Query: `status`, `q`, `page`, `pageSize`. **`data`:** Shape B with `counts`.
The **"to fulfil"** list = `status=Confirmed` (Physical or Digital rewards waiting for the team).

| Button | Call | Body |
|---|---|---|
| Mark as sent / done | `POST /api/admin/loyalty/redemptions/{redemptionRef}/fulfil` | none. The customer is notified |
| Cancel and refund points | `POST /api/admin/loyalty/redemptions/{redemptionRef}/cancel` | `{ "reason": "Out of stock" }` (optional) |

### 9.8 Wallets (customer point balances)

#### `GET /api/admin/loyalty/wallets`
Query: `q` (name or phone), `page`, `pageSize`.
**`data`:** Shape B, items `{ userId, customerName, phoneNumber, availablePoints, lockedPoints, availableValueInRupees, lifetimeEarned, lifetimeRedeemed, lifetimeExpired, lifetimeReversed, nextUnlockAt }`.

#### `POST /api/admin/loyalty/wallets/{userId}/credit` — Give bonus points
```json
{ "points": 500, "reason": "Sorry for the delay" }
```
Points 1–10,00,000; reason required. The points are available immediately and the customer is notified.

### 9.9 Fraud monitor

#### `GET /api/admin/loyalty/fraud`
Query: `status` = `Open` (default), `Dismissed`, `Confirmed`, `All`; `page`, `pageSize`.
**`data`:** Shape B, items `{ fraudFlagId, rewardTransactionId, txnRef, userId, customerName, businessId, businessName, ruleCode, severity, details, status, reviewedBy, reviewedAt, createdAt }`.

#### `PATCH /api/admin/loyalty/fraud/{fraudFlagId}` — Review a flag
```json
{ "status": "Dismissed" }
```
`Dismissed` (false alarm), `Confirmed` (real fraud; then roll back the claim with 9.3), or `Open` (re-open).

### 9.10 Loyalty settings

#### `GET /api/admin/loyalty/settings`
**`data`:** `[ { key, value, description, updatedAt, editable, min, max, wholeNumber } ]`. Build the form from it: use `min`/`max` for validation and `wholeNumber` for the number keyboard.

| key | Meaning |
|---|---|
| `PointLockHours` | Hours points stay locked after a claim |
| `MerchantActionWindowHours` | Hours the shop/admin can approve, correct or roll back |
| `AutoApproveAfterHours` | Claims with no action auto-approve after this |
| `PointExpiryMonths` | Points expire this many months after they're earned |
| `ExpiryReminderDays` | Reminder this many days before expiry |
| `PointValueInRupees` | ₹ value of 1 point |
| `MinBillAmount` | Smallest bill that earns points |
| `MaxClaimsPerUserPerMerchantPerDay` | Anti-fraud daily limit |
| `DefaultMerchantAmountLimit` / `DefaultSettlementCycleDays` | Pre-filled when enrolling a shop |
| `ScratchCardEnabled` | `1` or `0` |

**Note:** points actually unlock after the **larger** of `PointLockHours` and the review window, so they never unlock while the claim can still be changed. To unlock sooner, lower all three hour settings.

#### `PUT /api/admin/loyalty/settings` — Save
```json
{ "values": { "PointLockHours": "24", "MerchantActionWindowHours": "24", "AutoApproveAfterHours": "24" } }
```
Send **only the keys that changed**, values as strings. An unknown key or a value out of range returns 400. Changes apply to **new** claims within about a minute and are written to the audit log.

### 9.11 `GET /api/admin/loyalty/audit` — Audit log
Query: `entity` (e.g. `RewardTransaction`, `Business`, `RewardRule`, `RewardItem`, `Redemption`, `Wallet`, `LoyaltySettings`, `SupportTicket`), `q`, `page`, `pageSize`.
**`data`:** Shape B, items `{ auditLogId, actorUserId, actorName, actorRole, action ("Claim.Approve", "Merchant.Enroll", "Settings.Update"…), entityType, entityId, oldValues (JSON text), newValues (JSON text), ipAddress, createdAt }`.

---

## 10. Support tickets

**Ticket** = `{ supportTicketId, ticketRef ("TK-261207-SLGMRK"), userId, userName, userPhone, businessId, businessName, txnRef, redemptionRef, category ("Points"|"Rollback"|"Redemption"|"Settlement"|"Account"|"General"), subject, status ("Open"|"InProgress"|"Resolved"|"Closed"), priority ("Low"|"Normal"|"High"), assignedToUserId, createdAt, updatedAt, closedAt, messageCount, messages: [ { senderName, senderType ("User"|"Admin"), message, attachmentUrl, createdAt } ] }`

| Screen / button | Call | Body |
|---|---|---|
| Ticket list | `GET /api/admin/support/tickets?status=Open&q=&page=1` | — **`data`:** Shape B with `counts` |
| Open a ticket (chat view) | `GET /api/admin/support/tickets/{ticketRef}` | — **`data`:** Ticket with `messages[]` |
| Reply | `POST /api/admin/support/tickets/{ticketRef}/reply` | `{ "message": "Your points unlock at 12:20 PM.", "status": "InProgress" }`. `status` is optional. The customer is notified |
| Change status / priority | `PATCH /api/admin/support/tickets/{ticketRef}` | `{ "status": "Resolved", "priority": "High" }`. `priority` is optional |

---

## 11. Screen → API map (quick reference)

| Admin screen | Load | Buttons |
|---|---|---|
| Home | `GET /api/admin/dashboard` | — |
| Live activity | `GET /api/admin/activity` | — |
| Search bar | `GET /api/admin/search?q=` | — |
| Customers | `GET /api/admin/customers` | — |
| Customer profile | `GET /api/admin/customers/{id}` | status `PATCH …/status`, password `PATCH …/password`, bonus points `POST /api/admin/loyalty/wallets/{id}/credit` |
| Companies | `GET /api/admin/companies` | — |
| Company profile | `GET /api/admin/companies/{id}` | approve/reject/suspend `PATCH /api/Businesses/admin/{id}/…`, enrol in rewards `POST /api/admin/loyalty/merchants/enroll` |
| Requirements | `GET /api/admin/requirements` | — |
| Requirement detail | `GET /api/admin/requirements/{id}` | status `PATCH …/status`, remove comment `DELETE /api/admin/comments/{id}` |
| Responses | `GET /api/admin/responses` | — |
| Inquiries | `GET /api/admin/inquiries` | — |
| Reviews | `GET /api/admin/reviews` | delete `DELETE /api/admin/reviews/{id}` |
| Payments | `GET /api/admin/payments/overview` | — |
| Subscription plans | `GET /api/admin/plans` | `/api/Plans…` (section 8.3) |
| Categories | `GET /api/admin/categories/stats` | `/api/Categories…` (section 7.2) |
| Advertisements | `GET /api/Advertisements/admin/all` | `/api/Advertisements…` (section 8.1) |
| Rewards overview | `GET /api/admin/loyalty/overview` | — |
| Reward claims | `GET /api/admin/loyalty/claims` → `…/claims/{ref}` | approve / correct / rollback |
| Merchants & dues | `GET /api/admin/loyalty/merchants` → `…/merchants/{id}` | enrol, limits, suspend, unsuspend, unenroll, QR create/revoke |
| Settlements | `GET /api/admin/loyalty/settlements` | — |
| Reward rules | `GET /api/admin/loyalty/rules` | add / edit / on-off / delete |
| Rewards marketplace | `GET /api/admin/loyalty/rewards` | add / edit / live-hide / delete / codes; reward categories add/edit/delete |
| Redemptions | `GET /api/admin/loyalty/redemptions` | fulfil / cancel |
| Wallets | `GET /api/admin/loyalty/wallets` | credit |
| Fraud monitor | `GET /api/admin/loyalty/fraud` | review |
| Loyalty settings | `GET /api/admin/loyalty/settings` | `PUT /api/admin/loyalty/settings` |
| Audit log | `GET /api/admin/loyalty/audit` | — |
| Support tickets | `GET /api/admin/support/tickets` → `…/tickets/{ref}` | reply / status |
| Menu badges | `GET /api/admin/dashboard` (`pendingCompanies`, `loyaltyBadges`) or `GET /api/admin/loyalty/badges` | — |
