# Connect Guru — Frontend API Contract (for backend verification)

**Purpose:** Hand this to the Claude session that has the Connect Guru **backend** (ASP.NET Core). Its job: check that the backend code it has is the version this frontend expects, endpoint by endpoint, and report every mismatch.

## Frontend version this describes

| | |
|---|---|
| Repo | `github.com/rahul0711/connect_guru_Frontend` (local: `ConnectGuruExpo`) |
| Commit | `a3b61c5` "Refactor code structure…" (parent `cb5cf67`). No API-layer changes since `cb5cf67`; `a3b61c5` only fixed a hooks crash, icons and release signing. |
| Stack | Expo SDK 57, React Native 0.86, expo-router, TypeScript, axios, AsyncStorage, Razorpay via WebView |
| API base URL | `https://api.connectguru.in/api/` (hardcoded in `src/lib/axios.ts`) |
| Image host | Relative image URLs are prefixed with `https://demo.scriptindia.in:8054` (`src/services/admin.ts` → `resolveBusinessImageUrl`). Note: different host from the API. |
| Last known backend it was matched against | `Connect_Guru_Backend` commit `422d710` (adds OTP, Plans, Subscriptions, Payments/Razorpay, DemandResponses, SMS). At that commit: 48/48 endpoints existed, 42 matched exactly, 6 had small mismatches (listed at the end). |

## What the app is

One mobile app for three roles. After login the app routes on `data.role` from the login response:
- `User` → `/home` (customer): browse categories and businesses, search, post "Demands" (service requests), see business replies and accept one.
- `Business` → `/business` (merchant): create/edit a business listing (needs admin approval), see open demands in their category, reply to demands. Free plan hides customer details (`detailsLocked`); paid Pro plan via Razorpay unlocks them. Subscription & payment history.
- `Admin` → `/admin`: approve/reject/suspend businesses; manage categories; manage plans and plan features.

## Conventions the frontend relies on

- **Auth:** every request sends `Authorization: Bearer <token>` if `auth_token` exists in AsyncStorage. Token comes from `data.token` of login/register/OTP responses.
- **Envelope:** every response is read as `{ success: boolean, message?: string, data?: ... }`.
- **Errors:** the app shows `response.data.message`, or for ASP.NET validation errors it joins `response.data.errors[*]`. A plain-string body is also shown as-is.
- **Status codes the app handles specially:**
  - `GET Businesses/my` → **404** = "no business yet" (not an error).
  - `GET subscriptions/my` → **404** = "no active subscription".
  - `subscriptions/*`: **403** = "business must be approved first", **404** = "no business registered", **502** = "payment gateway unreachable".
- **ID field names:** the app accepts either `categoryId` or `id` for categories, and either `businessId` or `id` for businesses.
- **Route casing:** the app mixes casing (`/auth/...` and `/Auth/...`, `/businesses` and `/Businesses`). ASP.NET routing is case-insensitive, so this should be fine; flag it only if the backend uses case-sensitive routing.

## All API calls (48 unique)

Paths are relative to `/api/`. "Reads" = response fields the UI actually uses.

### Auth — `src/services/auth.ts`

| # | Method & path | Who | Request body | Reads from `data` |
|---|---|---|---|---|
| 1 | `POST auth/register` | public | `fullName, phoneNumber, password?, email?, dateOfBirth?, gender?, address?, city?, state?, country?, pincode?, role ("User"\|"Business")` | `token?`, `user?` |
| 2 | `POST auth/login` | public | `email` (accepts email **or** phone), `password` | `token, userId, fullName, email, role, expiresAt` |
| 3 | `POST Auth/send-otp` | public | `mobileNumber` | `success, message` |
| 4 | `POST Auth/register-otp` | public | `fullName, mobileNumber, otp, gender?, dateOfBirth?, email?` | same as login |
| 5 | `POST Auth/login-otp` | public | `mobileNumber, otp` | same as login |

### User profile — `src/services/user.ts`

| # | Method & path | Who | Request body | Reads from `data` |
|---|---|---|---|---|
| 6 | `GET User/profile` | any logged-in | — | `userId/id, fullName/name, email, phoneNumber/mobileNumber, dateOfBirth, gender, role, address, city, state, country, pincode` |
| 7 | `PATCH User/profile` | any logged-in | `fullName?, phoneNumber?, mobileNumber?, email?, dateOfBirth?` | profile object |

### Public browse — `src/services/user.ts`, `admin.ts`

| # | Method & path | Who | Request | Reads from `data` |
|---|---|---|---|---|
| 8 | `GET categories` | public / admin | — | `[ { categoryId\|id, categoryName, description, imageUrl, isActive } ]` (admin also reads `totalCount`) |
| 9 | `GET businesses` | public | — | approved businesses: `businessId\|id, businessName, email, phoneNumber, address, city, state, description, status, categories[], services[], images[{businessImageId,imageUrl,displayOrder}]` |
| 10 | `GET businesses/{id}` | public | — | single business, same shape |

### Demands (customer) — `src/services/user.ts`

| # | Method & path | Who | Request body | Reads from `data` |
|---|---|---|---|---|
| 11 | `POST Demands` | User | `categoryId, title, description?, address, city, state, country, pincode, latitude, longitude` (**address/location default to hardcoded Vapi values**) | `Demand` |
| 12 | `GET Demands/my` | User | — | `[Demand]` incl. `demandId\|id, title, description, status, category, createdAt, city, state, inquiriesCount` |
| 13 | `GET Demands/{id}` | User | — | `Demand` |
| 14 | `PATCH Demands/{id}` | User | `title?, description?, categoryId?` | `Demand` |
| 15 | `PATCH Demands/{id}/close` | User | — | `success, message` |
| 16 | `PATCH Demands/{id}/cancel` | User | — | `success, message` |
| 17 | `GET Demands/open` | Business | — | `[Demand]` |

### Business owner — `src/services/business.ts`

| # | Method & path | Who | Request | Reads from `data` |
|---|---|---|---|---|
| 18 | `GET Businesses/my` | Business | — | `businessId, businessName, email, phoneNumber, address, city, state, country, pincode, latitude, longitude, description, status ("Approved"\|"Pending"\|"Rejected"\|"None"), rejectionReason, approvedAt, categories[{categoryId,categoryName}], services[{serviceId,serviceName,description,price,isActive}], images[{businessImageId,imageUrl,displayOrder}]`. **404 = none yet.** |
| 19 | `POST Businesses` | Business | **multipart/form-data**: `BusinessName, Email, PhoneNumber, Address, City, State, Country, Pincode, Description, Latitude, Longitude, CategoryIds, Services[0].ServiceName, Services[0].Description, Images` | `businessId` |
| 20 | `PATCH Businesses/my` | Business | **multipart/form-data**: `BusinessName, Email, PhoneNumber, Address, City, State, Country, Pincode, Description, CategoryIds, Services[i].ServiceId, Services[i].ServiceName, Services[i].Description, NewImages, RemoveImageIds` | `success, message` |

### Demand responses — `src/services/business.ts`

| # | Method & path | Who | Request body | Reads from `data` |
|---|---|---|---|---|
| 21 | `GET DemandResponses/business/open-demands` | Business | — | `[Demand]` with `detailsLocked, viewCount, userName, userCity` |
| 22 | `GET DemandResponses/business/demands/{demandId}` | Business | — | single demand with `detailsLocked` |
| 23 | `POST DemandResponses/business/respond` | Business | `demandId, message` | `responseId` |
| 24 | `GET DemandResponses/user/demand/{demandId}` | User | — | `[ { responseId, demandId, message, status ("Pending"\|"Accepted"\|"Rejected"), createdAt, business{businessId,businessName,email,phoneNumber,city,description} } ]` |
| 25 | `PATCH DemandResponses/user/{responseId}/accept` | User | — | `success, message` |

### Admin — categories — `src/services/admin.ts`

| # | Method & path | Who | Request | Reads |
|---|---|---|---|---|
| 26 | `POST categories` | Admin | **multipart**: `categoryName, description, Image` | `success, message` |
| 27 | `PATCH categories/{id}` | Admin | **multipart**: `categoryName, description, Image` | `success, message` |
| 28 | `PATCH categories/{id}/status` | Admin | `isActive` | `success, message` |
| 29 | `DELETE categories/{id}` | Admin | — | `success, message` |

### Admin — businesses — `src/services/admin.ts`

| # | Method & path | Who | Request body | Reads |
|---|---|---|---|---|
| 30 | `GET businesses/admin/all` | Admin | — | `[Business]` incl. `status, submittedOn/createdAt, ownerName?` |
| 31 | `GET businesses/admin/pending` | Admin | — | `[Business]` |
| 32 | `GET businesses/admin/{id}` | Admin | — | `Business` |
| 33 | `PATCH businesses/admin/{id}/approve` | Admin | — | `success, message` |
| 34 | `PATCH businesses/admin/{id}/reject` | Admin | `rejectionReason` | `success, message` |
| 35 | `PATCH businesses/admin/{id}/suspend` | Admin | — | `success, message` |

### Plans — `src/services/plans.ts`

| # | Method & path | Who | Request body | Reads |
|---|---|---|---|---|
| 36 | `GET plans` | Business, Admin | — | `[ { planId, planName, price, durationInDays, description, isActive, features[{planFeatureId, featureName, featureValue}] } ]`. A feature named `OriginalPrice` is used as the strike-through price. Free plan = `price == 0`. |
| 37 | `GET plans/{id}` | Business, Admin | — | `Plan` |
| 38 | `POST plans` | Admin | `planName, price, durationInDays, description?` | `planId` |
| 39 | `PATCH plans/{id}` | Admin | `planName?, price?, durationInDays?, description?` | `success, message` |
| 40 | `PATCH plans/{id}/status` | Admin | `isActive` | `success, message` |
| 41 | `POST plans/{id}/features` | Admin | `featureName, featureValue?` | `planFeatureId` |
| 42 | `PATCH plans/features/{featureId}` | Admin | `featureName, featureValue?` | `success, message` |
| 43 | `DELETE plans/features/{featureId}` | Admin | — | `success, message` |

### Subscriptions & payments — `src/services/subscriptions.ts`

| # | Method & path | Who | Request body | Reads from `data` |
|---|---|---|---|---|
| 44 | `POST subscriptions/choose` | Business | `planId` | `subscription{subscriptionId, planId, planName, status, startDate, endDate}`, `razorpayOrder{orderId, keyId, amountInPaise, currency, planName}` (**`null` for free plan**) |
| 45 | `POST payments/verify` | Business | `razorpayOrderId, razorpayPaymentId, razorpaySignature` | `paymentId, amount, status, commissionAmount?, netAmount?` |
| 46 | `GET subscriptions/my` | Business | — | `subscriptionId, planId, planName, status, price, startDate, endDate, plan{...}`. **404 = none.** |
| 47 | `GET subscriptions/my/history` | Business | — | `[same as 46]` |
| 48 | `GET payments/my` | Business | — | `[ { paymentId, subscriptionId, amount, status, razorpayOrderId, razorpayPaymentId, createdAt, planName } ]` |

Razorpay checkout runs in a WebView (`src/app/plans/payment.tsx`) using `keyId` and `orderId` from #44, then calls #45 with the three values Razorpay returns.

## Known mismatches at backend `422d710` — check whether they are still there

| # | Endpoint | Frontend does | Backend (at `422d710`) did | Effect |
|---|---|---|---|---|
| 1 | `POST Businesses` | Sends no `Services[0]` when Service is left empty | Requires at least 1 service | 400 if user skips Service |
| 2 | `POST Demands` | `description` optional | `Description` required | 400 if left blank |
| 3 | `PATCH User/profile` | Sends `email` | `UpdateProfileRequestDto` has no `Email` | Email silently not saved |
| 4 | `GET subscriptions/my` | Reads `price` | Sends `planPrice` | Price not shown |
| 5 | `GET subscriptions/my/history` | Reads `price` | Sends `planPrice` | Price not shown |
| 6 | `GET payments/my` | Reads `razorpayPaymentId` | Sends `paymentIdFromGateway` | Payment ID not shown |

Also faked on the frontend side (not backend bugs, but the backend may want to provide real data): fixed Pune coordinates for every new business, `business@example.com` when email is blank, hardcoded Vapi address on every demand, "⭐ 4.5 / 25 reviews", "Business Owner" name.

## What the backend Claude should do

1. Report the backend's current git commit and whether it is newer than `422d710`. Check that the deployed server at `api.connectguru.in` runs this same code. Without a token, a route that exists answers 401; a missing route answers 404.
2. For each of the 48 calls above, check in the controllers and DTOs: the route exists, the HTTP method matches (the frontend uses **PATCH**, not PUT, for every update), the request field names bind, and the response contains the fields in "Reads".
3. Check the multipart field names in #19, #20, #26 and #27 against the `[FromForm]` DTOs, including `Services[i].*`, `CategoryIds`, `Images`, `NewImages` and `RemoveImageIds`.
4. Recheck the 6 known mismatches and say for each one whether it is fixed or still present.
5. List backend endpoints that no frontend call uses.
6. Output: one table (call # → ✅ match / ⚠️ partial / ❌ missing, with the reason), then a short list of fixes, saying which side each fix belongs on.
7. Change nothing unless asked. Audit only.
