using Microsoft.AspNetCore.Identity;

namespace Crown.Infrastructure.Identity;

public sealed class ApplicationUser : IdentityUser<Guid>
{
    public string DisplayName { get; set; } = string.Empty;

    public bool IsActive { get; set; } = true;

    /// <summary>В списке исполнителей заявок (кому можно направить).</summary>
    public bool CanBeExecutor { get; set; } = true;

    /// <summary>Может подавать заявки на спецтехнику / транспортные заявки (RequestKind.SpecTech).</summary>
    public bool CanCreateTransportRequests { get; set; }

    /// <summary>Может добавлять/править единицы оборудования. Без флага — только запрос и держать чужое на балансе.</summary>
    public bool CanManageEquipment { get; set; }

    /// <summary>Видит пункт меню и страницу «Транспорт».</summary>
    public bool CanViewTransport { get; set; }

    /// <summary>Видит пункт меню и страницу «Спецтехника».</summary>
    public bool CanViewSpecialVehicles { get; set; }

    /// <summary>Видит пункт меню и страницу «Склад» (qty).</summary>
    public bool CanViewWarehouse { get; set; }

    /// <summary>Видит пункт меню и страницу «Сводка».</summary>
    public bool CanViewSummary { get; set; }

    /// <summary>
    /// Видит все заявки в системе (список + карточка), не только свои
    /// как инициатор/исполнитель. Не даёт workflow-права диспетчера.
    /// </summary>
    public bool CanViewAllRequests { get; set; }

    /// <summary>Добавлять, править и удалять персонал любого подразделения и бригады.</summary>
    public bool CanManageAllPersonnel { get; set; }

    /// <summary>Табель своего списка: мастер бригады. Роль обычно «Подразделение».</summary>
    public bool CanFillTimesheet { get; set; }

    /// <summary>Табель распорядителя работ: все списки, правки без комментария.</summary>
    public bool CanManageTimesheets { get; set; }

    /// <summary>
    /// Рейтинг бригад: доступ к разделу + фигурант рейтинга
    /// (подразделение = бригада).
    /// </summary>
    public bool CanViewBrigadeRating { get; set; }

    /// <summary>Оператор рейтинга: может добавлять/править/удалять остановки.</summary>
    public bool CanOperateBrigadeRating { get; set; }

    /// <summary>Раздел документации пользователя виден + write в свой раздел.</summary>
    public bool DocumentationEnabled { get; set; } = true;

    /// <summary>Необязательный заголовок раздела документации; пусто — берём DisplayName.</summary>
    public string? DocumentationTitle { get; set; }

    /// <summary>Номер бригады (только роль Brigade; при уходе с роли очищается).</summary>
    public string? BrigadeNumber { get; set; }

    /// <summary>Цех бригады (только роль Brigade; при уходе с роли очищается).</summary>
    public string? BrigadeWorkshop { get; set; }

    /// <summary>
    /// Другое подразделение, которому уходит письмо, если заявка этого исполнителя висит без внимания.
    /// Только роль Department; при уходе с роли очищается.
    /// </summary>
    public Guid? IgnoreNotifyUserId { get; set; }

    public DateTime? LastActivityAtUtc { get; set; }
}
