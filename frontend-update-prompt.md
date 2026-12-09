# Connect Guru: frontend update prompt (backend APIs as of 3 Dec 2026)

> **Paste this whole file into the Claude session (or give it to the developer) that works on the frontend repo `connect_guru_Frontend` (Expo / React Native / expo-router).**

## Your task

The backend has been extended to support every screen in the Connect Guru UI design (24 screens: login, home feed, categories, search, business details, post requirement, my demands, profile, plans, payment, business dashboard, admin dashboard / listings / details / approvals, advertisement management).

Update the **existing app** so it uses these APIs. Rules:

1. **Change only what is needed.** Keep the current structure, styling, colours (`ORANGE #E85D04`), components, navigation (expo-router) and the existing `src/services/*.ts` pattern (axios instance from `src/lib/axios.ts`, envelope `{ success, message, data }`).
2. **Remove fake data** and use the real API values instead (listed in section 6).
3. Show `response.data.message` on errors (the existing `getApiErrorMessage` helper already handles this).
4. Add new screens as new files under `src/app/` (expo-router). Don't rename existing routes.
5. Run `npx tsc --noEmit` at the end; it must pass.
6. Don't change the API base URL or anything about OTP login or Razorpay checkout. Those already work.

**Prerequisite:** the new endpoints exist only after the new backend is deployed **and** the SQL migration `001_design_features.sql` has been run. Until then they return 404.

---

## 0. Conventions (same as now)

- Base URL: `https://api.connectguru.in/api/` (already in `src/lib/axios.ts`).
- Auth: `Authorization: Bearer <token>` (already added by the axios interceptor).
- Every response: `{ success: boolean, message: string, data?: T }`. JSON fields are **camelCase**.
- Multipart (form-data) field names are written below in PascalCase; the backend is case-insensitive.
- Times: `openingTime` / `closingTime` are `"HH:mm"` 24-hour strings, e.g. `"09:00"`, `"19:00"`. `workingDays` is comma-separated: `"Mon,Tue,Wed,Thu,Fri,Sat"` (allowed: Mon Tue Wed Thu Fri Sat Sun).
- Dates are server-local (India time) without a timezone suffix, e.g. `"2026-12-03T10:15:00"`.
- **Images** are returned as relative paths: `/images/businesses/…`, `/images/products/…`, `/images/demands/…`, `/images/ads/…`. Build the full URL the same way the app already does for business images (one shared helper, so the host is in one place).
- **Image upload rules** (backend enforces them; show the message on 400): JPG, PNG, WEBP or GIF only, **max 5 MB** each.

---

## 1. NEW endpoints

### 1.1 Forgot password (Login screen → "Forgot Password?")

| Method & path | Who | Body | Returns |
|---|---|---|---|
| `POST auth/forgot-password` | public | `{ "mobileNumber": "9876543210" }` | 200, message *"If this number is registered, an OTP has been sent."* (same message even if not registered) |
| `POST auth/reset-password` | public | `{ "mobileNumber", "otp": "123456", "newPassword": "min 8 chars" }` | 200 success; **400** "Invalid or expired OTP." |

**Where:** add a **"Forgot Password?"** link on `src/app/login.tsx` (password mode, under the password field, as in the design) → new screen `src/app/forgot-password.tsx` with 2 steps: (1) mobile number → send OTP; (2) OTP + new password + confirm password → reset → back to login. After 5 wrong OTPs the code expires; the user must tap "Resend OTP".

---

### 1.2 Notifications (bell icon)

| Method & path | Who | Notes |
|---|---|---|
| `GET notifications?page=1&pageSize=20&unreadOnly=false` | logged-in | newest first |
| `GET notifications/unread-count` | logged-in | `data: { unreadCount: number }` |
| `PATCH notifications/{notificationId}/read` | logged-in | 404 if not yours |
| `PATCH notifications/read-all` | logged-in | |

Notification object: `{ notificationId, title, message, type, referenceType, referenceId, isRead, createdAt }`

`type` values and where tapping should go:

| type | referenceType / referenceId | Navigate to |
|---|---|---|
| `DemandResponse` | Demand / demandId | customer: My Demands → responses of that demand |
| `ResponseAccepted`, `ResponseRejected` | Demand / demandId | business: demand detail |
| `Inquiry` | Inquiry / inquiryId | business: View Inquiries screen |
| `Review` | Business / businessId | business: own business detail / reviews |
| `Comment` | Demand / demandId | comments of that demand |
| `Follow` | Business / businessId | business dashboard |
| `BusinessApproved`, `BusinessRejected`, `BusinessSuspended` | Business / businessId | business: My Business |
| `Payment` | Payment / paymentId | `/plans/my-subscription` |

**Where:** bell icon with a red unread badge in the header of **Home** (`home.tsx`, top right as in the design), **Business Dashboard** (`business/index.tsx`) and **Admin Dashboard** (`admin/index.tsx`). Refresh the count when the screen gets focus. New screen `src/app/notifications.tsx`: list, unread items highlighted, tap = mark read + navigate, "Mark all read" button.

---

### 1.3 Reviews & ratings (Business Details → rating + "Reviews" tab)

| Method & path | Who | Body | Returns |
|---|---|---|---|
| `GET businesses/{businessId}/reviews` | public (send token if logged in) | — | `data: { averageRating, reviewCount, ratingBreakdown: {"1":n,…,"5":n}, myReview: Review \| null, reviews: Review[] }` |
| `POST businesses/{businessId}/reviews` | User, Business | `{ "rating": 1-5, "comment"?: string }` | **201** created / **200** updated. One review per user, so posting again updates it. **400** for your own business. |
| `DELETE businesses/{businessId}/reviews/mine` | User, Business | — | 200 / 404 |

Review: `{ reviewId, businessId, userId, userName, rating, comment, createdAt, updatedAt }`

**Where:** `business-detail.tsx`, Reviews tab: big average, stars, breakdown bars, list, and a **"Write a review"** button opening a modal (tap 1-5 stars + comment). If `myReview` exists, show "Edit your review". Hide the button when the logged-in user owns the business (`biz.ownerUserId === userId`).

---

### 1.4 Saved businesses (bookmark icon, Profile → "Saved Businesses")

| Method & path | Who | Returns |
|---|---|---|
| `GET saved-businesses` | User, Business | `Business[]` (same shape as `GET businesses`) |
| `POST saved-businesses/{businessId}` | User, Business | `data: { businessId, isSaved: true }` (saving twice is fine) |
| `DELETE saved-businesses/{businessId}` | User, Business | `data: { businessId, isSaved: false }` |

**Where:** bookmark icon (top right of the hero image) in `business-detail.tsx`, filled when `biz.isSaved`. New screen `src/app/saved-businesses.tsx` opened from **Profile → Saved Businesses**.

---

### 1.5 Follow businesses (Home → "Following" tab)

| Method & path | Who | Returns |
|---|---|---|
| `POST businesses/{businessId}/follow` | User, Business | `data: { businessId, isFollowing: true }`; **400** for your own business |
| `DELETE businesses/{businessId}/follow` | User, Business | `data: { businessId, isFollowing: false }` |
| `GET following` | User, Business | `Business[]` you follow |

**Where:** a **Follow / Following** button on `business-detail.tsx` (next to the business name), using `biz.isFollowing` and `biz.followerCount`. On Home, the **Following** tab lists `GET following`.

---

### 1.6 Send Inquiry (Business Details) / View Inquiries (Business Dashboard)

| Method & path | Who | Body | Returns |
|---|---|---|---|
| `POST businesses/{businessId}/inquiries` | User, Business | `{ "message": "…" }` | **201** Inquiry. **400** empty message or your own business. **429** if more than 3 inquiries to the same business in 1 hour. |
| `GET inquiries/my` | User, Business | — | inquiries **I sent** |
| `GET inquiries/received?status=New` | Business | status optional: New / Read / Replied / Closed | inquiries **my business received** |
| `PATCH inquiries/{inquiryId}/status` | Business (owner) | `{ "status": "Read" \| "Replied" \| "Closed" }` | 200; **409** if already Closed |

Inquiry: `{ inquiryId, businessId, businessName, message, status, createdAt, updatedAt, userId, userName, userCity, userPhone, userEmail, contactLocked }`

**`contactLocked: true`** (Free plan): `userPhone` and `userEmail` are `null`. Show "Upgrade to Pro to see contact details" with a button to `/plans`. On the Pro plan, show Call / WhatsApp / Email buttons for the customer.

**Where:**
- `business-detail.tsx`: the **"Send Inquiry"** button currently only shows a fake success Alert. Replace it with a modal (text box, prefilled e.g. "Hi, I'm interested in your services…") that calls the POST and shows the real result.
- New screen `src/app/business/inquiries.tsx`: tabs New / Read / Replied / Closed. Opening an inquiry marks it **Read**, with buttons "Mark Replied" / "Close". Open it from Business Dashboard → **"View Inquiries"** quick action and the "Inquiries This Week" stat card.

---

### 1.7 Products (Business Details → "Products" tab; Dashboard → "Products / Services")

| Method & path | Who | Body | Returns |
|---|---|---|---|
| `GET businesses/{businessId}/products` | public | — | active products |
| `GET businesses/my/products` | Business | — | all own products incl. inactive |
| `POST businesses/my/products` | Business | **multipart**: `ProductName` (required), `Description`, `Price`, `Image` (file) | 201 Product |
| `PATCH businesses/my/products/{productId}` | Business | **multipart**, all optional: `ProductName`, `Description`, `Price`, `IsActive` (true/false), `Image` (replaces), `RemoveImage` (true) | 200 Product |
| `DELETE businesses/my/products/{productId}` | Business | — | 200 |

Product: `{ productId, businessId, productName, description, price, imageUrl, isActive, createdAt, updatedAt }`

`GET businesses/{id}` already includes `products[]`, so the detail screen doesn't need a second call.

**Where:** `business-detail.tsx` Products tab: grid or list with image, name and price (₹). New screen `src/app/business/products.tsx`: list, add/edit modal (name, description, price, image picker), active toggle, delete. Open it from Business Dashboard → **"Products / Services"** quick action. Services keep being edited in `business/my.tsx`; you can link both.

---

### 1.8 Business Dashboard stats + analytics

| Method & path | Who | Returns |
|---|---|---|
| `GET businesses/my/stats` | Business | see below |
| `GET businesses/my/analytics?days=30` | Business | days 7–90 |

Stats: `{ viewsThisWeek, viewsThisMonth, viewsTotal, inquiriesThisWeek, inquiriesThisMonth, newInquiries, demandResponsesThisMonth, averageRating, reviewCount, followerCount, savedCount, planName, isPro }`

Analytics: `{ days, totalViews, totalInquiries, totalDemandResponses, daily: [{ date: "yyyy-MM-dd", views, inquiries }] }`

"Views" = how many times customers opened the business detail page; owners viewing their own page don't count.

**Where:** `business/index.tsx` (My Business Dashboard), matching the design:
- Header: business name, `planName` ("Basic Plan" / "Pro Plan"), **"Upgrade to Pro"** link if `!isPro` → `/plans`.
- 3 stat cards: **viewsThisWeek** ("This Week"), **inquiriesThisWeek** ("Inquiries This Week"), **inquiriesThisMonth** or **demandResponsesThisMonth** ("This Month").
- Quick actions: Edit Profile → `/business/my`; Products / Services → `/business/products`; Add Photos → `/business/my`; View Inquiries → `/business/inquiries`.
- Menu: **Business Analytics** → new `src/app/business/analytics.tsx` (7 / 30 / 90-day toggle, totals, a simple bar per day built with Views; no chart library needed); **Payment & Billing** → `/plans/my-subscription`; **Help & Support** → `/help-support`.

---

### 1.9 Advertisements (Home banner + Admin "Advertisement Management")

| Method & path | Who | Body | Returns |
|---|---|---|---|
| `GET advertisements?placement=Home` | public | placement: `Home` / `Business` / `Sidebar` | live ads only (active and inside start/end dates) |
| `GET advertisements/admin/all?placement=` | Admin | | all ads |
| `POST advertisements` | Admin | **multipart**: `Title` (req), `Placement` (req: Home/Business/Sidebar), `Image` (req, file), `TargetUrl`, `DisplayOrder`, `IsActive` (true/false), `StartDate`, `EndDate` (ISO dates) | 201 Ad |
| `PATCH advertisements/{id}` | Admin | **multipart**, all optional (same fields + `ClearSchedule`=true removes dates) | 200 Ad |
| `PATCH advertisements/{id}/status` | Admin | `{ "isActive": true \| false }` | 200 |
| `DELETE advertisements/{id}` | Admin | | 200 |

Ad: `{ advertisementId, title, bannerImageUrl, placement, targetUrl, displayOrder, isActive, startDate, endDate, createdAt, updatedAt }`

**Where:**
- `home.tsx`: the promo banner ("Grow Your Business with Connect Guru Pro 50% OFF") becomes the first ad from `GET advertisements?placement=Home` (image banner; tap opens `targetUrl`, or for an internal route like `/plans` use `router.push`). If there are no ads, keep the current static Pro banner. Show it only to Business users if you prefer.
- New admin screen `src/app/admin/ads.tsx` ("Advertisement Management" in the design): "+ Add New Ad" button, a card per ad (banner thumbnail, title, placement label "Home Banner / Business Banner / Sidebar Banner", Active / Inactive) with an **on/off switch** (`PATCH …/status`), edit and delete. Add/edit modal: title, placement picker, image picker, optional link. Add a menu entry in `src/components/admin-side-menu.tsx`.

---

### 1.10 Requirement (Demand) photos, likes, comments

| Method & path | Who | Body | Returns |
|---|---|---|---|
| `POST Demands/{demandId}/images` | owner | **multipart**, field name **`images`** (repeat for each file, max **5 per demand** in total) | `data: DemandImage[]` (all photos) |
| `DELETE Demands/{demandId}/images/{demandImageId}` | owner | — | 200 |
| `POST Demands/{demandId}/like` | logged-in | — | `data: { demandId, isLiked: true, likeCount }` |
| `DELETE Demands/{demandId}/like` | logged-in | — | `data: { demandId, isLiked: false, likeCount }` |
| `GET Demands/{demandId}/comments` | logged-in | — | `Comment[]` oldest first |
| `POST Demands/{demandId}/comments` | logged-in | `{ "comment": "…" }` (max 1000) | 201 Comment |
| `DELETE Demands/comments/{commentId}` | comment author, demand owner or admin | — | 200 / 403 |

Comment: `{ commentId, demandId, userId, userName, comment, createdAt, isMine }`
DemandImage: `{ demandImageId, imageUrl, displayOrder }`

**Where:**
- `create-demand.tsx` ("Post Your Requirement"): add **"Add Photos (0/5)"** using `expo-image-picker` (already installed). Create the demand first (`POST Demands` returns `demandId`), then upload the photos with `POST Demands/{id}/images`.
- Home feed cards: 👍 like (toggle, optimistic update), 💬 comment count → new screen `src/app/demand-comments.tsx` (list + input box), ↗️ Share → React Native `Share.share({ message: title + description })` (no backend call).

---

## 2. CHANGED endpoints (same URL, new fields or rules)

### 2.1 `POST Demands` (Post Requirement)
- **`description` is required** (400 if empty). Make the Description field mandatory in `create-demand.tsx`.
- New optional field **`budget`** (number, ₹): the "Budget (Optional)" field in the design.
- `address`, `city`, `state`, `country` are required by the backend. **Remove the hardcoded Vapi address and latitude/longitude** (`20.3893, 72.9106`) from `createDemand` in `src/services/user.ts`. Send the location the user typed. If only a city is known, send `address = city`, `state = city` (or a state picker), `country = "India"`, and leave latitude/longitude out.
- `PATCH Demands/{id}` also accepts `budget`.

### 2.2 `GET Demands/open` (Home feed: All Feeds / Requirements)
Use this for the **Requirements** tab and the demand cards in **All Feeds**. Today the home feed wrongly uses `Demands/my` and labels every post with the logged-in user's name.
Each demand now has:
`userName`, `userCity`, `budget`, `images[]`, `inquiriesCount`, `likeCount`, `commentCount`, `isLiked`, `viewCount`, `detailsLocked`.

Privacy rules applied by the backend:
- Other users never get the street `address`, `pincode`, `latitude` or `longitude` (empty or null). Show `userCity` / `city` only.
- **Business accounts on the Free plan** get `detailsLocked: true`: only title, category, status and counts; description, budget, photos, name and city are empty. Show a lock card with "Upgrade to Pro to view details" → `/plans` (same as the existing locked view in `business/demand-detail.tsx`).

Feed card (as in the design): avatar initials of `userName`, `userName`, `userCity • timeAgo(createdAt)`, "Looking For" badge, title, description, photos strip, budget "₹…", category chip, actions: 👍 `likeCount`, 💬 `commentCount`, Share.

### 2.3 `GET Demands/my` (My Demands)
Now includes the real **`inquiriesCount`** (number of business responses), plus `budget`, `images`, `likeCount`, `commentCount`. In `my-demands.tsx`:
- Remove the fake fallback `item.inquiriesCount ?? (isOpen ? 2 : 0)` and use `item.inquiriesCount ?? 0`.
- Tabs as in the design: **Active** (status Open), **Inquiries** (Open with `inquiriesCount > 0`), **Closed** (Closed / Cancelled).
- Show "2 Inquiries" text, and "Post New Demand" button at the bottom.

### 2.4 Business object: `GET businesses`, `GET businesses/{id}`, `GET Businesses/my`, `GET businesses/admin/*`, `GET saved-businesses`, `GET following`
New fields:
```
ownerName, website, whatsAppNumber, openingTime ("09:00"), closingTime ("19:00"),
workingDays ("Mon,Tue,Wed,Thu,Fri,Sat"), isOpenNow (true | false | null),
averageRating (e.g. 4.5), reviewCount, followerCount, isSaved, isFollowing,
products[]  (in detail responses),
services[].price
```
`isOpenNow` is `null` when the business hasn't set hours: then hide the Open/Closed badge.

**Where:**
- `business-detail.tsx`:
  - Rating row: `⭐ {averageRating} ({reviewCount} Reviews)`. Show "No reviews yet" when `reviewCount` is 0.
  - **Open Now** (green) / **Closed** (red) badge from `isOpenNow`.
  - Overview: hours text built from `workingDays` + `openingTime` / `closingTime`, e.g. "Mon - Sat (9:00 AM - 7:00 PM)". Website row from `website`.
  - Buttons: **Website** opens `website` (hide or disable if empty). **WhatsApp** uses `whatsAppNumber` if set, else `phoneNumber` (`https://wa.me/91XXXXXXXXXX`).
  - Tabs **Overview / Products / Services / Reviews** as in the design; services show `price` if set.
- `search.tsx`, `category-detail.tsx`, Home business cards: rating badge from `averageRating` (hide when `reviewCount === 0`). Search header: "**{n} Results Found**".
- `admin/business-detail.tsx`, `BusinessQuickViewModal.tsx`: `ownerName` now comes from the API ("Owner Name" row in the design).

### 2.5 `POST Businesses` (create listing) and `PATCH Businesses/my` (edit)
New optional multipart fields: `Website`, `WhatsAppNumber`, `OpeningTime` ("HH:mm"), `ClosingTime` ("HH:mm"), `WorkingDays` ("Mon,Tue,…"), `Services[i].Price`.
- Opening and closing time must be sent **together** (400 otherwise).
- On **PATCH**: omit a field = keep it; send an **empty string** = clear it (e.g. `Website=""` removes the website).
- **Create requires at least one service** (`Services[0].ServiceName`). Make "Service" mandatory in `business/create.tsx`.
- In `business/create.tsx`, **remove** the hardcoded `Latitude 18.5204 / Longitude 73.8567` and the `business@example.com` fallback email. Email is required: validate it in the form.
- Add to `business/create.tsx` and `business/my.tsx`: Website, WhatsApp number, Working days (7 toggle chips Mon…Sun), Opening and Closing time (time picker or `HH:mm` input).
- New images are now saved as `/images/businesses/<id>.jpg`, the same as before.

### 2.6 `GET categories`
New field **`businessCount`** per category. **Where:** `categories.tsx` ("All Categories": "1250+ Businesses" under each name). Use `businessCount` instead of counting businesses on the phone.

### 2.7 `PATCH User/profile`
**`email` is now saved** (it used to be silently ignored). **409** "This email is already in use by another account", **400** invalid email. Nothing to change except handling those two errors in `profile.tsx`.

### 2.8 `GET DemandResponses/user/demand/{demandId}`
`business.description` is now included (customer sees which business replied).

### 2.9 `GET subscriptions/my`, `GET subscriptions/my/history`
Now include **`price`** (same as `planPrice`). `plans/my-subscription.tsx` already reads `price`, so it now shows.

### 2.10 `GET payments/my`
Now include **`razorpayOrderId`**, **`razorpayPaymentId`** and **`planName`**. `plans/my-subscription.tsx` already reads these, so the "RZP: …" line and plan name now show.

---

## 3. Profile menu (design: Profile screen)

`profile.tsx` menu, in this order:
1. **My Listings** (Business role) → `/business/my`
2. **My Demands** → `/my-demands`
3. **Saved Businesses** → `/saved-businesses` (new)
4. **Payment History** → `/plans/my-subscription` (Business role)
5. **Profile Settings** → existing edit-profile modal
6. **Help & Support** → `/help-support` (new, static screen: FAQ list + Call / Email / WhatsApp support buttons; no backend)
7. **Logout**

---

## 4. Home screen (design: Home)

`home.tsx`:
- Header: location label (use the user's profile `city`; tapping can open a simple city picker stored in AsyncStorage. Remove the hardcoded "Vapi, Gujarat"), **bell with unread badge** → `/notifications`.
- Search bar → `/search`.
- Banner: ads (section 1.9) with the static Pro banner as fallback.
- Category icons row (unchanged) + "More".
- Tabs:
  - **All Feeds**: `GET Demands/open` cards + business cards, merged and sorted newest first.
  - **Requirements**: `GET Demands/open`.
  - **Businesses**: `GET businesses`.
  - **Following**: `GET following`.
- Bottom bar (unchanged): Home, Categories, Post (+), Search, Profile.

---

## 5. Admin (design: Admin Dashboard, Business Listings, Business Details, Approvals, Advertisement Management)

- Existing screens keep working; `ownerName` is now real.
- Add **Advertisement Management** (section 1.9) and its side-menu entry.
- Admin dashboard counters (Pending / Total / Approved / Rejected) stay as they are, computed from `GET businesses/admin/all`.

---

## 6. Fake data to remove (must be replaced with real values)

| File | Fake | Replace with |
|---|---|---|
| `business-detail.tsx` | "⭐ 4.5", "(25 Reviews)", 3 invented reviews (Amit Kumar, Priya Shah, Raj Mehta), badge "25" | `averageRating`, `reviewCount`, `GET …/reviews` |
| `business-detail.tsx` | website invented from the business name (`www.<name>.com`) | `website` (hide if empty) |
| `business-detail.tsx` | "Open Now" always shown; hours "Mon – Sat (9:00 AM – 7:00 PM)" hardcoded | `isOpenNow`, `workingDays` / `openingTime` / `closingTime` |
| `business-detail.tsx` | "Send Inquiry" fake success Alert | `POST businesses/{id}/inquiries` |
| `business-detail.tsx` | bookmark only local state | `isSaved` + save/unsave API |
| `search.tsx` | "⭐ 4.5" on every result | `averageRating` |
| `my-demands.tsx`, `business/index.tsx` | `inquiriesCount ?? (isOpen ? 2 : 0)` | `inquiriesCount ?? 0` |
| `home.tsx` | feed uses `Demands/my` with the logged-in user's name; 👍 0 / 💬 0 | `Demands/open` + `userName`, `likeCount`, `commentCount` |
| `services/user.ts` `createDemand` | Vapi address + lat 20.3893 / lng 72.9106 | user input |
| `business/create.tsx` | lat 18.5204 / lng 73.8567, `business@example.com` | remove; email required |
| several screens | "Vapi, Gujarat" fallback text | real `city`/`state`, or nothing |
| `admin/business-detail.tsx` | "Business Owner" fallback | `ownerName` |

---

## 7. New screens checklist

| Route (file) | Opened from |
|---|---|
| `src/app/forgot-password.tsx` | Login → "Forgot Password?" |
| `src/app/notifications.tsx` | bell icon (Home, Business Dashboard, Admin) |
| `src/app/saved-businesses.tsx` | Profile → Saved Businesses |
| `src/app/demand-comments.tsx` (param `demandId`) | feed card 💬 |
| `src/app/help-support.tsx` | Profile / Business Dashboard → Help & Support |
| `src/app/business/inquiries.tsx` | Business Dashboard → View Inquiries |
| `src/app/business/products.tsx` | Business Dashboard → Products / Services |
| `src/app/business/analytics.tsx` | Business Dashboard → Business Analytics |
| `src/app/admin/ads.tsx` | Admin side menu → Advertisement Management |

**Not in scope:** "Login with Google" (the design shows it, but it needs Google OAuth client IDs; leave the button out for now).

---

## 8. Error codes to handle

| Code | Meaning | Show |
|---|---|---|
| 400 | validation (empty field, bad image, rating out of range, own business…) | `message` |
| 401 | token missing / expired | send the user to Login |
| 403 | wrong role / not your item / business not approved | `message` |
| 404 | not found (also: no business yet, no subscription) | handle as "empty" where the app already does |
| 409 | duplicate (email in use, inquiry already closed) | `message` |
| 429 | too many inquiries to one business in an hour | `message` |
| 502 | SMS / payment gateway problem | `message` |
