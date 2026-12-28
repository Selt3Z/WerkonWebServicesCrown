using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Crown.Infrastructure.Api;
using Crown.Infrastructure.Audit;
using Crown.Infrastructure.Authorization;
using Crown.Infrastructure.Backups;
using Crown.Infrastructure.Export;
using Crown.Infrastructure.Identity;
using Crown.Infrastructure.Import;
using Crown.Infrastructure.Persistence;
using Crown.Infrastructure.Pdf;
using Crown.Infrastructure.Settings;
using Crown.Infrastructure.Time;
using Crown.Infrastructure.Diagnostics;
using Crown.Infrastructure.HostOps;
using Crown.Infrastructure.Warehouse;
using Crown.Infrastructure.Attachments;
using Crown.Infrastructure.Mail;
using Crown.Infrastructure.Pbiot;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Server.Kestrel.Core;

var builder = WebApplication.CreateBuilder(args);

// Тело больше настройки должно дойти до проверки лимита и вернуть понятную ошибку, а не оборваться.
builder.WebHost.ConfigureKestrel(options =>
    options.Limits.MaxRequestBodySize = AttachmentStorageOptions.HardRequestBodyBytes);
builder.Services.Configure<FormOptions>(options =>
    options.MultipartBodyLengthLimit = AttachmentStorageOptions.HardRequestBodyBytes);

PdfFontRegistry.EnsureInitialized();

builder.Services.AddControllers(o => o.Filters.Add<Crown.Infrastructure.Api.CapitalizeTextFilter>())
    .AddJsonOptions(o =>
    {
        // Web шлёт enum строкой (JsonStringEnumConverter) — без этого Create падает: «The request field is required».
        o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
    });
builder.Services.AddOpenApi();

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<AuditEntryFactory>();
builder.Services.AddScoped<AuditSaveChangesInterceptor>();
builder.Services.AddScoped<Crown.Infrastructure.Persistence.StringLengthSaveChangesInterceptor>();

var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException(
        "Connection string 'DefaultConnection' is not configured. " +
        "Set the ConnectionStrings__DefaultConnection environment variable (see .env.example).");

builder.Services.AddDbContext<AppDbContext>((serviceProvider, options) =>
    options.UseNpgsql(connectionString)
        .AddInterceptors(
            serviceProvider.GetRequiredService<Crown.Infrastructure.Persistence.StringLengthSaveChangesInterceptor>(),
            serviceProvider.GetRequiredService<AuditSaveChangesInterceptor>()));

builder.Services
    .AddIdentity<ApplicationUser, IdentityRole<Guid>>(options =>
    {
        options.User.RequireUniqueEmail = false;
        options.Password.RequiredLength = 8;
        options.Password.RequireDigit = true;
        options.Password.RequireLowercase = true;
        options.Password.RequireUppercase = false;
        options.Password.RequireNonAlphanumeric = false;
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
    })
    .AddEntityFrameworkStores<AppDbContext>()
    .AddDefaultTokenProviders();

builder.Services.ConfigureApplicationCookie(options =>
{
    options.Cookie.Name = "Crown.Auth";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
    options.SlidingExpiration = true;
    options.ExpireTimeSpan = TimeSpan.FromDays(14);
    options.Events.OnRedirectToLogin = context =>
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        return Task.CompletedTask;
    };
    options.Events.OnRedirectToAccessDenied = context =>
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return Task.CompletedTask;
    };
    // Деактивация должна рвать cookie сразу, не через 14 дней.
    options.Events.OnValidatePrincipal = async context =>
    {
        var users = context.HttpContext.RequestServices.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await users.GetUserAsync(context.Principal!);
        if (user is null || !user.IsActive)
        {
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync(IdentityConstants.ApplicationScheme);
        }
    };
});

builder.Services.AddAuthorization(options =>
{
    // Новый endpoint без [AllowAnonymous] больше не станет публичным по забывчивости.
    options.FallbackPolicy = new AuthorizationPolicyBuilder()
        .RequireAuthenticatedUser()
        .Build();

    options.AddPolicy(AuthorizationPolicies.BusinessData, policy =>
        policy.RequireRole(AppRoles.BusinessUsers));

    options.AddPolicy(AuthorizationPolicies.ManageUsers, policy =>
        policy.RequireRole(AppRoles.CanManageUsers));

    options.AddPolicy(AuthorizationPolicies.ManageWarehouse, policy =>
        policy.RequireRole(AppRoles.CanManageWarehouse));

    options.AddPolicy(AuthorizationPolicies.ManagePartsCatalog, policy =>
        policy.RequireRole(AppRoles.CanManagePartsCatalog));

    options.AddPolicy(AuthorizationPolicies.ViewAuditLog, policy =>
        policy.RequireRole(AppRoles.CanViewAuditLog));

    options.AddPolicy(AuthorizationPolicies.HardDeleteRecords, policy =>
        policy.Requirements.Add(new HardDeleteRequirement()));

    options.AddPolicy(AuthorizationPolicies.ManageBusinessRecords, policy =>
        policy.RequireRole(AppRoles.CanManageBusinessRecords));
});
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("login", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 10,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));

    // Restore / backup / power / update — тяжёлые и опасные операции.
    options.AddPolicy("system-ops", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            httpContext.User.Identity?.Name
            ?? httpContext.Connection.RemoteIpAddress?.ToString()
            ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 20,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
});

builder.Services.AddSingleton<IAuthorizationHandler, HardDeleteAuthorizationHandler>();
builder.Services.Configure<BackupOptions>(
    builder.Configuration.GetSection(BackupOptions.SectionName));
builder.Services.AddScoped<BackupStatusReader>();
builder.Services.AddSingleton<BackupCatalogService>();
builder.Services.AddSingleton<NetworkInfoReader>();
builder.Services.AddScoped<DatabaseRestoreService>();
builder.Services.AddScoped<ManualBackupService>();
// GitHub-обновление из UI удалено; HostOps — только docker/power/netplan.
builder.Services.Configure<HostOpsOptions>(
    builder.Configuration.GetSection(HostOpsOptions.SectionName));
builder.Services.AddSingleton<HostPowerService>();
builder.Services.AddSingleton<NetplanHostService>();
builder.Services.Configure<SupportOptions>(
    builder.Configuration.GetSection(SupportOptions.SectionName));
builder.Services.AddHttpClient(nameof(SystemDiagnosticsService));
builder.Services.AddScoped<SystemDiagnosticsService>();
builder.Services.AddHostedService<AuditRetentionHostedService>();
builder.Services.AddScoped<Crown.Infrastructure.Documentation.DocumentationTrashPurgeService>();
builder.Services.AddHostedService<Crown.Infrastructure.Documentation.DocumentationTrashRetentionHostedService>();
builder.Services.AddScoped<Crown.Infrastructure.Documentation.DocumentationInboxSyncService>();
builder.Services.AddHostedService<Crown.Infrastructure.Documentation.DocumentationInboxSyncHostedService>();

builder.Services.AddSingleton<AppTimeZone>();
builder.Services.AddSingleton<WarehouseInventoryPdfGenerator>();
builder.Services.AddScoped<AppSettingsService>();
builder.Services.AddScoped<SmtpSettingsService>();
builder.Services.AddScoped<PbiotAccountService>();
builder.Services.AddSingleton<PbiotJournal>();
builder.Services.AddSingleton<PbiotQuizService>();
builder.Services.AddSingleton<PbiotQuestionImportService>();
builder.Services.AddScoped<ISmtpMailSender, SmtpMailSender>();
builder.Services.AddScoped<RequestIgnoreMailService>();
builder.Services.AddHostedService<RequestIgnoreMailHostedService>();
builder.Services.AddScoped<DataExportService>();
builder.Services.AddScoped<CatalogPartImportService>();
builder.Services.AddScoped<WarehousePartImportService>();
builder.Services.AddScoped<EquipmentAssetImportService>();
builder.Services.AddScoped<BrigadeStoppageImportService>();
builder.Services.AddScoped<BrigadeInspectionImportService>();
builder.Services.AddScoped<SupervisorSummaryImportService>();
builder.Services.AddScoped<WarehouseStockService>();
builder.Services.AddScoped<Crown.Infrastructure.Requests.RequestAssetReservationService>();
builder.Services.AddScoped<Crown.Features.Summary.SummaryReportService>();
builder.Services.Configure<AttachmentStorageOptions>(
    builder.Configuration.GetSection(AttachmentStorageOptions.SectionName));
builder.Services.AddSingleton<AttachmentStorageService>();
builder.Services.AddSingleton<AttachmentPreviewService>();
builder.Services.AddHostedService<IdentitySeedHostedService>();
builder.Services.AddHealthChecks()
    .AddDbContextCheck<AppDbContext>("database", tags: ["ready"])
    .AddCheck<DatabaseMigrationHealthCheck>("database_migrations", tags: ["ready"]);

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    // API только во внутренней docker-сети за Caddy.
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

var app = builder.Build();

await DatabaseMigrationBootstrap.ApplyPendingMigrationsAsync(app);
await StoppageWorkItemSeed.SeedFromExistingStoppagesAsync(app);

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi().AllowAnonymous();
}

if (!builder.Configuration.GetValue<bool>("DisableHttpsRedirection"))
{
    app.UseHttpsRedirection();
}

app.UseForwardedHeaders();
app.UseMiddleware<SecurityHeadersMiddleware>();
app.UseAuthentication();
app.UseRateLimiter();
app.UseMiddleware<ApiExceptionMiddleware>();
app.UseMiddleware<SameOriginMutationMiddleware>();
app.UseAuthorization();
app.UseMiddleware<PbiotCandidateGateMiddleware>();

app.MapHealthChecks("/health", new HealthCheckOptions
{
    Predicate = _ => false
}).AllowAnonymous();

app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains("ready")
}).AllowAnonymous();

app.MapControllers();

app.Run();

public partial class Program;
