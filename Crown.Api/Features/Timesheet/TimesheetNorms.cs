namespace Crown.Features.Timesheet;

/// <summary>
/// Нормы из табеля ЦКРС: мастер 9+2, остальные 11 дневных либо 4 дневных и 7 ночных.
/// Смена 1 — строка без ночных (11), смена 2 — строка с ночными (4+7). У мастера в образце одна норма на обе смены.
/// </summary>
public static class TimesheetNorms
{
    public const int MasterCommentMinLength = 15;

    public static bool IsKnownCode(string? code) =>
        code is "1" or "2" or "В" or "ДП";

    public static bool TryHours(string? position, string code, out int dayHours, out int nightHours)
    {
        dayHours = 0;
        nightHours = 0;
        if (code is not ("1" or "2"))
        {
            return code is "В" or "ДП";
        }

        var kind = Classify(position);
        if (kind == PositionKind.Unknown)
        {
            return false;
        }

        if (kind == PositionKind.Master)
        {
            dayHours = 9;
            nightHours = 2;
            return true;
        }

        if (code == "1")
        {
            dayHours = 11;
            return true;
        }

        dayHours = 4;
        nightHours = 7;
        return true;
    }

    private static PositionKind Classify(string? position)
    {
        var p = (position ?? string.Empty).Trim().ToLowerInvariant();
        if (p.Length == 0)
        {
            return PositionKind.Unknown;
        }

        // «помощник бурильщика» содержит «бурильщик» — проверяем помощника и машиниста вместе с бурильщиком.
        if (p.Contains("мастер"))
        {
            return PositionKind.Master;
        }

        if (p.Contains("бурильщик") || p.Contains("машинист"))
        {
            return PositionKind.Crew;
        }

        return PositionKind.Unknown;
    }

    private enum PositionKind
    {
        Unknown,
        Master,
        Crew
    }
}
