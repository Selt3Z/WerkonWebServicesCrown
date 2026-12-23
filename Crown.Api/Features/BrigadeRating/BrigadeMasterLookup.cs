using System.Globalization;

namespace Crown.Features.BrigadeRating;

/// <summary>
/// ФИО мастера для строки рейтинга: сначала персонал бригады, иначе непустой снимок из остановок/проверок.
/// </summary>
internal static class BrigadeMasterLookup
{
    internal readonly record struct Person(string FullName, string? Position, bool IsActive);

    private static readonly StringComparer NameComparer =
        StringComparer.Create(CultureInfo.GetCultureInfo("ru-RU"), CompareOptions.IgnoreCase);

    /// <summary>
    /// Персонал бригады важнее снимка: сводка СВ и проверки без мастера иначе оставляют пустое ФИО,
    /// хотя в кадрах мастер есть. Неактивных не показываем.
    /// </summary>
    public static string Resolve(IEnumerable<Person>? personnel, IEnumerable<string?>? snapshotNames)
    {
        var fromPersonnel = FromPersonnel(personnel);
        if (fromPersonnel.Length > 0)
        {
            return fromPersonnel;
        }

        if (snapshotNames is null)
        {
            return string.Empty;
        }

        foreach (var raw in snapshotNames)
        {
            var name = raw?.Trim();
            if (!string.IsNullOrEmpty(name))
            {
                return name;
            }
        }

        return string.Empty;
    }

    /// <summary>
    /// Сначала должность с «мастер» (без помощников). Если таких нет — все активные сотрудники бригады:
    /// на проде должность часто пустая или «Мастер бригады».
    /// </summary>
    public static string FromPersonnel(IEnumerable<Person>? personnel)
    {
        if (personnel is null)
        {
            return string.Empty;
        }

        var active = personnel
            .Where(p => p.IsActive && !string.IsNullOrWhiteSpace(p.FullName))
            .Select(p => (Name: p.FullName.Trim(), Position: p.Position))
            .ToList();
        if (active.Count == 0)
        {
            return string.Empty;
        }

        var masters = active.Where(p => IsMasterPosition(p.Position)).ToList();
        var chosen = masters.Count > 0 ? masters : active;
        var names = chosen
            .Select(x => x.Name)
            .Distinct(NameComparer)
            .OrderBy(x => x, NameComparer)
            .ToList();
        return string.Join(", ", names);
    }

    /// <summary>Должность мастера: регистр и пробелы не важны; «помощник мастера» не считаем мастером.</summary>
    public static bool IsMasterPosition(string? position)
    {
        if (string.IsNullOrWhiteSpace(position))
        {
            return false;
        }

        var p = position.Trim();
        if (p.Contains("помощ", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return p.Contains("мастер", StringComparison.OrdinalIgnoreCase);
    }
}
