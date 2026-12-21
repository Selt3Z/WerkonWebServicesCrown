using System.Text;

namespace Crown.Infrastructure.Identity;

/// <summary>Логин из названия: кириллица в латиницу, нижний регистр, только [a-z0-9].</summary>
public static class LoginTransliterator
{
    private static readonly Dictionary<char, string> Map = new()
    {
        ['а'] = "a", ['б'] = "b", ['в'] = "v", ['г'] = "g", ['д'] = "d",
        ['е'] = "e", ['ё'] = "e", ['ж'] = "zh", ['з'] = "z", ['и'] = "i",
        ['й'] = "y", ['к'] = "k", ['л'] = "l", ['м'] = "m", ['н'] = "n",
        ['о'] = "o", ['п'] = "p", ['р'] = "r", ['с'] = "s", ['т'] = "t",
        ['у'] = "u", ['ф'] = "f", ['х'] = "h", ['ц'] = "ts", ['ч'] = "ch",
        ['ш'] = "sh", ['щ'] = "sch", ['ъ'] = "", ['ы'] = "y", ['ь'] = "",
        ['э'] = "e", ['ю'] = "yu", ['я'] = "ya"
    };

    public static string FromDisplayName(string? displayName)
    {
        var source = (displayName ?? string.Empty).Trim().ToLowerInvariant();
        var sb = new StringBuilder(source.Length);
        foreach (var ch in source)
        {
            if (Map.TryGetValue(ch, out var mapped))
            {
                sb.Append(mapped);
            }
            else if (ch is >= 'a' and <= 'z' or >= '0' and <= '9')
            {
                sb.Append(ch);
            }
        }

        // Логин Identity не должен быть пустым, если в названии не осталось букв.
        return sb.Length == 0 ? "zakazchik" : sb.ToString();
    }
}
