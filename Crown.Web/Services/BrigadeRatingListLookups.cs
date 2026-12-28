using Crown.Web.Models;

namespace Crown.Web.Services;

/// <summary>Справочник бригад/цехов для фильтров списков рейтинга.</summary>
public static class BrigadeRatingListLookups
{
    public static bool SameWorkshop(string? a, string? b)
    {
        var x = a?.Trim();
        var y = b?.Trim();
        return !string.IsNullOrEmpty(x)
            && !string.IsNullOrEmpty(y)
            && string.Equals(x, y, StringComparison.OrdinalIgnoreCase);
    }

    public static string? NormalizeWorkshop(string? workshop)
    {
        var value = workshop?.Trim();
        return string.IsNullOrEmpty(value) ? null : value;
    }

    public static async Task<BrigadeRatingListFilterState> LoadAsync(
        CrownApiClient api,
        HttpContext http,
        string? workshop,
        Guid? brigadeUserId)
    {
        var result = await api.GetAsync<List<BrigadeParticipant>>(
            "api/brigade-rating/brigades",
            http.RequestAborted);
        var brigades = result.Data ?? [];
        var workshops = brigades
            .Select(b => b.Workshop?.Trim())
            .Where(w => !string.IsNullOrEmpty(w))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(w => w, StringComparer.Create(new System.Globalization.CultureInfo("ru-RU"), true))
            .Cast<string>()
            .ToList();

        var normalized = NormalizeWorkshop(workshop);
        // Если в query цех в другом регистре — подставляем каноническое имя из списка.
        if (normalized is not null)
        {
            normalized = workshops.FirstOrDefault(w => SameWorkshop(w, normalized)) ?? normalized;
        }

        var alignedBrigade = brigadeUserId is Guid bid && bid != Guid.Empty ? bid : (Guid?)null;
        if (alignedBrigade is Guid selected && normalized is not null)
        {
            var brigade = brigades.FirstOrDefault(b => b.Id == selected);
            if (brigade is null || !SameWorkshop(brigade.Workshop, normalized))
            {
                alignedBrigade = null;
            }
        }

        return new BrigadeRatingListFilterState
        {
            Brigades = brigades,
            Workshops = workshops,
            Workshop = normalized,
            BrigadeUserId = alignedBrigade
        };
    }
}

public sealed class BrigadeRatingListFilterState
{
    public List<BrigadeParticipant> Brigades { get; init; } = [];
    public List<string> Workshops { get; init; } = [];
    public string? Workshop { get; init; }
    public Guid? BrigadeUserId { get; init; }
}

public sealed class BrigadeRatingWorkshopBrigadeFilterVm
{
    public string Period { get; init; } = "month";
    public DateOnly? From { get; init; }
    public DateOnly? To { get; init; }
    public int? Year { get; init; }
    public int? Month { get; init; }
    public string? Workshop { get; init; }
    public Guid? BrigadeUserId { get; init; }
    public IReadOnlyList<string> Workshops { get; init; } = [];
    public IReadOnlyList<BrigadeParticipant> Brigades { get; init; } = [];
}
