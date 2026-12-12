using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Crown.Infrastructure.Persistence;

/// <summary>Проверяет HasMaxLength до записи, чтобы превышение длины не становилось ошибкой БД.</summary>
public sealed class StringLengthSaveChangesInterceptor : SaveChangesInterceptor
{
    private static readonly Dictionary<string, string> Labels = new(StringComparer.Ordinal)
    {
        ["Text"] = "Текст",
        ["Comment"] = "Комментарий",
        ["Name"] = "Название",
        ["FullName"] = "ФИО",
        ["Position"] = "Должность",
        ["DisplayName"] = "Отображаемое имя",
        ["UserName"] = "Логин",
        ["Phone"] = "Телефон",
        ["Notes"] = "Заметка",
        ["Note"] = "Примечание",
        ["Description"] = "Описание",
        ["Body"] = "Текст",
        ["FileName"] = "Имя файла",
        ["Well"] = "Скважина",
        ["MasterName"] = "ФИО мастера",
        ["CheckerName"] = "ФИО проверяющего",
        ["CheckerPosition"] = "Должность проверяющего",
        ["WorkDescription"] = "Выполняемая работа",
        ["FixResponsibleText"] = "Ответственный за устранение",
        ["FixResponsibleName"] = "Ответственный за устранение",
        ["FixReportText"] = "Отчёт об устранении",
        ["FixDateManualText"] = "Дата устранения",
        ["PrescriptionNumber"] = "№ предписания",
        ["BrigadeNumber"] = "Номер бригады",
        ["BrigadeWorkshop"] = "Цех",
        ["Reason"] = "Причина",
        ["Purpose"] = "Цель",
        ["Address"] = "Адрес",
        ["PlateNumber"] = "Госномер",
        ["Vin"] = "VIN",
        ["Code"] = "Код",
        ["Category"] = "Категория",
        ["Title"] = "Заголовок"
    };

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Validate(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        Validate(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    private static void Validate(DbContext? context)
    {
        if (context is null)
        {
            return;
        }

        foreach (var entry in context.ChangeTracker.Entries())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified))
            {
                continue;
            }

            foreach (var prop in entry.Properties)
            {
                if (prop.Metadata.ClrType != typeof(string))
                {
                    continue;
                }

                // У изменённой записи смотрим только реально изменённые поля.
                if (entry.State == EntityState.Modified && !prop.IsModified)
                {
                    continue;
                }

                var max = prop.Metadata.GetMaxLength();
                // Пункт справочника раньше не сохранялся длиннее 500: текст целиком шёл в журнал varchar(500).
                if (prop.Metadata.Name == "Text"
                    && entry.Entity is Crown.Domain.Entities.StoppageActItem or Crown.Domain.Entities.StoppageWorkItem)
                {
                    max = 500;
                }

                if (max is not int limit || prop.CurrentValue is not string value || value.Length <= limit)
                {
                    continue;
                }

                var label = Labels.TryGetValue(prop.Metadata.Name, out var known)
                    ? known
                    : prop.Metadata.Name;
                throw new StringLengthException($"Поле «{label}» длиннее {limit} символов.");
            }
        }
    }
}
