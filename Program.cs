using Connect_Guru.Configuration;
using Connect_Guru.Repositories;
using Connect_Guru.Services;
using Connect_Guru.Services.Loyalty;
using Connect_Guru.Controllers.AdminPanel;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using System.Text;

var builder = WebApplication.CreateBuilder(args);

// ──────────────────────────────────────────────────────────────────
// 1. MVC (existing web views)
// ──────────────────────────────────────────────────────────────────
builder.Services.AddControllersWithViews();

// ──────────────────────────────────────────────────────────────────
// 2. API Controllers (JSON responses for mobile app)
// ──────────────────────────────────────────────────────────────────
builder.Services.AddControllers();

// ──────────────────────────────────────────────────────────────────
// 3. Dependency Injection — Repository & Service
// ──────────────────────────────────────────────────────────────────
builder.Services.AddScoped<UserRepository>();
builder.Services.AddScoped<AuthService>();
builder.Services.AddScoped<CategoryRepository>();
builder.Services.AddScoped<BusinessRepository>();
builder.Services.AddScoped<DemandRepository>();
builder.Services.AddScoped<DemandResponseRepository>();
builder.Services.AddScoped<PlanRepository>();
builder.Services.AddScoped<SubscriptionRepository>();
builder.Services.AddScoped<PaymentRepository>();
builder.Services.AddScoped<ReviewRepository>();
builder.Services.AddScoped<EngagementRepository>();
builder.Services.AddScoped<InquiryRepository>();
builder.Services.AddScoped<ProductRepository>();
builder.Services.AddScoped<NotificationRepository>();
builder.Services.AddScoped<AdvertisementRepository>();
builder.Services.AddScoped<DemandSocialRepository>();
builder.Services.AddScoped<NotificationService>();
builder.Services.AddScoped<PlanTierService>();
builder.Services.AddScoped<BusinessDtoComposer>();
builder.Services.AddSingleton<ImageStorageService>();

// Admin web dashboard (/admin): reporting + moderation over the existing tables (no schema changes)
builder.Services.AddSingleton<AdminSchemaInfo>();
builder.Services.AddScoped<AdminDashboardRepository>();

// Loyalty & rewards platform (Connect_Guru_Visual_Project_Brief.pdf, tables from migration 004)
builder.Services.AddSingleton<LoyaltyDb>();
builder.Services.AddSingleton<LoyaltySettingsService>();
builder.Services.AddScoped<ClaimService>();
builder.Services.AddScoped<WalletService>();
builder.Services.AddScoped<MarketplaceService>();
builder.Services.AddScoped<MerchantService>();
builder.Services.AddScoped<SupportService>();
builder.Services.AddScoped<DeviceService>();
builder.Services.AddScoped<LoyaltyAdminService>();
builder.Services.AddScoped<LoyaltyJobs>();
builder.Services.AddHostedService<LoyaltyBackgroundService>();

// ──────────────────────────────────────────────────────────────────
// 3b. Razorpay -- strongly-typed config + typed HttpClient
// ──────────────────────────────────────────────────────────────────
builder.Services.Configure<RazorpaySettings>(builder.Configuration.GetSection("Razorpay"));
builder.Services.AddHttpClient<RazorpayService>();

// ──────────────────────────────────────────────────────────────────
// 3c. Phone OTP registration/login -- strongly-typed config, in-memory OTP cache, typed HttpClient
// ──────────────────────────────────────────────────────────────────
builder.Services.AddMemoryCache();
builder.Services.Configure<SmsSettings>(builder.Configuration.GetSection("ArihantSms"));
builder.Services.AddScoped<SmsService>();
builder.Services.AddSingleton<OtpService>();

// ──────────────────────────────────────────────────────────────────
// 4. JWT Authentication
// ──────────────────────────────────────────────────────────────────
var jwtSettings  = builder.Configuration.GetSection("JwtSettings");
var secretKey    = jwtSettings["SecretKey"]
    ?? throw new InvalidOperationException("JwtSettings:SecretKey is not configured in appsettings.json");

builder.Services.AddAuthentication(options =>
{
    options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultChallengeScheme    = JwtBearerDefaults.AuthenticationScheme;
})
// Cookie login for the admin web dashboard only (/admin). The mobile API keeps using JWT (the default above).
.AddCookie(AdminAuth.Scheme, options =>
{
    options.Cookie.Name         = "cg_admin";
    options.Cookie.HttpOnly     = true;
    options.Cookie.SameSite     = SameSiteMode.Lax;
    options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
    options.LoginPath           = "/admin/login";
    options.LogoutPath          = "/admin/logout";
    options.AccessDeniedPath    = "/admin/login";
    options.ExpireTimeSpan      = TimeSpan.FromHours(12);
    options.SlidingExpiration   = true;
})
.AddJwtBearer(options =>
{
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer           = true,
        ValidateAudience         = true,
        ValidateLifetime         = true,
        ValidateIssuerSigningKey = true,
        ValidIssuer              = jwtSettings["Issuer"],
        ValidAudience            = jwtSettings["Audience"],
        IssuerSigningKey         = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secretKey)),
        ClockSkew                = TimeSpan.Zero   // No grace period on token expiry
    };
});

builder.Services.AddAuthorization();

// ──────────────────────────────────────────────────────────────────
// Build
// ──────────────────────────────────────────────────────────────────
var app = builder.Build();

// ──────────────────────────────────────────────────────────────────
// Middleware Pipeline
// ──────────────────────────────────────────────────────────────────
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseStaticFiles();

app.UseRouting();

// Authentication MUST come before Authorization
app.UseAuthentication();
app.UseAuthorization();

// ──────────────────────────────────────────────────────────────────
// Routes
// ──────────────────────────────────────────────────────────────────

// API controllers (mobile app)
app.MapControllers();

// MVC views (existing)
app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");

app.Run();
