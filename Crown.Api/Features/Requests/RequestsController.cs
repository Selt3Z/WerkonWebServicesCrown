using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Crown.Contracts.Common;
using Crown.Contracts.Requests;
using Crown.Domain;
using Crown.Domain.Entities;
using Crown.Infrastructure.Api;
using Crown.Infrastructure.Attachments;
using Crown.Infrastructure.Identity;
using Crown.Infrastructure.Persistence;
using Crown.Infrastructure.Requests;
using Crown.Infrastructure.Settings;
using Crown.Infrastructure.Time;

namespace Crown.Features.Requests;

[ApiController]
[Route("api/requests")]
[Authorize(Policy = AuthorizationPolicies.BusinessData)]
public sealed class RequestsController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly AttachmentStorageService _attachments;
    private readonly AttachmentPreviewService _preview;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly AppSettingsService _settings;
    private readonly AppTimeZone _time;
    private readonly RequestAssetReservationService _reservations;

    public RequestsController(
        AppDbContext db,
        AttachmentStorageService attachments,
        AttachmentPreviewService preview,
        UserManager<ApplicationUser> userManager,
        AppSettingsService settings,
        AppTimeZone time,
        RequestAssetReservationService reservations)
    {
        _db = db;
        _attachments = attachments;
        _preview = preview;
        _userManager = userManager;
        _settings = settings;
        _time = time;
        _reservations = reservations;
    }

    /// <summary>Цеха бригад — для фильтра списка заявок у тех, кто видит все заявки.</summary>
    [HttpGet("workshops")]
    public async Task<ActionResult<List<string>>> GetWorkshops(CancellationToken cancellationToken)
    {
        if (!await CanViewAllRequestsAsync(cancellationToken))
        {
            return Ok(new List<string>());
        }

        var workshops = await _db.Users.AsNoTracking()
            .Where(x => x.BrigadeWorkshop != null && x.BrigadeWorkshop != "")
            .Select(x => x.BrigadeWorkshop!)
            .ToListAsync(cancellationToken);
        return Ok(workshops
            .Select(x => x.Trim())
            .Where(x => x.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
            .ToList());
    }

    /// <summary>
    /// Активные Department + CanBeExecutor — исполнитель / фильтр исполнителя.
    /// forUserId — инициатор: список сужается до доступных ему исполнителей.
    /// </summary>
    [HttpGet("assignees")]
    public async Task<ActionResult<List<RequestAssigneeResponse>>> GetAssignees(
        [FromQuery] Guid? forUserId,
        CancellationToken cancellationToken)
    {
        var users = await _userManager.GetUsersInRoleAsync(AppRoles.Department);
        if (forUserId is Guid initiator && initiator != Guid.Empty
            && (initiator == GetUserId() || User.IsInRole(AppRoles.Administrator)))
        {
            var allowed = await AllowedExecutorsAsync(initiator, cancellationToken);
            if (allowed is not null)
            {
                users = users.Where(x => allowed.Contains(x.Id)).ToList();
            }
        }
        var items = users
            .Where(x => x.IsActive && x.CanBeExecutor)
            .OrderBy(x => x.DisplayName)
            .ThenBy(x => x.UserName)
            .Select(x => new RequestAssigneeResponse
            {
                Id = x.Id,
                UserName = x.UserName ?? string.Empty,
                DisplayName = UserDisplay.Format(x)
            })
            .ToList();

        return Ok(items);
    }

    /// <summary>
    /// Кто может быть инициатором заявки: Подразделение, Бригада, Заказчик.
    /// Отдельно от assignees — иначе бригады пропадают после сплита ролей.
    /// </summary>
    [HttpGet("initiators")]
    public async Task<ActionResult<List<RequestAssigneeResponse>>> GetInitiators(
        CancellationToken cancellationToken)
    {
        var dept = await _userManager.GetUsersInRoleAsync(AppRoles.Department);
        var brigade = await _userManager.GetUsersInRoleAsync(AppRoles.Brigade);
        var customer = await _userManager.GetUsersInRoleAsync(AppRoles.Customer);

        var items = dept.Concat(brigade).Concat(customer)
            .Where(x => x.IsActive)
            .GroupBy(x => x.Id)
            .Select(g => g.First())
            .OrderBy(x => UserDisplay.Format(x))
            .ThenBy(x => x.UserName)
            .Select(x => new RequestAssigneeResponse
            {
                Id = x.Id,
                UserName = x.UserName ?? string.Empty,
                DisplayName = UserDisplay.Format(x)
            })
            .ToList();

        return Ok(items);
    }

    [HttpGet]
    public async Task<ActionResult<PagedResponse<ServiceRequestListItemResponse>>> GetList(
        [FromQuery] string? search,
        [FromQuery] int? skip,
        [FromQuery] int? take,
        [FromQuery] bool? includeArchived = null,
        [FromQuery] string? sort = null,
        [FromQuery] string? dir = null,
        [FromQuery] int? status = null,
        [FromQuery] Guid? initiatorUserId = null,
        [FromQuery] Guid? executorUserId = null,
        [FromQuery] bool? acknowledged = null,
        [FromQuery] string? workshop = null,
        CancellationToken cancellationToken = default)
    {
        var (normalizedSkip, normalizedTake) = QueryPagingExtensions.NormalizePaging(skip, take);
        // null → настройка «Скрывать архивные по умолчанию»
        var showArchived = includeArchived
            ?? !await _settings.GetHideArchivedByDefaultAsync(cancellationToken);

        // Глобальный query filter режет архив — для include нужен IgnoreQueryFilters.
        var query = showArchived
            ? _db.ServiceRequests.IgnoreQueryFilters().AsNoTracking()
            : _db.ServiceRequests.AsNoTracking();

        query = ApplyVisibility(query, await CanViewAllRequestsAsync(cancellationToken));

        if (status is int st && Enum.IsDefined(typeof(ServiceRequestStatus), st))
        {
            query = query.Where(x => x.Status == (ServiceRequestStatus)st);
        }

        if (initiatorUserId is Guid iid && iid != Guid.Empty)
        {
            query = query.Where(x => x.InitiatorUserId == iid);
        }

        if (executorUserId is Guid eid && eid != Guid.Empty)
        {
            query = query.Where(x => x.ExecutorUserId == eid);
        }

        if (acknowledged is bool ack)
        {
            query = query.Where(x => x.Acknowledged == ack);
        }

        // Цех — у инициатора-бригады. Фильтр только для тех, кто видит все заявки.
        if (!string.IsNullOrWhiteSpace(workshop) && await CanViewAllRequestsAsync(cancellationToken))
        {
            var ws = workshop.Trim().ToLower();
            query = query.Where(x => _db.Users.Any(u => u.Id == x.InitiatorUserId
                && u.BrigadeWorkshop != null && u.BrigadeWorkshop.Trim().ToLower() == ws));
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = long.TryParse(term, out var id)
                ? query.Where(x => x.Id == id
                    || x.InitiatorName.Contains(term)
                    || x.ExecutorName.Contains(term)
                    || x.Phone.Contains(term)
                    || x.Body.Contains(term))
                : query.Where(x => x.InitiatorName.Contains(term)
                    || x.ExecutorName.Contains(term)
                    || x.Phone.Contains(term)
                    || x.Body.Contains(term));
        }

        var asc = string.Equals(dir, "asc", StringComparison.OrdinalIgnoreCase);
        var sortKey = (sort ?? "id").Trim().ToLowerInvariant();
        query = sortKey switch
        {
            "initiator" => asc
                ? query.OrderBy(x => x.InitiatorName).ThenByDescending(x => x.Id)
                : query.OrderByDescending(x => x.InitiatorName).ThenByDescending(x => x.Id),
            "executor" or "department" => asc
                ? query.OrderBy(x => x.ExecutorName).ThenByDescending(x => x.Id)
                : query.OrderByDescending(x => x.ExecutorName).ThenByDescending(x => x.Id),
            _ => asc
                ? query.OrderBy(x => x.Id)
                : query.OrderByDescending(x => x.Id)
        };

        // Имена: живые DisplayName, если пользователь ещё есть; иначе снимок.
        var response = await (
            from x in query
            join iu in _db.Users.AsNoTracking() on x.InitiatorUserId equals iu.Id into iuj
            from iu in iuj.DefaultIfEmpty()
            join eu in _db.Users.AsNoTracking() on x.ExecutorUserId equals eu.Id into euj
            from eu in euj.DefaultIfEmpty()
            select new ServiceRequestListItemResponse
            {
                Id = x.Id,
                Status = x.Status,
                StatusLabel = StatusLabel(x.Status),
                Kind = x.Kind,
                // SpecOperation в подписи — EF-friendly inline (без C#-хелпера).
                KindLabel = x.Kind == ServiceRequestKind.SpecTech
                    ? (x.SpecOperation != null && x.SpecOperation != ""
                        ? "Спецтехника (" + x.SpecOperation + ")"
                        : "Спецтехника")
                    : (x.Kind == ServiceRequestKind.Equipment ? "Оборудование" : "Другое"),
                IsUrgent = x.IsUrgent,
                Acknowledged = x.Acknowledged,
                AcknowledgedAt = x.AcknowledgedAt,
                InitiatorUserId = x.InitiatorUserId,
                // Номер бригады клеим в SQL (кастомный C#-метод EF не переведёт).
                InitiatorName = iu == null
                    ? x.InitiatorName
                    : ((iu.DisplayName != null && iu.DisplayName != "" ? iu.DisplayName : iu.UserName ?? x.InitiatorName)
                       + (iu.BrigadeNumber != null && iu.BrigadeNumber != "" ? " №" + iu.BrigadeNumber : "")),
                ExecutorUserId = x.ExecutorUserId,
                ExecutorName = eu == null
                    ? x.ExecutorName
                    : ((eu.DisplayName != null && eu.DisplayName != "" ? eu.DisplayName : eu.UserName ?? x.ExecutorName)
                       + (eu.BrigadeNumber != null && eu.BrigadeNumber != "" ? " №" + eu.BrigadeNumber : "")),
                SubmittedAt = x.SubmittedAt,
                ReactionAt = x.ReactionAt,
                CompletedAt = x.CompletedAt,
                Phone = x.Phone,
                BodyPreview = x.Body.Length > 120 ? x.Body.Substring(0, 120) + "…" : x.Body,
                DueAt = x.DueAt,
                HasComplaint = x.ComplaintText != null && x.ComplaintText != "",
                IsArchived = x.IsArchived
            })
            .ToPagedResponseAsync(normalizedSkip, normalizedTake, cancellationToken);

        return Ok(response);
    }

    /// <summary>
    /// Очередь дня для «Сегодня» и «Календарь»: DueAt в выбранную дату (TZ приложения).
    /// Без date — сегодня. Исключаем Completed/Cancelled; Returned только у инициатора.
    /// </summary>
    [HttpGet("today")]
    public async Task<ActionResult<TodayRequestsResponse>> GetToday(
        [FromQuery] DateOnly? date,
        CancellationToken cancellationToken)
    {
        var userId = GetUserId();
        if (userId is null)
        {
            return Unauthorized();
        }

        var today = _time.GetToday();
        var day = date ?? today;
        var (startUtc, endUtc) = _time.GetDayRangeUtc(day);
        var start = new DateTimeOffset(startUtc, TimeSpan.Zero);
        var end = new DateTimeOffset(endUtc, TimeSpan.Zero);

        // Архив режется query filter. Терминальные статусы — нет действия.
        var baseQuery = _db.ServiceRequests.AsNoTracking()
            .Where(x => x.Status != ServiceRequestStatus.Completed
                        && x.Status != ServiceRequestStatus.Cancelled);

        // Сегодня = очередь: просроченные + срок сегодня. Другой день — только этот день.
        if (day == today)
        {
            baseQuery = baseQuery.Where(x => x.DueAt < end);
        }
        else
        {
            baseQuery = baseQuery.Where(x => x.DueAt >= start && x.DueAt < end);
        }

        // Входящие: я исполнитель; Returned не берём — возврат уже сделан исполнителем.
        var incomingQuery = baseQuery.Where(x =>
            x.ExecutorUserId == userId
            && x.Status != ServiceRequestStatus.Returned);

        // Исходящие: я инициатор (Returned показываем — надо править/переподать).
        var outgoingQuery = baseQuery.Where(x => x.InitiatorUserId == userId);

        // Потолок очереди «Сегодня» — LINQ Take, без безразмерного DOM.
        const int todayCap = 200;
        var incoming = await ProjectListItems(incomingQuery.OrderBy(x => x.DueAt).ThenBy(x => x.Id))
            .Take(todayCap)
            .ToListAsync(cancellationToken);
        var outgoing = await ProjectListItems(outgoingQuery.OrderBy(x => x.DueAt).ThenBy(x => x.Id))
            .Take(todayCap)
            .ToListAsync(cancellationToken);

        return Ok(new TodayRequestsResponse
        {
            Date = day,
            Incoming = incoming,
            Outgoing = outgoing
        });
    }

    private IQueryable<ServiceRequestListItemResponse> ProjectListItems(
        IQueryable<ServiceRequest> query) =>
        from x in query
        join iu in _db.Users.AsNoTracking() on x.InitiatorUserId equals iu.Id into iuj
        from iu in iuj.DefaultIfEmpty()
        join eu in _db.Users.AsNoTracking() on x.ExecutorUserId equals eu.Id into euj
        from eu in euj.DefaultIfEmpty()
        select new ServiceRequestListItemResponse
        {
            Id = x.Id,
            Status = x.Status,
            StatusLabel = StatusLabel(x.Status),
            Kind = x.Kind,
            KindLabel = x.Kind == ServiceRequestKind.SpecTech
                ? (x.SpecOperation != null && x.SpecOperation != ""
                    ? "Спецтехника (" + x.SpecOperation + ")"
                    : "Спецтехника")
                : (x.Kind == ServiceRequestKind.Equipment ? "Оборудование" : "Другое"),
            IsUrgent = x.IsUrgent,
            Acknowledged = x.Acknowledged,
            AcknowledgedAt = x.AcknowledgedAt,
            InitiatorUserId = x.InitiatorUserId,
            InitiatorName = iu == null
                ? x.InitiatorName
                : ((iu.DisplayName != null && iu.DisplayName != "" ? iu.DisplayName : iu.UserName ?? x.InitiatorName)
                   + (iu.BrigadeNumber != null && iu.BrigadeNumber != "" ? " №" + iu.BrigadeNumber : "")),
            ExecutorUserId = x.ExecutorUserId,
            ExecutorName = eu == null
                ? x.ExecutorName
                : ((eu.DisplayName != null && eu.DisplayName != "" ? eu.DisplayName : eu.UserName ?? x.ExecutorName)
                   + (eu.BrigadeNumber != null && eu.BrigadeNumber != "" ? " №" + eu.BrigadeNumber : "")),
            SubmittedAt = x.SubmittedAt,
            ReactionAt = x.ReactionAt,
            CompletedAt = x.CompletedAt,
            Phone = x.Phone,
            BodyPreview = x.Body.Length > 120 ? x.Body.Substring(0, 120) + "…" : x.Body,
            DueAt = x.DueAt,
            HasComplaint = x.ComplaintText != null && x.ComplaintText != "",
            IsArchived = x.IsArchived
        };

    /// <summary>
    /// Лампочка в меню: есть ли у меня как исполнителя непросмотренные заявки, ещё требующие действия.
    /// Архив режется query filter.
    /// </summary>
    [HttpGet("unseen")]
    public async Task<ActionResult<bool>> HasUnseen(CancellationToken cancellationToken)
    {
        var userId = GetUserId();
        if (userId is null)
        {
            return Unauthorized();
        }

        return await _db.ServiceRequests.AsNoTracking().AnyAsync(
            x => x.ExecutorUserId == userId
                 && !x.Acknowledged
                 && x.Status == ServiceRequestStatus.Submitted,
            cancellationToken);
    }

    [HttpGet("{id:long}")]
    public async Task<ActionResult<ServiceRequestDetailResponse>> GetById(
        long id,
        CancellationToken cancellationToken)
    {
        var entity = await LoadAccessibleAsync(id, cancellationToken);
        if (entity is null)
        {
            return NotFound();
        }

        // Ознакомление: исполнитель открыл карточку → зелёная точка.
        var userId = GetUserId();
        if (userId is not null
            && entity.ExecutorUserId == userId
            && !entity.Acknowledged)
        {
            SetAcknowledged(entity, true);
            entity.LastModifiedAt = DateTimeOffset.UtcNow;
            entity.LastModifiedByUserId = userId;
            await _db.SaveChangesAsync(cancellationToken);
        }

        return Ok(await MapDetailAsync(entity, cancellationToken));
    }

    [HttpPost]
    public async Task<ActionResult<ServiceRequestDetailResponse>> Create(
        [FromBody] CreateServiceRequestRequest request,
        CancellationToken cancellationToken)
    {
        if (!PhoneNumberNormalizer.TryNormalize(request.Phone, out var phone, out var phoneError))
        {
            return BadRequest(new { error = "phone_invalid", message = phoneError });
        }

        if (string.IsNullOrWhiteSpace(request.Body))
        {
            return BadRequest(new { error = "body_required", message = "Текст заявки обязателен." });
        }

        ApplicationUser? initiatorUser;
        if (User.IsInRole(AppRoles.Administrator))
        {
            if (request.InitiatorUserId is null || request.InitiatorUserId == Guid.Empty)
            {
                return BadRequest(new { error = "initiator_required", message = "Выберите инициатора." });
            }

            initiatorUser = await _userManager.Users
                .FirstOrDefaultAsync(x => x.Id == request.InitiatorUserId && x.IsActive, cancellationToken);
            if (initiatorUser is null)
            {
                return BadRequest(new { error = "initiator_invalid", message = "Пользователь-инициатор не найден." });
            }
        }
        else
        {
            initiatorUser = await _userManager.GetUserAsync(User);
            if (initiatorUser is null || !initiatorUser.IsActive)
            {
                return BadRequest(new { error = "initiator_required", message = "Не удалось определить инициатора." });
            }
        }

        var executorUser = await ResolveActiveInitiatorAsync(request.ExecutorUserId, cancellationToken);
        if (executorUser is null)
        {
            return BadRequest(new
            {
                error = "executor_invalid",
                message = "Выберите активного исполнителя с ролью «Подразделение»."
            });
        }

        // Доступ к исполнителям задаёт админ; без настройки доступны все.
        if (await AllowedExecutorsAsync(initiatorUser.Id, cancellationToken) is { } allowedExecutors
            && !allowedExecutors.Contains(executorUser.Id))
        {
            return BadRequest(new
            {
                error = "executor_not_allowed",
                message = "Этому инициатору нельзя направлять заявки выбранному исполнителю."
            });
        }

        if (initiatorUser.Id == executorUser.Id)
        {
            return BadRequest(new
            {
                error = "executor_is_initiator",
                message = "Исполнитель не может совпадать с инициатором."
            });
        }

        var kind = Enum.IsDefined(typeof(ServiceRequestKind), request.Kind)
            ? request.Kind
            : ServiceRequestKind.Other;

        if (kind == ServiceRequestKind.SpecTech
            && !User.IsInRole(AppRoles.Administrator)
            && !User.IsInRole(AppRoles.Dispatcher))
        {
            var actor = await _userManager.GetUserAsync(User);
            if (actor is null || !actor.CanCreateTransportRequests)
            {
                return BadRequest(new
                {
                    error = "transport_forbidden",
                    message = "Нет права создавать транспортные заявки (спецтехника)."
                });
            }
        }

        var kindError = await ValidateKindSelectionAsync(
            kind,
            request.RequestedEquipmentCategory,
            request.RequestedSpecialVehicleType,
            request.SpecOperation,
            request.SpecPlannedAt,
            cancellationToken);
        if (kindError is not null)
        {
            return BadRequest(new { error = "kind_invalid", message = kindError });
        }

        // Бригада + плановая: подавать можно только в окнах локального времени AppTimeZone.
        // Срочные не ограничиваем. Проверяем момент подачи, не DueAt/SpecPlannedAt.
        if (User.IsInRole(AppRoles.Brigade) && !request.IsUrgent)
        {
            var localTime = _time.GetNowLocal().Time;
            var windows = await _settings.GetBrigadePlannedWindowsAsync(cancellationToken);
            if (!IsBrigadePlannedWindow(localTime, windows))
            {
                var m0 = windows.MorningStart.ToString("HH:mm");
                var m1 = windows.MorningEnd.ToString("HH:mm");
                var e0 = windows.EveningStart.ToString("HH:mm");
                var e1 = windows.EveningEnd.ToString("HH:mm");
                return BadRequest(new
                {
                    error = "brigade_planned_window",
                    message = $"Плановые заявки бригада может подавать только с {m0} до {m1} и с {e0} до {e1}."
                });
            }
        }

        if (IsDueInPast(request.DueAt))
        {
            return BadRequest(new
            {
                error = "due_in_past",
                message = "Срок исполнения не может быть раньше текущих даты и времени."
            });
        }

        var initiatorName = DisplayOf(initiatorUser);
        var executorName = DisplayOf(executorUser);
        if (string.IsNullOrWhiteSpace(initiatorName))
        {
            return BadRequest(new { error = "initiator_required", message = "У пользователя не задано отображаемое имя." });
        }

        var now = DateTimeOffset.UtcNow;
        var entity = new ServiceRequest
        {
            SubmittedAt = now,
            Phone = phone,
            DueAt = request.DueAt.ToUniversalTime(),
            InitiatorName = initiatorName,
            InitiatorUserId = initiatorUser.Id,
            ExecutorName = executorName,
            ExecutorUserId = executorUser.Id,
            TransportType = string.IsNullOrWhiteSpace(request.TransportType) ? null : request.TransportType.Trim(),
            Body = request.Body.Trim(),
            Status = ServiceRequestStatus.Submitted,
            Kind = kind,
            IsUrgent = request.IsUrgent,
            RequestedEquipmentCategory = kind == ServiceRequestKind.Equipment
                ? request.RequestedEquipmentCategory?.Trim()
                : null,
            EquipmentAssetId = null,
            RequestedSpecialVehicleType = kind == ServiceRequestKind.SpecTech
                ? request.RequestedSpecialVehicleType?.Trim()
                : null,
            SpecialVehicleUnitId = null,
            SpecOperation = kind == ServiceRequestKind.SpecTech
                ? (string.IsNullOrWhiteSpace(request.SpecOperation) ? null : request.SpecOperation.Trim())
                : null,
            SpecPlannedAt = kind == ServiceRequestKind.SpecTech
                ? request.SpecPlannedAt?.ToUniversalTime()
                : null,
            CreatedByUserId = GetUserId(),
            LastModifiedAt = now,
            LastModifiedByUserId = GetUserId()
        };

        _db.ServiceRequests.Add(entity);
        await _db.SaveChangesAsync(cancellationToken);

        return CreatedAtAction(nameof(GetById), new { id = entity.Id }, await MapDetailAsync(entity, cancellationToken));
    }

    /// <summary>
    /// Правка полей заявки (не workflow). Admin/Dispatcher/инициатор;
    /// не архив; Submitted|Returned (+ InProgress для staff).
    /// </summary>
    [HttpPut("{id:long}")]
    public async Task<ActionResult<ServiceRequestDetailResponse>> Edit(
        long id,
        [FromBody] EditServiceRequestRequest request,
        CancellationToken cancellationToken)
    {
        var entity = await _db.ServiceRequests
            .Include(x => x.Attachments)
            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (entity is null)
        {
            return NotFound();
        }

        if (!await CanAccessAsync(entity, cancellationToken))
        {
            return Forbid();
        }

        if (entity.IsArchived)
        {
            return BadRequest(new { error = "archived", message = "Архивную заявку нельзя редактировать." });
        }

        var isStaff = User.IsInRole(AppRoles.Administrator) || User.IsInRole(AppRoles.Dispatcher);
        var userId = GetUserId();
        var isInitiator = userId is Guid uid && entity.InitiatorUserId == uid;
        if (!isStaff && !isInitiator)
        {
            return Forbid();
        }

        var statusOk = isStaff
            ? entity.Status is ServiceRequestStatus.Submitted
                or ServiceRequestStatus.Returned
                or ServiceRequestStatus.InProgress
            : entity.Status is ServiceRequestStatus.Submitted or ServiceRequestStatus.Returned;
        if (!statusOk)
        {
            return BadRequest(new
            {
                error = "edit_status",
                message = $"Редактирование недоступно в статусе «{StatusLabel(entity.Status)}»."
            });
        }

        var reason = (request.EditReason ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(reason))
        {
            return BadRequest(new { error = "edit_reason_required", message = "Укажите причину редактирования." });
        }

        if (reason.Length > 2000)
        {
            return BadRequest(new { error = "edit_reason_too_long", message = "Причина длиннее 2000 символов." });
        }

        if (!PhoneNumberNormalizer.TryNormalize(request.Phone, out var phone, out var phoneError))
        {
            return BadRequest(new { error = "phone_invalid", message = phoneError });
        }

        if (string.IsNullOrWhiteSpace(request.Body))
        {
            return BadRequest(new { error = "body_required", message = "Текст заявки обязателен." });
        }

        var kind = Enum.IsDefined(typeof(ServiceRequestKind), request.Kind)
            ? request.Kind
            : ServiceRequestKind.Other;

        if (kind == ServiceRequestKind.SpecTech
            && !User.IsInRole(AppRoles.Administrator)
            && !User.IsInRole(AppRoles.Dispatcher))
        {
            var actor = await _userManager.GetUserAsync(User);
            if (actor is null || !actor.CanCreateTransportRequests)
            {
                return BadRequest(new
                {
                    error = "transport_forbidden",
                    message = "Нет права на заявки спецтехники."
                });
            }
        }

        var kindError = await ValidateKindSelectionAsync(
            kind,
            request.RequestedEquipmentCategory,
            request.RequestedSpecialVehicleType,
            request.SpecOperation,
            request.SpecPlannedAt,
            cancellationToken);
        if (kindError is not null)
        {
            return BadRequest(new { error = "kind_invalid", message = kindError });
        }

        if (!string.IsNullOrWhiteSpace(request.RowVersion)
            && uint.TryParse(request.RowVersion, out var expected)
            && entity.Xmin != expected)
        {
            return Conflict(new { error = "concurrency", message = "Заявка уже изменена. Обновите страницу." });
        }

        if (IsDueInPast(request.DueAt))
        {
            return BadRequest(new
            {
                error = "due_in_past",
                message = "Срок исполнения не может быть раньше текущих даты и времени."
            });
        }

        entity.Phone = phone;
        entity.DueAt = request.DueAt.ToUniversalTime();
        entity.Body = request.Body.Trim();
        entity.IsUrgent = request.IsUrgent;
        entity.Kind = kind;
        entity.RequestedEquipmentCategory = kind == ServiceRequestKind.Equipment
            ? request.RequestedEquipmentCategory?.Trim()
            : null;
        entity.RequestedSpecialVehicleType = kind == ServiceRequestKind.SpecTech
            ? request.RequestedSpecialVehicleType?.Trim()
            : null;
        entity.SpecOperation = kind == ServiceRequestKind.SpecTech
            ? (string.IsNullOrWhiteSpace(request.SpecOperation) ? null : request.SpecOperation.Trim())
            : null;
        entity.SpecPlannedAt = kind == ServiceRequestKind.SpecTech
            ? request.SpecPlannedAt?.ToUniversalTime()
            : null;

        // Смена типа — сбрасываем привязку единиц чужого вида.
        if (kind != ServiceRequestKind.Equipment)
        {
            entity.EquipmentAssetId = null;
        }

        if (kind != ServiceRequestKind.SpecTech)
        {
            entity.SpecialVehicleUnitId = null;
            entity.SpecArrivedAt = null;
            entity.SpecReleasedAt = null;
        }

        var now = DateTimeOffset.UtcNow;
        entity.LastEditReason = reason;
        entity.LastEditedAt = now;
        entity.LastEditedByUserId = userId;
        entity.LastModifiedAt = now;
        entity.LastModifiedByUserId = userId;

        await _db.SaveChangesAsync(cancellationToken);
        return Ok(await MapDetailAsync(entity, cancellationToken));
    }

    [HttpPost("{id:long}/transition")]
    public async Task<ActionResult<ServiceRequestDetailResponse>> Transition(
        long id,
        [FromBody] TransitionServiceRequestRequest request,
        CancellationToken cancellationToken)
    {
        var entity = await _db.ServiceRequests
            .Include(x => x.Attachments)
            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (entity is null)
        {
            return NotFound();
        }

        if (!await CanAccessAsync(entity, cancellationToken))
        {
            return NotFound();
        }

        var action = (request.Action ?? string.Empty).Trim().ToLowerInvariant();
        var userId = GetUserId();
        var isInitiator = userId is Guid uid && entity.InitiatorUserId == uid;
        var canManage = CanManageWorkflow(entity);
        // Инициатор: отмена своей заявки / повторная подача после возврата.
        var initiatorOnlyAction = action is "cancel" or "resubmit";
        if (!canManage && !(initiatorOnlyAction && isInitiator))
        {
            return Forbid();
        }

        if (!string.IsNullOrWhiteSpace(request.RowVersion)
            && uint.TryParse(request.RowVersion, out var expectedXmin)
            && entity.Xmin != expectedXmin)
        {
            return Conflict(new { error = "concurrency", message = "Заявка изменена другим пользователем." });
        }

        var comment = string.IsNullOrWhiteSpace(request.ExecutorComment)
            ? entity.ExecutorComment
            : request.ExecutorComment.Trim();
        // Админ может менять статус даже у закрытых заявок (обход TryEnsureStatus).
        var isAdmin = User.IsInRole(AppRoles.Administrator);

        switch (action)
        {
            case "accept":
                if (!isAdmin
                    && !TryEnsureStatus(entity, out var acceptErr, ServiceRequestStatus.Submitted, ServiceRequestStatus.Returned))
                {
                    return BadRequest(new { error = "invalid_status", message = acceptErr });
                }

                var assignErr = await ApplyAssignmentOnAcceptAsync(entity, request, cancellationToken);
                if (assignErr is not null)
                {
                    return BadRequest(new { error = "assign_failed", message = assignErr });
                }

                var (reserveOk, reserveErr) = await _reservations.TryReserveAsync(entity, cancellationToken);
                if (!reserveOk)
                {
                    return BadRequest(new { error = "reserve_failed", message = reserveErr });
                }

                entity.Status = ServiceRequestStatus.InProgress;
                entity.ReactionAt ??= DateTimeOffset.UtcNow;
                entity.CompletedAt = null;
                SetAcknowledged(entity, true);
                break;
            case "reject":
                if (!isAdmin
                    && !TryEnsureStatus(entity, out var rejectErr, ServiceRequestStatus.Submitted, ServiceRequestStatus.InProgress, ServiceRequestStatus.Returned))
                {
                    return BadRequest(new { error = "invalid_status", message = rejectErr });
                }

                if (!HasDetailedComment(request.ExecutorComment))
                {
                    return BadRequest(new
                    {
                        error = "comment_too_short",
                        message = "Для отклонения напишите развернутый комментарий, иначе инициатор подаст идентичную заявку в виду непонимания причины отклонения."
                    });
                }

                await _reservations.ReleaseAsync(entity, cancellationToken);
                entity.Status = ServiceRequestStatus.Rejected;
                entity.ReactionAt ??= DateTimeOffset.UtcNow;
                entity.CompletedAt = DateTimeOffset.UtcNow;
                break;
            case "return":
                if (!isAdmin
                    && !TryEnsureStatus(entity, out var returnErr, ServiceRequestStatus.Submitted, ServiceRequestStatus.InProgress))
                {
                    return BadRequest(new { error = "invalid_status", message = returnErr });
                }

                if (!HasDetailedComment(request.ExecutorComment))
                {
                    return BadRequest(new
                    {
                        error = "comment_too_short",
                        message = "Для возврата напишите развернутый комментарий описывающий причину."
                    });
                }

                await _reservations.ReleaseAsync(entity, cancellationToken);
                entity.Status = ServiceRequestStatus.Returned;
                entity.ReactionAt ??= DateTimeOffset.UtcNow;
                entity.CompletedAt = null;
                break;
            case "complete":
                if (!isAdmin
                    && !TryEnsureStatus(entity, out var completeErr, ServiceRequestStatus.InProgress))
                {
                    return BadRequest(new { error = "invalid_status", message = completeErr });
                }

                if (entity.Kind == ServiceRequestKind.Equipment)
                {
                    var byUser = await _userManager.GetUserAsync(User);
                    var (moveOk, moveErr) = await _reservations.CompleteEquipmentMoveAsync(
                        entity,
                        GetUserId(),
                        byUser is null ? null : DisplayOf(byUser),
                        cancellationToken);
                    if (!moveOk)
                    {
                        return BadRequest(new { error = "complete_failed", message = moveErr });
                    }
                }
                else if (entity.Kind == ServiceRequestKind.SpecTech)
                {
                    var (relOk, relErr) = await _reservations.MarkSpecReleasedAsync(entity, cancellationToken);
                    if (!relOk)
                    {
                        return BadRequest(new { error = "complete_failed", message = relErr });
                    }
                }

                entity.Status = ServiceRequestStatus.Completed;
                entity.CompletedAt = DateTimeOffset.UtcNow;
                break;
            case "spec-arrive":
                if (!isAdmin
                    && !TryEnsureStatus(entity, out var arriveErr, ServiceRequestStatus.InProgress))
                {
                    return BadRequest(new { error = "invalid_status", message = arriveErr });
                }

                if (entity.Kind != ServiceRequestKind.SpecTech)
                {
                    return BadRequest(new { error = "kind_invalid", message = "Действие только для заявки спецтехники." });
                }

                var (arrOk, arrErr) = await _reservations.MarkSpecArrivedAsync(entity, cancellationToken);
                if (!arrOk)
                {
                    return BadRequest(new { error = "arrive_failed", message = arrErr });
                }

                break;
            case "spec-release":
                if (!isAdmin
                    && !TryEnsureStatus(entity, out var releaseErr, ServiceRequestStatus.InProgress))
                {
                    return BadRequest(new { error = "invalid_status", message = releaseErr });
                }

                if (entity.Kind != ServiceRequestKind.SpecTech)
                {
                    return BadRequest(new { error = "kind_invalid", message = "Действие только для заявки спецтехники." });
                }

                var (specRelOk, specRelErr) = await _reservations.MarkSpecReleasedAsync(entity, cancellationToken);
                if (!specRelOk)
                {
                    return BadRequest(new { error = "release_failed", message = specRelErr });
                }

                break;
            case "cancel":
                // Инициатор может отменить свою заявку (подана / в работе / возвращена).
                if (!isAdmin
                    && !TryEnsureStatus(entity, out var cancelErr,
                        ServiceRequestStatus.Submitted,
                        ServiceRequestStatus.InProgress,
                        ServiceRequestStatus.Returned))
                {
                    return BadRequest(new { error = "invalid_status", message = cancelErr });
                }

                if (!canManage && !isInitiator)
                {
                    return Forbid();
                }

                await _reservations.ReleaseAsync(entity, cancellationToken);
                entity.Status = ServiceRequestStatus.Cancelled;
                entity.CompletedAt = DateTimeOffset.UtcNow;
                break;
            case "resubmit":
                // Инициатор (или админ) правит текст и снова подаёт возвращённую заявку.
                if (!isInitiator && !isAdmin)
                {
                    return Forbid();
                }

                if (!TryEnsureStatus(entity, out var resubmitErr, ServiceRequestStatus.Returned))
                {
                    return BadRequest(new { error = "invalid_status", message = resubmitErr });
                }

                if (string.IsNullOrWhiteSpace(request.Body))
                {
                    return BadRequest(new { error = "body_required", message = "Укажите текст заявки." });
                }

                entity.Body = request.Body.Trim();
                entity.Status = ServiceRequestStatus.Submitted;
                SetAcknowledged(entity, false);
                entity.CompletedAt = null;
                break;
            case "reschedule":
                if (!isAdmin
                    && !TryEnsureStatus(entity, out var reschedErr, ServiceRequestStatus.InProgress))
                {
                    return BadRequest(new { error = "invalid_status", message = reschedErr });
                }

                if (request.NewDueAt is null)
                {
                    return BadRequest(new { error = "due_required", message = "Укажите новый срок." });
                }

                if (IsDueInPast(request.NewDueAt.Value))
                {
                    return BadRequest(new
                    {
                        error = "due_in_past",
                        message = "Срок исполнения не может быть раньше текущих даты и времени."
                    });
                }

                if (string.IsNullOrWhiteSpace(request.ExecutorComment))
                {
                    return BadRequest(new { error = "comment_required", message = "Для переноса срока нужен комментарий." });
                }

                entity.DueAt = request.NewDueAt.Value.ToUniversalTime();
                break;
            case "acknowledge":
                // Ручная отметка — только администратор (авто-ознак. при открытии — отдельно в GetById).
                if (!isAdmin)
                {
                    return Forbid();
                }

                SetAcknowledged(entity, request.Acknowledged ?? true);
                break;
            case "assign-spec":
                // Назначение единицы спецтехники отдельно от accept (accept больше не требует единицу).
                if (!isAdmin
                    && !TryEnsureStatus(entity, out var assignSpecErr,
                        ServiceRequestStatus.Submitted,
                        ServiceRequestStatus.Returned,
                        ServiceRequestStatus.InProgress))
                {
                    return BadRequest(new { error = "invalid_status", message = assignSpecErr });
                }

                if (entity.Kind != ServiceRequestKind.SpecTech)
                {
                    return BadRequest(new { error = "kind_invalid", message = "Действие только для заявки спецтехники." });
                }

                if (entity.SpecialVehicleUnitId is not null)
                {
                    return BadRequest(new { error = "already_assigned", message = "Спецтехника уже назначена." });
                }

                var assignOnlyErr = await ApplySpecUnitAssignmentAsync(entity, request.SpecialVehicleUnitId, cancellationToken);
                if (assignOnlyErr is not null)
                {
                    return BadRequest(new { error = "assign_failed", message = assignOnlyErr });
                }

                if (entity.Status == ServiceRequestStatus.InProgress)
                {
                    var (reserveAssignOk, reserveAssignErr) = await _reservations.TryReserveAsync(entity, cancellationToken);
                    if (!reserveAssignOk)
                    {
                        return BadRequest(new { error = "reserve_failed", message = reserveAssignErr });
                    }
                }

                break;
            default:
                return BadRequest(new { error = "action_unknown", message = "Неизвестное действие." });
        }

        entity.ExecutorComment = comment;
        entity.LastModifiedAt = DateTimeOffset.UtcNow;
        entity.LastModifiedByUserId = GetUserId();
        await _db.SaveChangesAsync(cancellationToken);
        return Ok(await MapDetailAsync(entity, cancellationToken));
    }

    /// <summary>Перенаправление исполнителя: статусы Подана / Возвращена / В работе.</summary>
    [HttpPost("{id:long}/reassign")]
    public async Task<ActionResult<ServiceRequestDetailResponse>> Reassign(
        long id,
        [FromBody] ReassignServiceRequestRequest request,
        CancellationToken cancellationToken)
    {
        var entity = await _db.ServiceRequests
            .Include(x => x.Attachments)
            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (entity is null || !await CanAccessAsync(entity, cancellationToken))
        {
            return NotFound();
        }

        if (entity.Status is not (
            ServiceRequestStatus.Submitted
            or ServiceRequestStatus.Returned
            or ServiceRequestStatus.InProgress))
        {
            return BadRequest(new
            {
                error = "invalid_status",
                message = "Перенаправление доступно только для поданных, возвращённых или заявок в работе."
            });
        }

        if (string.IsNullOrWhiteSpace(request.Comment))
        {
            return BadRequest(new { error = "comment_required", message = "Комментарий обязателен." });
        }

        if (!string.IsNullOrWhiteSpace(request.RowVersion)
            && uint.TryParse(request.RowVersion, out var expectedXmin)
            && entity.Xmin != expectedXmin)
        {
            return Conflict(new { error = "concurrency", message = "Заявка изменена другим пользователем." });
        }

        var newExecutor = await ResolveActiveInitiatorAsync(request.ExecutorUserId, cancellationToken);
        if (newExecutor is null)
        {
            return BadRequest(new
            {
                error = "executor_invalid",
                message = "Выберите активного исполнителя с ролью «Подразделение»."
            });
        }

        if (entity.ExecutorUserId == newExecutor.Id)
        {
            return BadRequest(new { error = "executor_same", message = "Выберите другого исполнителя." });
        }

        if (entity.InitiatorUserId == newExecutor.Id)
        {
            return BadRequest(new
            {
                error = "executor_is_initiator",
                message = "Исполнитель не может совпадать с инициатором."
            });
        }

        var oldName = entity.ExecutorName;
        var stamp = _time.FromUtc(DateTime.UtcNow).ToString("dd.MM.yyyy HH:mm");

        // Если была бронь после accept — снимаем (статус снова Подана).
        await _reservations.ReleaseAsync(entity, cancellationToken);

        entity.ExecutorUserId = newExecutor.Id;
        entity.ExecutorName = DisplayOf(newExecutor);
        entity.Status = ServiceRequestStatus.Submitted;
        SetAcknowledged(entity, false);
        entity.CompletedAt = null;
        entity.Body = string.IsNullOrWhiteSpace(entity.Body)
            ? $"Перенаправлена из «{oldName}» {stamp}"
            : entity.Body.TrimEnd() + $"\nПеренаправлена из «{oldName}» {stamp}";
        entity.ExecutorComment = request.Comment.Trim();
        entity.LastModifiedAt = DateTimeOffset.UtcNow;
        entity.LastModifiedByUserId = GetUserId();
        await _db.SaveChangesAsync(cancellationToken);
        return Ok(await MapDetailAsync(entity, cancellationToken));
    }

    /// <summary>Жалоба инициатора на возврат / отклонение / выполненную (один раз).</summary>
    [HttpPost("{id:long}/complaint")]
    public async Task<ActionResult<ServiceRequestDetailResponse>> FileComplaint(
        long id,
        [FromBody] FileComplaintRequest request,
        CancellationToken cancellationToken)
    {
        var entity = await LoadAccessibleAsync(id, cancellationToken);
        if (entity is null)
        {
            return NotFound();
        }

        var userId = GetUserId();
        if (userId is null || entity.InitiatorUserId != userId.Value)
        {
            return Forbid();
        }

        if (entity.Status is not (
            ServiceRequestStatus.Returned
            or ServiceRequestStatus.Rejected
            or ServiceRequestStatus.Completed))
        {
            return BadRequest(new
            {
                error = "invalid_status",
                message = "Жалобу можно подать по возвращённой, отклонённой или выполненной заявке."
            });
        }

        if (!string.IsNullOrWhiteSpace(entity.ComplaintText))
        {
            return BadRequest(new { error = "complaint_exists", message = "Жалоба по этой заявке уже подана." });
        }

        if (!request.Confirmed)
        {
            return BadRequest(new { error = "confirm_required", message = "Подтвердите, что жалоба обоснована." });
        }

        if (string.IsNullOrWhiteSpace(request.Text))
        {
            return BadRequest(new { error = "text_required", message = "Опишите суть жалобы." });
        }

        var user = await _userManager.GetUserAsync(User);
        var name = user is null
            ? entity.InitiatorName
            : DisplayOf(user);

        entity.ComplaintText = request.Text.Trim();
        entity.ComplaintAt = DateTimeOffset.UtcNow;
        entity.ComplaintByUserId = userId;
        entity.ComplaintByName = name;
        entity.LastModifiedAt = DateTimeOffset.UtcNow;
        entity.LastModifiedByUserId = userId;
        await _db.SaveChangesAsync(cancellationToken);

        return Ok(await MapDetailAsync(entity, cancellationToken));
    }

    [HttpPost("{id:long}/attachments")]
    [RequestSizeLimit(AttachmentStorageOptions.HardRequestBodyBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = AttachmentStorageOptions.HardRequestBodyBytes)]
    public async Task<ActionResult<RequestAttachmentResponse>> UploadAttachment(
        long id,
        IFormFile file,
        CancellationToken cancellationToken)
    {
        var entity = await LoadAccessibleAsync(id, cancellationToken);
        if (entity is null)
        {
            return NotFound();
        }

        if (file is null || file.Length == 0)
        {
            return BadRequest(new { error = "file_required", message = "Файл не передан." });
        }

        var maxBytes = await _settings.GetMaxAttachmentFileBytesAsync(cancellationToken);
        if (file.Length > maxBytes)
        {
            var maxMb = await _settings.GetMaxAttachmentFileMbAsync(cancellationToken);
            return BadRequest(new
            {
                error = "file_too_large",
                message = $"Файл слишком большой (макс. {maxMb} МБ)."
            });
        }

        await using var stream = file.OpenReadStream();
        var (relative, size) = await _attachments.SaveAsync(id, file.FileName, stream, cancellationToken);
        var attachment = new RequestAttachment
        {
            Id = Guid.NewGuid(),
            ServiceRequestId = id,
            FileName = Path.GetFileName(file.FileName),
            ContentType = AttachmentDownload.ResolveContentType(file.FileName),
            SizeBytes = size,
            StoragePath = relative,
            UploadedAt = DateTimeOffset.UtcNow,
            UploadedByUserId = GetUserId()
        };
        _db.RequestAttachments.Add(attachment);
        await _db.SaveChangesAsync(cancellationToken);

        return Ok(new RequestAttachmentResponse
        {
            Id = attachment.Id,
            FileName = attachment.FileName,
            ContentType = attachment.ContentType,
            SizeBytes = attachment.SizeBytes,
            UploadedAt = attachment.UploadedAt
        });
    }

    [HttpGet("{id:long}/attachments/{attachmentId:guid}")]
    public async Task<IActionResult> DownloadAttachment(
        long id,
        Guid attachmentId,
        [FromQuery] bool inline = false,
        CancellationToken cancellationToken = default)
    {
        var entity = await LoadAccessibleAsync(id, cancellationToken);
        if (entity is null)
        {
            return NotFound();
        }

        var attachment = entity.Attachments.FirstOrDefault(x => x.Id == attachmentId);
        if (attachment is null)
        {
            return NotFound();
        }

        var path = _attachments.ResolveExistingPath(attachment.StoragePath);
        if (path is null)
        {
            return NotFound();
        }

        var contentType = AttachmentDownload.ResolveContentType(attachment.FileName);
        // inline=true — для object/img в превью; HTML/SVG всегда как скачивание.
        if (inline && AttachmentDownload.CanServeInline(attachment.FileName))
        {
            return PhysicalFile(path, contentType);
        }

        return PhysicalFile(path, contentType, attachment.FileName);
    }

    [HttpGet("{id:long}/attachments/{attachmentId:guid}/preview")]
    public async Task<ActionResult<AttachmentPreviewResponse>> PreviewAttachment(
        long id,
        Guid attachmentId,
        CancellationToken cancellationToken)
    {
        var entity = await LoadAccessibleAsync(id, cancellationToken);
        if (entity is null)
        {
            return NotFound();
        }

        var attachment = entity.Attachments.FirstOrDefault(x => x.Id == attachmentId);
        if (attachment is null)
        {
            return NotFound();
        }

        var path = _attachments.ResolveExistingPath(attachment.StoragePath);
        if (path is null)
        {
            return NotFound();
        }

        await using var stream = global::System.IO.File.OpenRead(path);
        var preview = _preview.Build(attachment.FileName, attachment.ContentType, stream);
        return Ok(preview);
    }

    private IQueryable<ServiceRequest> ApplyVisibility(IQueryable<ServiceRequest> query, bool canViewAll)
    {
        if (canViewAll)
        {
            return query;
        }

        var userId = GetUserId();
        // Свои поданные + назначенные мне как исполнителю.
        return query.Where(x =>
            x.InitiatorUserId == userId
            || x.ExecutorUserId == userId
            || x.CreatedByUserId == userId);
    }

    private async Task<bool> CanAccessAsync(ServiceRequest entity, CancellationToken cancellationToken)
    {
        if (await CanViewAllRequestsAsync(cancellationToken))
        {
            return true;
        }

        var userId = GetUserId();
        return userId is not null
            && (entity.InitiatorUserId == userId
                || entity.ExecutorUserId == userId
                || entity.CreatedByUserId == userId);
    }

    /// <summary>Исполнители, доступные инициатору; null — ограничения нет. Заглушка Guid.Empty значит «ни одного».</summary>
    private async Task<HashSet<Guid>?> AllowedExecutorsAsync(Guid initiatorId, CancellationToken cancellationToken)
    {
        var ids = await _db.UserExecutorAccess.AsNoTracking()
            .Where(x => x.UserId == initiatorId)
            .Select(x => x.ExecutorUserId)
            .ToListAsync(cancellationToken);
        return ids.Count == 0 ? null : ids.Where(id => id != Guid.Empty).ToHashSet();
    }

    /// <summary>Админ/диспетчер или флаг матрицы CanViewAllRequests.</summary>
    private async Task<bool> CanViewAllRequestsAsync(CancellationToken cancellationToken)
    {
        const string cacheKey = "crown.can_view_all_requests";
        if (HttpContext.Items.TryGetValue(cacheKey, out var cached) && cached is bool known)
        {
            return known;
        }

        bool result;
        if (User.IsInRole(AppRoles.Administrator) || User.IsInRole(AppRoles.Dispatcher))
        {
            result = true;
        }
        else
        {
            var user = await _userManager.GetUserAsync(User);
            result = user is { IsActive: true, CanViewAllRequests: true };
        }

        HttpContext.Items[cacheKey] = result;
        return result;
    }

    /// <summary>Workflow: админ / диспетчер (прозапас) / исполнитель заявки.</summary>
    private bool CanManageWorkflow(ServiceRequest entity)
    {
        if (User.IsInRole(AppRoles.Administrator) || User.IsInRole(AppRoles.Dispatcher))
        {
            return true;
        }

        var userId = GetUserId();
        return userId is not null && entity.ExecutorUserId == userId;
    }

    private async Task<ServiceRequest?> LoadAccessibleAsync(long id, CancellationToken cancellationToken)
    {
        // IgnoreQueryFilters — чтобы открыть архивную заявку по прямой ссылке.
        var entity = await _db.ServiceRequests
            .IgnoreQueryFilters()
            .Include(x => x.Attachments)
            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (entity is null || !await CanAccessAsync(entity, cancellationToken))
        {
            return null;
        }

        return entity;
    }

    /// <summary>Мягкая архивация — инициатор своей заявки (или админ/диспетчер).</summary>
    [HttpPatch("{id:long}/archive")]
    public Task<IActionResult> Archive(long id, CancellationToken cancellationToken) =>
        SetArchivedAsync(id, archived: true, cancellationToken);

    [HttpPatch("{id:long}/unarchive")]
    public Task<IActionResult> Unarchive(long id, CancellationToken cancellationToken) =>
        SetArchivedAsync(id, archived: false, cancellationToken);

    /// <summary>Безвозвратное удаление: админ всегда; диспетчер — если галочка в настройках.</summary>
    [HttpDelete("{id:long}")]
    [Authorize(Policy = AuthorizationPolicies.HardDeleteRecords)]
    public async Task<IActionResult> Delete(long id, CancellationToken cancellationToken)
    {
        var entity = await _db.ServiceRequests
            .IgnoreQueryFilters()
            .Include(x => x.Attachments)
            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (entity is null || !await CanAccessAsync(entity, cancellationToken))
        {
            return NotFound();
        }

        foreach (var a in entity.Attachments)
        {
            _attachments.DeleteIfExists(a.StoragePath);
        }

        _db.ServiceRequests.Remove(entity);
        await _db.SaveChangesAsync(cancellationToken);
        return NoContent();
    }

    private async Task<IActionResult> SetArchivedAsync(long id, bool archived, CancellationToken cancellationToken)
    {
        var entity = await _db.ServiceRequests
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (entity is null || !await CanAccessAsync(entity, cancellationToken))
        {
            return NotFound();
        }

        if (!CanArchive(entity))
        {
            return Forbid();
        }

        if (entity.IsArchived != archived)
        {
            entity.IsArchived = archived;
            entity.LastModifiedAt = DateTimeOffset.UtcNow;
            entity.LastModifiedByUserId = GetUserId();
            await _db.SaveChangesAsync(cancellationToken);
        }

        return NoContent();
    }

    /// <summary>Архив: только админ/диспетчер.</summary>
    private bool CanArchive(ServiceRequest entity) =>
        User.IsInRole(AppRoles.Administrator) || User.IsInRole(AppRoles.Dispatcher);

    private async Task<ApplicationUser?> ResolveActiveInitiatorAsync(
        Guid userId,
        CancellationToken cancellationToken)
    {
        if (userId == Guid.Empty)
        {
            return null;
        }

        var user = await _userManager.Users
            .FirstOrDefaultAsync(x => x.Id == userId && x.IsActive, cancellationToken);
        if (user is null)
        {
            return null;
        }

        if (!await _userManager.IsInRoleAsync(user, AppRoles.Department) || !user.CanBeExecutor)
        {
            return null;
        }

        return user;
    }

    private Guid? GetUserId()
    {
        var raw = User.FindFirstValue(ClaimTypes.NameIdentifier);
        return Guid.TryParse(raw, out var id) ? id : null;
    }

    /// <summary>Возврат и отклонение: комментарий не короче 10 символов после обрезки пробелов.</summary>
    private static bool HasDetailedComment(string? comment) =>
        (comment ?? string.Empty).Trim().Length >= 10;

    /// <summary>Срок исполнения не раньше «сейчас» (сравнение в UTC).</summary>
    private static bool IsDueInPast(DateTimeOffset dueAt) =>
        dueAt.ToUniversalTime() < DateTimeOffset.UtcNow;

    private static string DisplayOf(ApplicationUser user) => UserDisplay.Format(user);

    internal static bool TryEnsureStatus(
        ServiceRequest entity,
        out string? error,
        params ServiceRequestStatus[] allowed)
    {
        if (allowed.Contains(entity.Status))
        {
            error = null;
            return true;
        }

        error = $"Действие недоступно в статусе «{StatusLabel(entity.Status)}».";
        return false;
    }

    private async Task<ServiceRequestDetailResponse> MapDetailAsync(
        ServiceRequest x,
        CancellationToken cancellationToken)
    {
        var initiatorName = x.InitiatorName;
        if (x.InitiatorUserId is Guid iid)
        {
            var u = await _userManager.Users.AsNoTracking()
                .Where(user => user.Id == iid)
                .Select(user => new { user.DisplayName, user.UserName, user.BrigadeNumber })
                .FirstOrDefaultAsync(cancellationToken);
            if (u is not null)
            {
                initiatorName = UserDisplay.Format(u.DisplayName, u.UserName, u.BrigadeNumber);
            }
        }

        var executorName = x.ExecutorName;
        if (x.ExecutorUserId is Guid eid)
        {
            var u = await _userManager.Users.AsNoTracking()
                .Where(user => user.Id == eid)
                .Select(user => new { user.DisplayName, user.UserName, user.BrigadeNumber })
                .FirstOrDefaultAsync(cancellationToken);
            if (u is not null)
            {
                executorName = UserDisplay.Format(u.DisplayName, u.UserName, u.BrigadeNumber);
            }
        }

        string? equipmentLabel = null;
        if (x.EquipmentAssetId is Guid assetId)
        {
            var asset = await _db.EquipmentAssets.IgnoreQueryFilters().AsNoTracking()
                .Where(a => a.Id == assetId)
                .Select(a => new { a.Name, a.InventoryNumber })
                .FirstOrDefaultAsync(cancellationToken);
            if (asset is not null)
            {
                equipmentLabel = $"{asset.Name} ({asset.InventoryNumber})";
            }
        }

        string? specLabel = null;
        if (x.SpecialVehicleUnitId is Guid unitId)
        {
            var unit = await _db.SpecialVehicleUnits.AsNoTracking()
                .Where(u => u.Id == unitId)
                .Select(u => new { u.Name, u.PlateOrNote })
                .FirstOrDefaultAsync(cancellationToken);
            if (unit is not null)
            {
                specLabel = string.IsNullOrWhiteSpace(unit.PlateOrNote)
                    ? unit.Name
                    : $"{unit.Name} ({unit.PlateOrNote})";
            }
        }

        var queueAhead = 0;
        if (x.Status is ServiceRequestStatus.Submitted or ServiceRequestStatus.Returned)
        {
            if (x.Kind == ServiceRequestKind.Equipment
                && !string.IsNullOrWhiteSpace(x.RequestedEquipmentCategory))
            {
                var cat = x.RequestedEquipmentCategory;
                queueAhead = await _db.ServiceRequests.AsNoTracking()
                    .CountAsync(
                        r => r.Id != x.Id
                             && r.Kind == ServiceRequestKind.Equipment
                             && r.Status == ServiceRequestStatus.Submitted
                             && r.RequestedEquipmentCategory == cat
                             && r.SubmittedAt < x.SubmittedAt
                             && !r.IsArchived,
                        cancellationToken);
            }
            else if (x.Kind == ServiceRequestKind.SpecTech
                     && !string.IsNullOrWhiteSpace(x.RequestedSpecialVehicleType))
            {
                var type = x.RequestedSpecialVehicleType;
                queueAhead = await _db.ServiceRequests.AsNoTracking()
                    .CountAsync(
                        r => r.Id != x.Id
                             && r.Kind == ServiceRequestKind.SpecTech
                             && r.Status == ServiceRequestStatus.Submitted
                             && r.RequestedSpecialVehicleType == type
                             && r.SubmittedAt < x.SubmittedAt
                             && !r.IsArchived,
                        cancellationToken);
            }
        }

        return new ServiceRequestDetailResponse
        {
            Id = x.Id,
            Status = x.Status,
            StatusLabel = StatusLabel(x.Status),
            Kind = x.Kind,
            KindLabel = KindLabel(x.Kind, x.SpecOperation),
            IsUrgent = x.IsUrgent,
            Acknowledged = x.Acknowledged,
            AcknowledgedAt = x.AcknowledgedAt,
            SubmittedAt = x.SubmittedAt,
            Phone = x.Phone,
            DueAt = x.DueAt,
            InitiatorName = initiatorName,
            InitiatorUserId = x.InitiatorUserId,
            ExecutorName = executorName,
            ExecutorUserId = x.ExecutorUserId,
            TransportType = x.TransportType,
            Body = x.Body,
            ExecutorComment = x.ExecutorComment,
            ReactionAt = x.ReactionAt,
            CompletedAt = x.CompletedAt,
            RequestedEquipmentCategory = x.RequestedEquipmentCategory,
            EquipmentAssetId = x.EquipmentAssetId,
            EquipmentAssetLabel = equipmentLabel,
            RequestedSpecialVehicleType = x.RequestedSpecialVehicleType,
            SpecialVehicleUnitId = x.SpecialVehicleUnitId,
            SpecialVehicleLabel = specLabel,
            QueueAheadCount = queueAhead,
            SpecOperation = x.SpecOperation,
            SpecPlannedAt = x.SpecPlannedAt,
            SpecArrivedAt = x.SpecArrivedAt,
            SpecReleasedAt = x.SpecReleasedAt,
            RowVersion = x.Xmin.ToString(),
            HasComplaint = !string.IsNullOrWhiteSpace(x.ComplaintText),
            ComplaintText = x.ComplaintText,
            ComplaintAt = x.ComplaintAt,
            ComplaintByName = x.ComplaintByName,
            LastEditReason = x.LastEditReason,
            LastEditedAt = x.LastEditedAt,
            LastEditedByUserId = x.LastEditedByUserId,
            IsArchived = x.IsArchived,
            Attachments = x.Attachments
                .OrderByDescending(a => a.UploadedAt)
                .Select(a => new RequestAttachmentResponse
                {
                    Id = a.Id,
                    FileName = a.FileName,
                    ContentType = a.ContentType,
                    SizeBytes = a.SizeBytes,
                    UploadedAt = a.UploadedAt
                })
                .ToList()
        };
    }

    private async Task<string?> ValidateKindSelectionAsync(
        ServiceRequestKind kind,
        string? requestedEquipmentCategory,
        string? requestedSpecialVehicleType,
        string? _,
        DateTimeOffset? specPlannedAt,
        CancellationToken cancellationToken)
    {
        if (kind == ServiceRequestKind.Equipment)
        {
            var category = requestedEquipmentCategory?.Trim();
            if (string.IsNullOrWhiteSpace(category))
            {
                return "Выберите категорию оборудования.";
            }

            // Достаточно, что такая категория/имя есть среди активных единиц (свободна или нет — неважно).
            var exists = await _db.EquipmentAssets.AsNoTracking()
                .AnyAsync(
                    x => !x.IsArchived
                         && ((x.Category != null && x.Category == category) || x.Name == category),
                    cancellationToken);
            if (!exists)
            {
                return "Категория оборудования не найдена.";
            }

            return null;
        }

        if (kind == ServiceRequestKind.SpecTech)
        {
            var typeName = requestedSpecialVehicleType?.Trim();
            if (string.IsNullOrWhiteSpace(typeName))
            {
                return "Выберите тип спецтехники.";
            }

            // SpecOperation опционален (радио Техоперации/Переезд) — required убран.
            if (specPlannedAt is null)
            {
                return "Укажите плановое время для спецтехники.";
            }

            var typeExists = await _db.SpecialVehicleUnits.AsNoTracking()
                .AnyAsync(x => x.IsActive && x.Name == typeName, cancellationToken);
            if (!typeExists)
            {
                return "Тип спецтехники не найден.";
            }

            return null;
        }

        return null;
    }

    /// <summary>Окна подачи плановой заявки бригадой: [morning) ∪ [evening).</summary>
    private static bool IsBrigadePlannedWindow(
        TimeOnly t,
        (TimeOnly MorningStart, TimeOnly MorningEnd, TimeOnly EveningStart, TimeOnly EveningEnd) w) =>
        (t >= w.MorningStart && t < w.MorningEnd)
        || (t >= w.EveningStart && t < w.EveningEnd);

    /// <summary>На accept исполнитель указывает конкретную свободную единицу нужной категории/типа.</summary>
    private async Task<string?> ApplyAssignmentOnAcceptAsync(
        ServiceRequest entity,
        TransitionServiceRequestRequest request,
        CancellationToken cancellationToken)
    {
        if (entity.Kind == ServiceRequestKind.Equipment)
        {
            var assetId = request.EquipmentAssetId ?? entity.EquipmentAssetId;
            if (assetId is null || assetId == Guid.Empty)
            {
                return "Назначьте единицу оборудования перед принятием в работу.";
            }

            var asset = await _db.EquipmentAssets.AsNoTracking()
                .FirstOrDefaultAsync(x => x.Id == assetId && !x.IsArchived, cancellationToken);
            if (asset is null)
            {
                return "Единица оборудования не найдена.";
            }

            var key = string.IsNullOrWhiteSpace(asset.Category) ? asset.Name : asset.Category!;
            if (!string.IsNullOrWhiteSpace(entity.RequestedEquipmentCategory)
                && !string.Equals(key.Trim(), entity.RequestedEquipmentCategory.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return $"Единица не из запрошенной категории «{entity.RequestedEquipmentCategory}».";
            }

            entity.EquipmentAssetId = assetId;
            return null;
        }

        if (entity.Kind == ServiceRequestKind.SpecTech)
        {
            var unitId = request.SpecialVehicleUnitId ?? entity.SpecialVehicleUnitId;
            // Единицу можно не указывать на accept — назначить отдельной кнопкой.
            if (unitId is null || unitId == Guid.Empty)
            {
                return null;
            }

            return await ApplySpecUnitAssignmentAsync(entity, unitId, cancellationToken);
        }

        return null;
    }

    private async Task<string?> ApplySpecUnitAssignmentAsync(
        ServiceRequest entity,
        Guid? unitId,
        CancellationToken cancellationToken)
    {
        if (unitId is null || unitId == Guid.Empty)
        {
            return "Выберите единицу спецтехники.";
        }

        var unit = await _db.SpecialVehicleUnits.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == unitId && x.IsActive, cancellationToken);
        if (unit is null)
        {
            return "Единица спецтехники не найдена.";
        }

        if (!string.IsNullOrWhiteSpace(entity.RequestedSpecialVehicleType)
            && !string.Equals(unit.Name.Trim(), entity.RequestedSpecialVehicleType.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return $"Единица не типа «{entity.RequestedSpecialVehicleType}».";
        }

        entity.SpecialVehicleUnitId = unitId;
        return null;
    }

    private static void SetAcknowledged(ServiceRequest entity, bool value)
    {
        entity.Acknowledged = value;
        if (value)
        {
            entity.AcknowledgedAt ??= DateTimeOffset.UtcNow;
        }
        else
        {
            entity.AcknowledgedAt = null;
        }
    }

    internal static string StatusLabel(ServiceRequestStatus status) => status switch
    {
        ServiceRequestStatus.Submitted => "Подана",
        ServiceRequestStatus.InProgress => "В работе",
        ServiceRequestStatus.Rejected => "Отклонена",
        ServiceRequestStatus.Returned => "Возвращена",
        ServiceRequestStatus.Completed => "Выполнена",
        ServiceRequestStatus.Cancelled => "Отменена",
        _ => status.ToString()
    };

    internal static string KindLabel(ServiceRequestKind kind, string? specOperation = null)
    {
        var label = kind switch
        {
            ServiceRequestKind.Equipment => "Оборудование",
            ServiceRequestKind.SpecTech => "Спецтехника",
            _ => "Другое"
        };

        if (kind == ServiceRequestKind.SpecTech && !string.IsNullOrWhiteSpace(specOperation))
        {
            return $"{label} ({specOperation.Trim()})";
        }

        return label;
    }
}
