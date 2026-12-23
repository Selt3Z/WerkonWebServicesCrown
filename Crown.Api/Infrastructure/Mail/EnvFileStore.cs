namespace Crown.Infrastructure.Mail;

/// <summary>Пишет ключи в .env репозитория (монтируется в API как /update/repo).</summary>
public static class EnvFileStore
{
    public static void Upsert(string envPath, IReadOnlyDictionary<string, string?> values)
    {
        var lines = File.Exists(envPath)
            ? File.ReadAllLines(envPath).ToList()
            : [];

        foreach (var (key, raw) in values)
        {
            var encoded = Encode(raw);
            var prefix = key + "=";
            var index = lines.FindIndex(l =>
                l.StartsWith(prefix, StringComparison.Ordinal)
                || l.StartsWith("# " + prefix, StringComparison.Ordinal));

            if (encoded is null)
            {
                if (index >= 0)
                {
                    lines.RemoveAt(index);
                }

                continue;
            }

            var line = prefix + encoded;
            if (index >= 0)
            {
                lines[index] = line;
            }
            else
            {
                if (lines.Count > 0 && lines[^1].Length > 0)
                {
                    lines.Add(string.Empty);
                }

                lines.Add(line);
            }
        }

        var dir = Path.GetDirectoryName(envPath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        File.WriteAllLines(envPath, lines);
    }

    private static string? Encode(string? value)
    {
        if (value is null)
        {
            return null;
        }

        // Перевод строки дописал бы чужой ключ в .env.
        if (value.IndexOfAny(['\r', '\n', '\0']) >= 0)
        {
            throw new ArgumentException("Значение .env не должно содержать перевод строки.");
        }

        if (value.Length == 0)
        {
            return string.Empty;
        }

        // Кавычки, если есть пробел/# или спецсимволы — иначе docker compose обрежет хвост.
        if (value.IndexOfAny([' ', '#', '"', '\'', '\\', '$']) < 0)
        {
            return value;
        }

        return "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
    }
}
