using Crown.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Crown.Features.BrigadeRating;

/// <summary>Фильтр списков рейтинга по текущему цеху бригады (ApplicationUser.BrigadeWorkshop).</summary>
internal static class BrigadeListWorkshopFilter
{
    public static string? Normalize(string? workshop)
    {
        var value = workshop?.Trim();
        return string.IsNullOrEmpty(value) ? null : value;
    }

    /// <summary>null = фильтр не задан; пустой список = ни одна бригада не в этом цехе.</summary>
    public static async Task<List<Guid>?> BrigadeIdsAsync(
        AppDbContext db,
        string? workshop,
        CancellationToken cancellationToken)
    {
        var key = Normalize(workshop);
        if (key is null)
        {
            return null;
        }

        var lower = key.ToLower();
        return await db.Users.AsNoTracking()
            .Where(u => u.BrigadeWorkshop != null && u.BrigadeWorkshop.Trim().ToLower() == lower)
            .Select(u => u.Id)
            .ToListAsync(cancellationToken);
    }
}
