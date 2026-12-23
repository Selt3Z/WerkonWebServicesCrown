using Crown.Domain.Entities;
using Crown.Infrastructure.Identity;
using Crown.Infrastructure.Persistence;
using Crown.Infrastructure.Settings;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Crown.Infrastructure.Pbiot;

public sealed class PbiotAccountService(
    UserManager<ApplicationUser> users,
    RoleManager<IdentityRole<Guid>> roles,
    AppDbContext db)
{
    public async Task EnsureAsync(CancellationToken cancellationToken = default)
    {
        if (!await roles.RoleExistsAsync(AppRoles.Candidate))
        {
            await roles.CreateAsync(new IdentityRole<Guid>(AppRoles.Candidate));
        }

        var user = await users.FindByNameAsync(PbiotAccount.UserName);
        if (user is null)
        {
            user = new ApplicationUser
            {
                Id = Guid.NewGuid(),
                UserName = PbiotAccount.UserName,
                DisplayName = PbiotAccount.DisplayName,
                Email = null,
                EmailConfirmed = false,
                IsActive = false,
                CanBeExecutor = false,
                DocumentationEnabled = false
            };

            // Пароль задаёт администратор в настройках. До этого учётка выключена.
            var created = await users.CreateAsync(user, NewUnknownPassword());
            if (!created.Succeeded)
            {
                throw new InvalidOperationException(
                    "Не удалось создать учётку test: " +
                    string.Join(", ", created.Errors.Select(x => x.Description)));
            }
        }

        if (!await users.IsInRoleAsync(user, AppRoles.Candidate))
        {
            await users.AddToRoleAsync(user, AppRoles.Candidate);
        }

        var passwordSet = await IsPasswordSetAsync(cancellationToken);
        var dirty = false;
        if (user.CanBeExecutor)
        {
            user.CanBeExecutor = false;
            dirty = true;
        }

        if (user.DocumentationEnabled)
        {
            user.DocumentationEnabled = false;
            dirty = true;
        }

        if (!string.Equals(user.DisplayName, PbiotAccount.DisplayName, StringComparison.Ordinal))
        {
            user.DisplayName = PbiotAccount.DisplayName;
            dirty = true;
        }

        // Пока пароль не задан — вход закрыт. После задания админом учётку не выключаем на рестарте.
        if (user.IsActive != passwordSet)
        {
            user.IsActive = passwordSet;
            dirty = true;
        }

        if (dirty)
        {
            await users.UpdateAsync(user);
        }
    }

    public async Task<bool> IsPasswordSetAsync(CancellationToken cancellationToken = default)
    {
        var row = await db.AppSettings.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Key == AppSettingKeys.PbiotPasswordSet, cancellationToken);
        return row is not null && string.Equals(row.Value, "true", StringComparison.OrdinalIgnoreCase);
    }

    public async Task SetPasswordAsync(string password, CancellationToken cancellationToken = default)
    {
        await EnsureAsync(cancellationToken);
        var user = await users.FindByNameAsync(PbiotAccount.UserName)
            ?? throw new InvalidOperationException("Учётка test не найдена.");

        var token = await users.GeneratePasswordResetTokenAsync(user);
        var reset = await users.ResetPasswordAsync(user, token, password);
        if (!reset.Succeeded)
        {
            throw new PbiotPasswordException(reset.Errors);
        }

        user.IsActive = true;
        await users.UpdateAsync(user);
        await users.UpdateSecurityStampAsync(user);
        await SetPasswordFlagAsync(true, cancellationToken);
    }

    public static bool IsPbiotUser(ApplicationUser user) =>
        string.Equals(user.UserName, PbiotAccount.UserName, StringComparison.OrdinalIgnoreCase);

    private async Task SetPasswordFlagAsync(bool set, CancellationToken cancellationToken)
    {
        var row = await db.AppSettings.FirstOrDefaultAsync(
            x => x.Key == AppSettingKeys.PbiotPasswordSet,
            cancellationToken);
        var value = set ? "true" : "false";
        if (row is null)
        {
            db.AppSettings.Add(new AppSetting { Key = AppSettingKeys.PbiotPasswordSet, Value = value });
        }
        else
        {
            row.Value = value;
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    private static string NewUnknownPassword() =>
        "T" + Guid.NewGuid().ToString("N") + "a1";
}

public sealed class PbiotPasswordException(IEnumerable<IdentityError> errors) : Exception
{
    public IReadOnlyList<IdentityError> Errors { get; } = errors.ToList();
}
