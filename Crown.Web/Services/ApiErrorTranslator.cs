using System.Text.Json;

namespace Crown.Web.Services;

/// <summary>
/// Разбор тела ошибки API и перевод кодов на русский.
/// API отдаёт либо { code, codes, message } (ApiErrorResponse), либо { error, message } (RequestsController),
/// либо стандартный ProblemDetails.
/// </summary>
public static class ApiErrorTranslator
{
    private static readonly Dictionary<string, string> Messages = new(StringComparer.OrdinalIgnoreCase)
    {
        ["invalid_credentials"] = "Неверный логин или пароль.",
        ["account_disabled"] = "Учётная запись отключена.",
        ["account_locked_out"] = "Учётная запись временно заблокирована из-за неудачных попыток входа.",
        ["login_credentials_required"] = "Введите логин и пароль.",

        ["phone_required"] = "Телефон обязателен.",
        ["body_required"] = "Текст заявки обязателен.",
        ["initiator_required"] = "Инициатор обязателен.",
        ["department_invalid"] = "Служба не найдена.",
        ["due_required"] = "Укажите новый срок.",
        ["due_in_past"] = "Срок исполнения не может быть раньше текущих даты и времени.",
        ["comment_required"] = "Для переноса срока нужен комментарий.",
        ["action_unknown"] = "Неизвестное действие.",
        ["concurrency"] = "Заявка изменена другим пользователем. Обновите страницу.",
        ["file_required"] = "Файл не передан.",
        ["file_too_large"] = "Файл слишком большой.",

        ["user_name_required"] = "Укажите логин.",
        ["display_name_required"] = "Укажите отображаемое имя.",
        ["role_required"] = "Выберите роль.",
        ["role_not_found"] = "Роль не найдена.",
        ["password_required"] = "Укажите пароль.",
        ["current_password_required"] = "Укажите текущий пароль.",
        ["current_password_invalid"] = "Текущий пароль указан неверно.",
        ["password_too_short"] = "Пароль слишком короткий (минимум 8 символов).",
        ["password_requires_digit"] = "В пароле нужна хотя бы одна цифра.",
        ["password_requires_lower"] = "В пароле нужна хотя бы одна строчная буква.",
        ["password_requires_upper"] = "В пароле нужна хотя бы одна заглавная буква.",
        ["password_requires_non_alphanumeric"] = "В пароле нужен хотя бы один спецсимвол.",
        ["duplicate_user_name"] = "Пользователь с таким логином уже существует.",
        ["invalid_user_name"] = "Недопустимый логин.",
        ["cannot_deactivate_own_account"] = "Нельзя отключить собственную учётную запись.",
        ["cannot_delete_own_account"] = "Нельзя удалить собственную учётную запись.",
        ["protected_admin_login_immutable"] = "Логин главного администратора менять нельзя.",
        ["protected_admin_role_immutable"] = "Роль главного администратора менять нельзя.",
        ["protected_admin_cannot_delete"] = "Главного администратора удалить нельзя.",
        ["role_immutable"] = "Роль можно менять только между «Подразделение», «Заказчик» и «Бригада». Для остальных создайте нового пользователя.",
        ["brigade_number_required"] = "Для роли «Бригада» укажите номер бригады.",
        ["brigade_workshop_required"] = "Для роли «Бригада» укажите цех.",
        ["brigade_number_too_long"] = "Номер бригады — не более 50 символов.",
        ["brigade_workshop_too_long"] = "Цех — не более 100 символов.",

        ["unsupported_currency"] = "Валюта не поддерживается.",
        ["invalid_time_zone"] = "Неизвестный часовой пояс.",
        ["warehouse_disabled"] = "Учёт оборудования отключён в настройках.",
        ["invalid_folder_name"] = "Некорректное имя папки.",
        ["folder_exists"] = "Папка с таким именем уже есть.",
        ["invalid_folder_move"] = "Нельзя переместить папку в саму себя или в её подпапку.",
        ["trash_clear_confirm_required"] = "Для очистки корзины введите подтверждение TRASH.",
        ["audit_log_clear_confirm_required"] = "Для очистки журнала введите подтверждение ОЧИСТИТЬ.",
        ["audit_log_clear_forbidden"] = "Очищать журнал может только администратор.",
        ["catalog_clear_confirm_required"] = "Для очистки справочника введите подтверждение ОЧИСТИТЬ.",
        ["catalog_clear_forbidden"] = "Очищать справочник может только администратор.",
        ["backup_already_running"] = "Резервное копирование уже выполняется.",
        ["backup_failed"] = "Не удалось создать резервную копию.",
        ["brigade_invalid"] = "Выберите бригаду (активный пользователь с ролью «Бригада»).",
        ["brigade_not_department"] = "Участник рейтинга должен иметь роль «Подразделение».",
        ["brigade_not_brigade"] = "Участник рейтинга должен иметь роль «Бригада».",
        ["stopped_by_required"] = "Укажите, кто остановил бригаду.",
        ["stopped_by_invalid"] = "Подразделение «кто остановил» не найдено.",
        ["stopped_by_not_department"] = "«Кто остановил» — только подразделение.",
        ["stopped_by_dept_required"] = "Сначала выберите подразделение, которое остановило.",
        ["stopped_by_person_invalid"] = "Сотрудник не найден в персонале выбранного подразделения.",
        ["stopped_by_person_inactive"] = "Выбранный остановивший неактивен.",
        ["remarks_required"] = "Добавьте хотя бы один пункт акта.",
        ["act_item_invalid"] = "Выбранный пункт акта не найден в справочнике.",
        ["act_item_text_required"] = "Укажите текст пункта.",
        ["internal_server_error"] = "Внутренняя ошибка сервера. Возможно, действие недоступно в текущем состоянии."
    };

    public static string Translate(string? code) =>
        !string.IsNullOrWhiteSpace(code) && Messages.TryGetValue(code, out var text) ? text : string.Empty;

    public static string DefaultForStatus(int status) => status switch
    {
        0 => "Сервер API недоступен. Повторите попытку позже.",
        400 => "Некорректный запрос.",
        401 => "Сессия истекла. Войдите заново.",
        403 => "Недостаточно прав для этого действия.",
        404 => "Не найдено.",
        409 => "Конфликт данных. Обновите страницу и повторите.",
        423 => "Учётная запись заблокирована.",
        429 => "Слишком много запросов. Подождите минуту.",
        >= 500 => "Ошибка сервера. Повторите попытку позже.",
        _ => $"Ошибка запроса ({status})."
    };

    public static string FromBody(int status, string? body)
    {
        if (!string.IsNullOrWhiteSpace(body))
        {
            try
            {
                using var doc = JsonDocument.Parse(body);
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    var root = doc.RootElement;

                    // 1) коды -> перевод.
                    var translated = new List<string>();
                    if (root.TryGetProperty("codes", out var codes) && codes.ValueKind == JsonValueKind.Array)
                    {
                        translated.AddRange(codes.EnumerateArray()
                            .Select(c => Translate(c.GetString()))
                            .Where(t => t.Length > 0));
                    }

                    foreach (var name in new[] { "code", "error", "errorCode" })
                    {
                        if (translated.Count == 0
                            && root.TryGetProperty(name, out var single)
                            && single.ValueKind == JsonValueKind.String)
                        {
                            var t = Translate(single.GetString());
                            if (t.Length > 0)
                            {
                                translated.Add(t);
                            }
                        }
                    }

                    if (translated.Count > 0)
                    {
                        // Для превышения лимита оставляем текст API: в нём актуальный размер из настроек.
                        if (root.TryGetProperty("error", out var errorCode)
                            && errorCode.ValueKind == JsonValueKind.String
                            && string.Equals(errorCode.GetString(), "file_too_large", StringComparison.OrdinalIgnoreCase)
                            && root.TryGetProperty("message", out var limitMessage)
                            && limitMessage.ValueKind == JsonValueKind.String
                            && !string.IsNullOrWhiteSpace(limitMessage.GetString()))
                        {
                            return limitMessage.GetString()!;
                        }

                        var translatedText = string.Join(" ", translated.Distinct());
                        if (root.TryGetProperty("details", out var details)
                            && details.ValueKind == JsonValueKind.String
                            && !string.IsNullOrWhiteSpace(details.GetString()))
                        {
                            return translatedText + "\n" + details.GetString();
                        }

                        return translatedText;
                    }

                    // 2) готовое сообщение (RequestsController отдаёт русский текст).
                    if (root.TryGetProperty("message", out var message)
                        && message.ValueKind == JsonValueKind.String
                        && !string.IsNullOrWhiteSpace(message.GetString()))
                    {
                        return message.GetString()!;
                    }

                    // 3) ProblemDetails от model validation.
                    if (root.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Object)
                    {
                        var first = errors.EnumerateObject()
                            .SelectMany(p => p.Value.ValueKind == JsonValueKind.Array
                                ? p.Value.EnumerateArray().Select(v => v.GetString())
                                : [])
                            .FirstOrDefault(s => !string.IsNullOrWhiteSpace(s));
                        if (first is not null)
                        {
                            return first;
                        }
                    }
                }
            }
            catch (JsonException)
            {
                // Тело не JSON — используем текст по статусу.
            }
        }

        return DefaultForStatus(status);
    }
}
