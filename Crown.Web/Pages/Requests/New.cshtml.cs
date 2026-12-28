using System.Security.Claims;
using Crown.Web.Models;
using Crown.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Crown.Web.Pages.Requests;

[RequestSizeLimit(512 * 1024 * 1024)]
[RequestFormLimits(MultipartBodyLengthLimit = 512 * 1024 * 1024)]
public sealed class NewModel(CrownApiClient api, AppTime time) : PageModel
{
    [BindProperty]
    public InputModel Input { get; set; } = new();

    [BindProperty]
    public List<IFormFile> Files { get; set; } = [];

    /// <summary>Исполнители (Department + CanBeExecutor).</summary>
    public List<RequestAssignee> Assignees { get; private set; } = [];

    /// <summary>Инициаторы для админа: Department + Brigade + Customer.</summary>
    public List<RequestAssignee> Initiators { get; private set; } = [];

    public List<EquipmentRequestCategory> EquipmentCategories { get; private set; } = [];

    public List<SpecialVehicleTypeAvailability> SpecTypeAvailability { get; private set; } = [];

    public bool CanPickInitiator => User.IsInRole(AppRoles.Administrator);

    public bool IsAdmin => User.IsInRole(AppRoles.Administrator);

    /// <summary>СТ/оборудование временно только админу; остальным радио disabled.</summary>
    public bool CanPickSpecAndEquipmentKinds => IsAdmin;

    public bool CanCreateTransport =>
        User.IsInRole(AppRoles.Administrator)
        || User.IsInRole(AppRoles.Dispatcher)
        || User.FindFirst(CrownAuthHandler.CanCreateTransportClaim)?.Value == "1";

    public string CurrentUserDisplayName { get; private set; } = string.Empty;

    public Guid? CurrentUserId { get; private set; }

    public string? Error { get; private set; }

    /// <summary>Подсказка по окнам подачи для бригады (из настроек).</summary>
    public string? BrigadeWindowHint { get; private set; }

    /// <summary>Текущий лимит одного вложения, МБ.</summary>
    public int MaxAttachmentFileMb { get; private set; } = 100;

    /// <summary>min для datetime-local — не раньше текущего момента.</summary>
    public string DueAtMin => time.ToInput(time.Now);

    public sealed class InputModel
    {
        public string? Phone { get; set; }
        public string? DueAt { get; set; }
        public Guid? InitiatorUserId { get; set; }
        public Guid? ExecutorUserId { get; set; }
        /// <summary>manual | catalog</summary>
        public string BodyMode { get; set; } = "manual";
        public Guid? CatalogPartId { get; set; }
        public string? Body { get; set; }
        public ServiceRequestKind Kind { get; set; } = ServiceRequestKind.Other;
        public bool IsUrgent { get; set; }
        public string? RequestedEquipmentCategory { get; set; }
        public string? RequestedSpecialVehicleType { get; set; }
        public string? SpecOperation { get; set; }
        public string? SpecPlannedAt { get; set; }
    }

    public async Task<IActionResult> OnGetAsync()
    {
        CurrentUserDisplayName = ResolveDisplayName();
        CurrentUserId = Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var me) ? me : null;
        Input.DueAt = time.ToInput(time.Now.AddDays(1));
        return await LoadLookupsAsync() ?? Page();
    }

    /// <summary>Активные услуги/узлы каталога исполнителя — для второго выпадающего списка.</summary>
    public async Task<IActionResult> OnGetAssigneesAsync(Guid? initiatorUserId)
    {
        if (!CanPickInitiator)
        {
            return Forbid();
        }

        var url = initiatorUserId is Guid id && id != Guid.Empty
            ? $"api/requests/assignees?forUserId={id}"
            : "api/requests/assignees";
        var result = await api.GetAsync<List<RequestAssignee>>(url, HttpContext.RequestAborted);
        if (result.IsUnauthorized)
        {
            return Challenge();
        }

        var payload = (result.Data ?? []).Select(x => new { id = x.Id, userName = x.UserName, displayName = x.DisplayName });
        return new JsonResult(payload);
    }

    public async Task<IActionResult> OnGetServicesJsonAsync(Guid ownerUserId)
    {
        if (ownerUserId == Guid.Empty)
        {
            return new JsonResult(Array.Empty<object>());
        }

        var url = UiHelpers.BuildUrl(
            "api/catalog-parts",
            ("ownerUserId", ownerUserId.ToString()),
            ("activeFilter", "active"),
            ("skip", "0"),
            ("take", "500"));

        var result = await api.GetAsync<PagedResponse<CatalogPart>>(url, HttpContext.RequestAborted);
        if (result.IsUnauthorized)
        {
            return Challenge();
        }

        if (!result.Ok || result.Data is null)
        {
            return new JsonResult(Array.Empty<object>()) { StatusCode = 400 };
        }

        var payload = result.Data.Items.Select(x => new
        {
            id = x.Id,
            name = x.Name,
            code = x.Code,
            description = x.Description,
            slaHours = x.SlaHours
        });

        return new JsonResult(payload);
    }

    public async Task<IActionResult> OnPostAsync()
    {
        CurrentUserDisplayName = ResolveDisplayName();
        CurrentUserId = Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var me) ? me : null;
        var redirect = await LoadLookupsAsync();
        if (redirect is not null)
        {
            return redirect;
        }

        // СТ / оборудование временно только админу — чужой POST с этими Kind сбрасываем.
        if (!CanPickSpecAndEquipmentKinds
            && Input.Kind is ServiceRequestKind.SpecTech or ServiceRequestKind.Equipment)
        {
            Input.Kind = ServiceRequestKind.Other;
        }

        if (string.IsNullOrWhiteSpace(Input.Phone))
        {
            Error = "Телефон обязателен.";
            return Page();
        }

        if (!time.TryParseInput(Input.DueAt, out var dueAt))
        {
            Error = "Укажите срок исполнения (дата и время).";
            return Page();
        }

        if (dueAt < time.Now)
        {
            Error = "Срок исполнения не может быть раньше текущих даты и времени.";
            return Page();
        }

        if (CanPickInitiator && (Input.InitiatorUserId is null || Input.InitiatorUserId == Guid.Empty))
        {
            Error = "Выберите инициатора.";
            return Page();
        }

        if (Input.ExecutorUserId is null || Input.ExecutorUserId == Guid.Empty)
        {
            Error = "Выберите исполнителя.";
            return Page();
        }

        // Инициатор ≠ исполнитель (админ выбирает обоих; подразделение — само инициатор).
        Guid? initiatorId = CanPickInitiator ? Input.InitiatorUserId : CurrentUserId;
        if (initiatorId is Guid iid && iid == Input.ExecutorUserId)
        {
            Error = "Исполнитель не может совпадать с инициатором.";
            return Page();
        }

        if (Input.Kind == ServiceRequestKind.Equipment
            && string.IsNullOrWhiteSpace(Input.RequestedEquipmentCategory))
        {
            Error = "Выберите категорию оборудования.";
            return Page();
        }

        DateTimeOffset? specPlanned = null;
        if (Input.Kind == ServiceRequestKind.SpecTech)
        {
            if (!CanCreateTransport)
            {
                Error = "Нет права создавать транспортные заявки.";
                return Page();
            }

            if (string.IsNullOrWhiteSpace(Input.RequestedSpecialVehicleType))
            {
                Error = "Выберите тип спецтехники.";
                return Page();
            }

            if (!time.TryParseInput(Input.SpecPlannedAt, out var planned))
            {
                Error = "Укажите плановое время.";
                return Page();
            }

            specPlanned = planned;
        }

        var fromCatalog = string.Equals(Input.BodyMode, "catalog", StringComparison.OrdinalIgnoreCase);
        if (fromCatalog)
        {
            if (Input.CatalogPartId is null || Input.CatalogPartId == Guid.Empty)
            {
                Error = "Выберите услугу/узел из каталога исполнителя.";
                return Page();
            }

            var part = await api.GetAsync<CatalogPart>(
                $"api/catalog-parts/{Input.CatalogPartId}",
                HttpContext.RequestAborted);
            if (part.IsUnauthorized)
            {
                return Challenge();
            }

            if (!part.Ok || part.Data is null)
            {
                Error = part.Error ?? "Услуга/узел не найдены.";
                return Page();
            }

            if (part.Data.OwnerUserId != Input.ExecutorUserId.Value)
            {
                Error = "Услуга/узел не из каталога выбранного исполнителя.";
                return Page();
            }

            if (!part.Data.IsActive)
            {
                Error = "Услуга/узел неактивны.";
                return Page();
            }

            if (string.IsNullOrWhiteSpace(Input.Body))
            {
                Input.Body = string.IsNullOrWhiteSpace(part.Data.Description)
                    ? part.Data.Name
                    : $"{part.Data.Name}\n{part.Data.Description}";
            }
        }

        if (string.IsNullOrWhiteSpace(Input.Body))
        {
            Error = "Опишите заявку.";
            return Page();
        }

        var maxMb = await AttachmentLimitUi.LoadMbAsync(api, HttpContext.RequestAborted);
        MaxAttachmentFileMb = maxMb;
        var tooLarge = Files.FirstOrDefault(f => f.Length > AttachmentLimitUi.ToBytes(maxMb));
        if (tooLarge is not null)
        {
            Error = AttachmentLimitUi.TooLargeMessage(maxMb, tooLarge.FileName);
            return Page();
        }

        var created = await api.PostAsync<ServiceRequestDetail>(
            "api/requests",
            new CreateServiceRequestRequest
            {
                Phone = Input.Phone.Trim(),
                DueAt = dueAt,
                InitiatorUserId = CanPickInitiator ? Input.InitiatorUserId : null,
                ExecutorUserId = Input.ExecutorUserId.Value,
                Body = Input.Body.Trim(),
                Kind = Input.Kind,
                IsUrgent = Input.IsUrgent,
                RequestedEquipmentCategory = Input.Kind == ServiceRequestKind.Equipment
                    ? Input.RequestedEquipmentCategory?.Trim()
                    : null,
                RequestedSpecialVehicleType = Input.Kind == ServiceRequestKind.SpecTech
                    ? Input.RequestedSpecialVehicleType?.Trim()
                    : null,
                SpecOperation = Input.Kind == ServiceRequestKind.SpecTech ? Input.SpecOperation?.Trim() : null,
                SpecPlannedAt = specPlanned
            },
            HttpContext.RequestAborted);

        if (created.IsUnauthorized)
        {
            return Challenge();
        }

        if (!created.Ok || created.Data is null)
        {
            Error = created.Error;
            return Page();
        }

        var failed = new List<string>();
        foreach (var file in Files.Where(f => f.Length > 0))
        {
            var upload = await api.UploadAsync($"api/requests/{created.Data.Id}/attachments", file, HttpContext.RequestAborted);
            if (!upload.Ok)
            {
                failed.Add($"{file.FileName}: {upload.Error}");
            }
        }

        TempData["Ok"] = $"Заявка № {created.Data.Id} подана.";
        if (failed.Count > 0)
        {
            TempData["Warn"] = "Не все файлы загружены. " + string.Join("; ", failed);
        }

        return Redirect($"/requests/{created.Data.Id}");
    }

    private string ResolveDisplayName() =>
        User.FindFirst(CrownAuthHandler.DisplayNameClaim)?.Value
        ?? User.Identity?.Name
        ?? string.Empty;

    private async Task<IActionResult?> LoadLookupsAsync()
    {
        MaxAttachmentFileMb = await AttachmentLimitUi.LoadMbAsync(api, HttpContext.RequestAborted);

        // Админ выбирает инициатора — список исполнителей перезагружается в браузере.
        var assigneesUrl = !CanPickInitiator && CurrentUserId is Guid me
            ? $"api/requests/assignees?forUserId={me}"
            : Input.InitiatorUserId is Guid picked && picked != Guid.Empty
                ? $"api/requests/assignees?forUserId={picked}"
                : "api/requests/assignees";
        var assignees = await api.GetAsync<List<RequestAssignee>>(assigneesUrl, HttpContext.RequestAborted);
        if (assignees.IsUnauthorized)
        {
            return Challenge();
        }

        if (!assignees.Ok)
        {
            Error = assignees.Error;
            return null;
        }

        Assignees = assignees.Data ?? [];

        if (CanPickInitiator)
        {
            var initiators = await api.GetAsync<List<RequestAssignee>>(
                "api/requests/initiators",
                HttpContext.RequestAborted);
            if (initiators.IsUnauthorized)
            {
                return Challenge();
            }

            if (!initiators.Ok)
            {
                Error = initiators.Error;
                return null;
            }

            Initiators = initiators.Data ?? [];
            if (Initiators.Count == 0)
            {
                Error ??= "Нет активных инициаторов (подразделение / бригада / заказчик).";
            }
        }

        var cats = await api.GetAsync<List<EquipmentRequestCategory>>(
            "api/equipment/request-categories",
            HttpContext.RequestAborted);
        if (cats.Ok && cats.Data is not null)
        {
            EquipmentCategories = cats.Data;
        }

        var avail = await api.GetAsync<SpecialVehicleAvailabilityPayload>(
            "api/special-vehicles/availability",
            HttpContext.RequestAborted);
        if (avail.Ok && avail.Data is not null)
        {
            SpecTypeAvailability = avail.Data.Types;
        }

        if (User.IsInRole(AppRoles.Brigade))
        {
            var settings = await api.GetAsync<SettingsResponse>("api/settings", HttpContext.RequestAborted);
            if (settings.Ok && settings.Data is not null)
            {
                var s = settings.Data;
                BrigadeWindowHint =
                    $"Плановые заявки бригада подаёт только с {s.BrigadeMorningWindowStart} до {s.BrigadeMorningWindowEnd} и с {s.BrigadeEveningWindowStart} до {s.BrigadeEveningWindowEnd}. Срочные — в любое время.";
            }
            else
            {
                BrigadeWindowHint =
                    "Плановые заявки бригада подаёт только в утреннее и вечернее окна (см. настройки). Срочные — в любое время.";
            }
        }

        return null;
    }
}
