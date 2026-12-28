using System.Collections;
using System.Reflection;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Crown.Infrastructure.Api;

/// <summary>
/// Первая буква свободного текста — заглавная, на всех запросах записи.
/// Не трогаем логины, пароли, почту, коды, телефоны, поиск, имена файлов/папок и ключи (имя с «Id»).
/// </summary>
public sealed class CapitalizeTextFilter : IActionFilter
{
    private static readonly string[] SkipParts =
        ["password", "username", "login", "email", "code", "phone", "search", "query", "token", "path", "file", "folder", "key", "host", "url"];

    public void OnActionExecuting(ActionExecutingContext context)
    {
        var method = context.HttpContext.Request.Method;
        if (HttpMethods.IsGet(method) || HttpMethods.IsHead(method))
        {
            return;
        }

        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        foreach (var arg in context.ActionArguments.Values)
        {
            Visit(arg, seen, 0);
        }
    }

    public void OnActionExecuted(ActionExecutedContext context)
    {
    }

    private static bool Skip(string name) =>
        name.EndsWith("Id", StringComparison.OrdinalIgnoreCase)
        || name.Equals("User", StringComparison.OrdinalIgnoreCase)
        || name.Equals("From", StringComparison.OrdinalIgnoreCase)
        || SkipParts.Any(p => name.Contains(p, StringComparison.OrdinalIgnoreCase));

    private static void Visit(object? value, HashSet<object> seen, int depth)
    {
        if (value is null || depth > 6 || value is string || value.GetType().IsValueType || !seen.Add(value))
        {
            return;
        }

        if (value is IDictionary dictionary)
        {
            // Ответы ПБиОТ и подобные словари «ключ → текст».
            foreach (var key in dictionary.Keys.Cast<object>().ToList())
            {
                if (dictionary[key] is string text)
                {
                    dictionary[key] = Capitalize(text);
                }
                else
                {
                    Visit(dictionary[key], seen, depth + 1);
                }
            }

            return;
        }

        if (value is IList list)
        {
            for (var i = 0; i < list.Count; i++)
            {
                if (list[i] is string text)
                {
                    list[i] = Capitalize(text);
                }
                else
                {
                    Visit(list[i], seen, depth + 1);
                }
            }

            return;
        }

        if (value is IEnumerable items)
        {
            foreach (var item in items)
            {
                Visit(item, seen, depth + 1);
            }

            return;
        }

        if (value.GetType().Namespace?.StartsWith("Crown.", StringComparison.Ordinal) != true)
        {
            return;
        }

        foreach (var prop in value.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!prop.CanRead || prop.GetIndexParameters().Length > 0 || Skip(prop.Name))
            {
                continue;
            }

            var current = prop.GetValue(value);
            if (prop.PropertyType == typeof(string) && prop.CanWrite && current is string text)
            {
                prop.SetValue(value, Capitalize(text));
            }
            else
            {
                Visit(current, seen, depth + 1);
            }
        }
    }

    /// <summary>Пробелы в начале сохраняем; дальше строку всё равно обрезают контроллеры.</summary>
    public static string Capitalize(string text)
    {
        var i = 0;
        while (i < text.Length && char.IsWhiteSpace(text[i]))
        {
            i++;
        }

        return i < text.Length && char.IsLower(text[i])
            ? text[..i] + char.ToUpper(text[i], System.Globalization.CultureInfo.GetCultureInfo("ru-RU")) + text[(i + 1)..]
            : text;
    }
}
