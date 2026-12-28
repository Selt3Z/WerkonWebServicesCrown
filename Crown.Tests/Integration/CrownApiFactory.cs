using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Crown.Infrastructure.Audit;
using Crown.Infrastructure.Identity;
using Crown.Infrastructure.Persistence;
using Crown.Infrastructure.Pbiot;

namespace Crown.Tests.Integration;

/// <summary>Реальный pipeline API, EF → InMemory. Штатный Identity-seed выключен, пользователей создаём сами.</summary>
public sealed class CrownApiFactory : WebApplicationFactory<Program>
{
    public const string AdminUserName = "admin";
    public const string AdminPassword = "Admin123!";
    public const string DepartmentUserName = "dept";
    public const string DepartmentPassword = "Dept123!";
    public const string PbiotUserName = "test";
    public const string PbiotPassword = "Test123!";

    public string PbiotLastAttemptPath { get; } =
        Path.Combine(Path.GetTempPath(), "crown-pbiot-tests", Guid.NewGuid().ToString("N"), "last-attempt.json");

    public string PbiotQuestionsPath { get; } =
        Path.Combine(Path.GetTempPath(), "crown-pbiot-tests", Guid.NewGuid().ToString("N"), "questions.json");

    public string PbiotJournalPath => PbiotQuestionsPath + ".journal.jsonl";

    public string BackupStatusPath { get; } =
        Path.Combine(Path.GetTempPath(), "crown-backup-tests", Guid.NewGuid().ToString("N"), "status.json");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:DefaultConnection",
            "Host=127.0.0.1;Port=5432;Database=crown_test;Username=u;Password=p");
        builder.UseSetting("DisableHttpsRedirection", "true");
        builder.UseSetting("Pbiot:LastAttemptPath", PbiotLastAttemptPath);
        builder.UseSetting("Pbiot:QuestionsPath", PbiotQuestionsPath);
        builder.UseSetting("Pbiot:JournalPath", PbiotJournalPath);
        builder.UseSetting("Backup:StatusFilePath", BackupStatusPath);

        builder.ConfigureServices(services =>
        {
            var toRemove = services
                .Where(d =>
                    d.ServiceType == typeof(AppDbContext)
                    || d.ServiceType == typeof(DbContextOptions)
                    || d.ServiceType == typeof(DbContextOptions<AppDbContext>)
                    || (d.ServiceType.IsGenericType
                        && d.ServiceType.GetGenericTypeDefinition() == typeof(IDbContextOptionsConfiguration<>)
                        && d.ServiceType.GenericTypeArguments[0] == typeof(AppDbContext)))
                .ToList();

            foreach (var descriptor in toRemove)
            {
                services.Remove(descriptor);
            }

            // Фоновые джобы в интеграционных тестах не нужны: нет Postgres и SMTP.
            var hosted = services
                .Where(x => x.ServiceType == typeof(IHostedService))
                .ToList();
            foreach (var descriptor in hosted)
            {
                services.Remove(descriptor);
            }

            // Имя БД фиксируем один раз: иначе каждый DbContext получит свой InMemory и сид «пропадёт».
            var databaseName = $"crown-integration-{Guid.NewGuid():N}";
            services.AddDbContext<AppDbContext>((serviceProvider, options) =>
                options.UseInMemoryDatabase(databaseName)
                    .AddInterceptors(
                        serviceProvider.GetRequiredService<StringLengthSaveChangesInterceptor>(),
                        serviceProvider.GetRequiredService<AuditSaveChangesInterceptor>()));

            // Сид после снятия чужих IHostedService: иначе логин некого.
            services.AddHostedService<CrownTestSeedHostedService>();
        });
    }
}

/// <summary>Детерминированные учётки для cookie-логина. Пароли только тестовые, не из .env.</summary>
internal sealed class CrownTestSeedHostedService(IServiceProvider services) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync(cancellationToken);

        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        foreach (var roleName in AppRoles.All)
        {
            if (!await roleManager.RoleExistsAsync(roleName))
            {
                var roleResult = await roleManager.CreateAsync(new IdentityRole<Guid>(roleName));
                if (!roleResult.Succeeded)
                {
                    throw new InvalidOperationException(
                        $"Не удалось создать роль {roleName}: {FormatErrors(roleResult)}");
                }
            }
        }

        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        await EnsureUserAsync(
            userManager,
            CrownApiFactory.AdminUserName,
            CrownApiFactory.AdminPassword,
            "Administrator",
            AppRoles.Administrator);
        await EnsureUserAsync(
            userManager,
            CrownApiFactory.DepartmentUserName,
            CrownApiFactory.DepartmentPassword,
            "Department",
            AppRoles.Department);

        var pbiot = scope.ServiceProvider.GetRequiredService<Crown.Infrastructure.Pbiot.PbiotAccountService>();
        await pbiot.EnsureAsync(cancellationToken);
        await pbiot.SetPasswordAsync(CrownApiFactory.PbiotPassword, cancellationToken);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private static async Task EnsureUserAsync(
        UserManager<ApplicationUser> userManager,
        string userName,
        string password,
        string displayName,
        string role)
    {
        var user = await userManager.FindByNameAsync(userName);
        if (user is null)
        {
            user = new ApplicationUser
            {
                Id = Guid.NewGuid(),
                UserName = userName,
                DisplayName = displayName,
                Email = null,
                EmailConfirmed = false,
                IsActive = true
            };

            var createResult = await userManager.CreateAsync(user, password);
            if (!createResult.Succeeded)
            {
                throw new InvalidOperationException(
                    $"Не удалось создать тестового пользователя {userName}: {FormatErrors(createResult)}");
            }
        }

        if (!await userManager.IsInRoleAsync(user, role))
        {
            var roleResult = await userManager.AddToRoleAsync(user, role);
            if (!roleResult.Succeeded)
            {
                throw new InvalidOperationException(
                    $"Не удалось выдать роль {role} пользователю {userName}: {FormatErrors(roleResult)}");
            }
        }
    }

    private static string FormatErrors(IdentityResult result) =>
        string.Join(", ", result.Errors.Select(x => x.Description));
}
