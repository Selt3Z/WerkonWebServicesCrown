namespace Crown.Web.Models;

// DTO зеркалят контракты Crown.Api (без project reference — Web остаётся тонким UI).

public static class AppRoles
{
    public const string Administrator = "Administrator";
    public const string Dispatcher = "Dispatcher";
    public const string Department = "Department";
    public const string Customer = "Customer";
    public const string Brigade = "Brigade";
    public const string Candidate = "Candidate";

    /// <summary>Админ или диспетчер — ведут заявки, оборудование, каталог, журнал.</summary>
    public const string Staff = Administrator + "," + Dispatcher;

    public static readonly string[] All = [Administrator, Dispatcher, Department, Customer, Brigade];

    /// <summary>Роли, между которыми админ может переключать пользователя.</summary>
    public static readonly string[] Switchable = [Department, Customer, Brigade];

    public static bool IsSwitchable(string? role) => role is Department or Customer or Brigade;

    public static string Display(string? role) => role switch
    {
        Administrator => "Администратор",
        Dispatcher => "Диспетчер",
        Department => "Подразделение",
        Customer => "Заказчик",
        Brigade => "Бригада",
        Candidate => "Тестирование",
        "Initiator" => "Подразделение",
        _ => role ?? string.Empty
    };
}

public sealed class PagedResponse<T>
{
    public List<T> Items { get; set; } = [];
    public bool HasMore { get; set; }
}

public sealed class CurrentUserResponse
{
    public Guid Id { get; set; }
    public string UserName { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public List<string> Roles { get; set; } = [];
    public bool CanBeExecutor { get; set; }
    public bool CanCreateTransportRequests { get; set; }
    public bool CanManageEquipment { get; set; }
    public bool CanViewTransport { get; set; }
    public bool CanViewSpecialVehicles { get; set; }
    public bool CanViewWarehouse { get; set; }
    public bool CanViewSummary { get; set; }
    public bool CanViewAllRequests { get; set; }
    public bool CanManageAllPersonnel { get; set; }
    public bool CanFillTimesheet { get; set; }
    public bool CanManageTimesheets { get; set; }
    public bool CanViewBrigadeRating { get; set; }
    public bool CanOperateBrigadeRating { get; set; }
    public bool DocumentationEnabled { get; set; }
}

public sealed class LoginRequest
{
    public string UserName { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
}

public sealed class LoginFailureResponse
{
    public string Code { get; set; } = string.Empty;
    public DateTimeOffset? LockoutEndUtc { get; set; }
}

public enum ServiceRequestStatus
{
    Submitted = 1,
    InProgress = 2,
    Rejected = 3,
    Returned = 4,
    Completed = 5,
    Cancelled = 6
}

public enum ServiceRequestKind
{
    Other = 0,
    Equipment = 1,
    SpecTech = 2
}

public enum EquipmentAvailability
{
    Free = 0,
    Reserved = 1
}

public enum SpecialVehicleAvailability
{
    Free = 0,
    Reserved = 1,
    InUse = 2
}

public sealed class ServiceRequestListItem
{
    public long Id { get; set; }
    public ServiceRequestStatus Status { get; set; }
    public string StatusLabel { get; set; } = string.Empty;
    public ServiceRequestKind Kind { get; set; }
    public string KindLabel { get; set; } = string.Empty;
    public bool IsUrgent { get; set; }
    public bool Acknowledged { get; set; }
    public DateTimeOffset? AcknowledgedAt { get; set; }
    public string InitiatorName { get; set; } = string.Empty;
    public Guid? InitiatorUserId { get; set; }
    public DateTimeOffset SubmittedAt { get; set; }
    public DateTimeOffset? ReactionAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public string ExecutorName { get; set; } = string.Empty;
    public Guid? ExecutorUserId { get; set; }
    public string Phone { get; set; } = string.Empty;
    public string BodyPreview { get; set; } = string.Empty;
    public DateTimeOffset DueAt { get; set; }
    public bool HasComplaint { get; set; }
    public bool IsArchived { get; set; }
}

public sealed class ServiceRequestDetail
{
    public long Id { get; set; }
    public ServiceRequestStatus Status { get; set; }
    public string StatusLabel { get; set; } = string.Empty;
    public ServiceRequestKind Kind { get; set; }
    public string KindLabel { get; set; } = string.Empty;
    public bool IsUrgent { get; set; }
    public bool Acknowledged { get; set; }
    public DateTimeOffset? AcknowledgedAt { get; set; }
    public DateTimeOffset SubmittedAt { get; set; }
    public string Phone { get; set; } = string.Empty;
    public DateTimeOffset DueAt { get; set; }
    public string InitiatorName { get; set; } = string.Empty;
    public Guid? InitiatorUserId { get; set; }
    public string ExecutorName { get; set; } = string.Empty;
    public Guid? ExecutorUserId { get; set; }
    public string? TransportType { get; set; }
    public string Body { get; set; } = string.Empty;
    public string? ExecutorComment { get; set; }
    public DateTimeOffset? ReactionAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public string? RequestedEquipmentCategory { get; set; }
    public Guid? EquipmentAssetId { get; set; }
    public string? EquipmentAssetLabel { get; set; }
    public string? RequestedSpecialVehicleType { get; set; }
    public Guid? SpecialVehicleUnitId { get; set; }
    public string? SpecialVehicleLabel { get; set; }
    public int QueueAheadCount { get; set; }
    public string? SpecOperation { get; set; }
    public DateTimeOffset? SpecPlannedAt { get; set; }
    public DateTimeOffset? SpecArrivedAt { get; set; }
    public DateTimeOffset? SpecReleasedAt { get; set; }
    public string? RowVersion { get; set; }
    public bool HasComplaint { get; set; }
    public string? ComplaintText { get; set; }
    public DateTimeOffset? ComplaintAt { get; set; }
    public string? ComplaintByName { get; set; }
    public string? LastEditReason { get; set; }
    public DateTimeOffset? LastEditedAt { get; set; }
    public Guid? LastEditedByUserId { get; set; }
    public bool IsArchived { get; set; }
    public List<RequestAttachment> Attachments { get; set; } = [];
}

public sealed class RequestAssignee
{
    public Guid Id { get; set; }
    public string UserName { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
}

public sealed class TodayRequestsResponse
{
    public DateOnly Date { get; set; }
    public List<ServiceRequestListItem> Incoming { get; set; } = [];
    public List<ServiceRequestListItem> Outgoing { get; set; } = [];
}

public sealed class FileComplaintRequest
{
    public string Text { get; set; } = string.Empty;
    public bool Confirmed { get; set; }
}

public sealed class RequestAttachment
{
    public Guid Id { get; set; }
    public string FileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public DateTimeOffset UploadedAt { get; set; }
}

public sealed class AttachmentPreviewResponse
{
    public string Kind { get; set; } = "unsupported";
    public string FileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
    public string? Text { get; set; }
    public List<AttachmentPreviewSheet> Sheets { get; set; } = [];
    public List<AttachmentArchiveEntry> Entries { get; set; } = [];
    public string? Message { get; set; }
}

public sealed class AttachmentPreviewSheet
{
    public string Name { get; set; } = string.Empty;
    public List<List<string>> Rows { get; set; } = [];
}

public sealed class AttachmentArchiveEntry
{
    public string Path { get; set; } = string.Empty;
    public bool IsDirectory { get; set; }
    public long? SizeBytes { get; set; }
}

public sealed class CreateServiceRequestRequest
{
    public string Phone { get; set; } = string.Empty;
    public DateTimeOffset DueAt { get; set; }
    public Guid? InitiatorUserId { get; set; }
    public Guid ExecutorUserId { get; set; }
    public string? TransportType { get; set; }
    public string Body { get; set; } = string.Empty;
    public ServiceRequestKind Kind { get; set; } = ServiceRequestKind.Other;
    public bool IsUrgent { get; set; }
    public string? RequestedEquipmentCategory { get; set; }
    public string? RequestedSpecialVehicleType { get; set; }
    public string? SpecOperation { get; set; }
    public DateTimeOffset? SpecPlannedAt { get; set; }
}

public sealed class EditServiceRequestRequest
{
    public string Phone { get; set; } = string.Empty;
    public DateTimeOffset DueAt { get; set; }
    public string Body { get; set; } = string.Empty;
    public bool IsUrgent { get; set; }
    public ServiceRequestKind Kind { get; set; } = ServiceRequestKind.Other;
    public string? RequestedEquipmentCategory { get; set; }
    public string? RequestedSpecialVehicleType { get; set; }
    public string? SpecOperation { get; set; }
    public DateTimeOffset? SpecPlannedAt { get; set; }
    public string EditReason { get; set; } = string.Empty;
    public string? RowVersion { get; set; }
}

public sealed class TransitionServiceRequestRequest
{
    public string Action { get; set; } = string.Empty;
    public string? ExecutorComment { get; set; }
    /// <summary>Текст заявки — повторная подача после возврата.</summary>
    public string? Body { get; set; }
    public DateTimeOffset? NewDueAt { get; set; }
    public string? RowVersion { get; set; }
    public bool? Acknowledged { get; set; }
    public Guid? EquipmentAssetId { get; set; }
    public Guid? SpecialVehicleUnitId { get; set; }
}

public sealed class ReassignServiceRequestRequest
{
    public Guid ExecutorUserId { get; set; }
    public string Comment { get; set; } = string.Empty;
    public string? RowVersion { get; set; }
}

public class EquipmentAsset
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string InventoryNumber { get; set; } = string.Empty;
    public string? Category { get; set; }
    public string? Description { get; set; }
    public Guid? CurrentLocationUserId { get; set; }
    public string? CurrentLocationLabel { get; set; }
    public Guid? OwnerUserId { get; set; }
    public string? OwnerLabel { get; set; }
    public EquipmentAvailability Availability { get; set; }
    public long? ReservedByRequestId { get; set; }
    public bool IsArchived { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}

public sealed class EquipmentMovement
{
    public Guid Id { get; set; }
    public DateTimeOffset OccurredAt { get; set; }
    public Guid? FromLocationUserId { get; set; }
    public string? FromLocationLabel { get; set; }
    public Guid? ToLocationUserId { get; set; }
    public string? ToLocationLabel { get; set; }
    public long? ServiceRequestId { get; set; }
    public string? Note { get; set; }
    public string? ByUserDisplayName { get; set; }
}

public sealed class EquipmentAssetDetail : EquipmentAsset
{
    public List<EquipmentMovement> Movements { get; set; } = [];
}

public sealed class EquipmentRequestCategory
{
    public string Name { get; set; } = string.Empty;
    public int FreeCount { get; set; }
    public int TotalActive { get; set; }
}

public sealed class SaveEquipmentAssetRequest
{
    public string Name { get; set; } = string.Empty;
    public string InventoryNumber { get; set; } = string.Empty;
    public string? Category { get; set; }
    public string? Description { get; set; }
    public Guid? CurrentLocationUserId { get; set; }
    public string? CurrentLocationLabel { get; set; }
    public Guid? OwnerUserId { get; set; }
    public string? OwnerLabel { get; set; }
}

public sealed class EquipmentLocationOption
{
    public Guid Id { get; set; }
    public string DisplayName { get; set; } = string.Empty;
}

public sealed class SpecialVehicleUnit
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? PlateOrNote { get; set; }
    public SpecialVehicleAvailability Availability { get; set; }
    public long? ReservedByRequestId { get; set; }
    public bool IsActive { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}

public sealed class SaveSpecialVehicleUnitRequest
{
    public string Name { get; set; } = string.Empty;
    public string? PlateOrNote { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class SpecialVehicleAvailabilityPayload
{
    public List<SpecialVehicleTypeAvailability> Types { get; set; } = [];
    public List<SpecialVehicleUnit> FreeUnits { get; set; } = [];
}

public sealed class SpecialVehicleTypeAvailability
{
    public string Name { get; set; } = string.Empty;
    public int FreeCount { get; set; }
    public int TotalActive { get; set; }
}

public sealed class WarehousePart
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Code { get; set; }
    public string? Barcode { get; set; }
    public string? Category { get; set; }
    public decimal DefaultUnitPrice { get; set; }
    public string DefaultUnit { get; set; } = string.Empty;
    public decimal QuantityOnHand { get; set; }
    public decimal MinQuantityOnHand { get; set; }
    public string? Description { get; set; }
    public bool IsArchived { get; set; }
}

public sealed class SaveWarehousePartRequest
{
    public string Name { get; set; } = string.Empty;
    public string Code { get; set; } = string.Empty;
    public string? Barcode { get; set; }
    public string? Category { get; set; }
    public decimal DefaultUnitPrice { get; set; }
    public string DefaultUnit { get; set; } = "шт";
    public decimal QuantityOnHand { get; set; }
    public decimal MinQuantityOnHand { get; set; } = 1m;
    public string? Description { get; set; }
}

public sealed class CatalogPart
{
    public Guid Id { get; set; }
    public Guid OwnerUserId { get; set; }
    public string OwnerDisplayName { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Code { get; set; }
    public string? Category { get; set; }
    public decimal DefaultUnitPrice { get; set; }
    public string DefaultUnit { get; set; } = string.Empty;
    public string? Description { get; set; }
    public int? SlaHours { get; set; }
    public bool IsActive { get; set; }
}

public sealed class SaveCatalogPartRequest
{
    public Guid? OwnerUserId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Code { get; set; }
    public string? Category { get; set; }
    public decimal DefaultUnitPrice { get; set; }
    public string DefaultUnit { get; set; } = "шт";
    public string? Description { get; set; }
    public int? SlaHours { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>Единицы измерения — зеркало API MeasurementUnits.All.</summary>
public static class MeasurementUnitOptions
{
    public static readonly string[] All = ["шт", "л", "кг", "м", "компл", "уп"];
}

public sealed class AuditLogItem
{
    public Guid Id { get; set; }
    public DateTime OccurredAtUtc { get; set; }
    public string UserDisplayName { get; set; } = string.Empty;
    public Guid? UserId { get; set; }
    public string Action { get; set; } = string.Empty;
    public string EntityType { get; set; } = string.Empty;
    public string Summary { get; set; } = string.Empty;
    public string? EntityUrl { get; set; }
}

public sealed class AuditLogUserOption
{
    public Guid UserId { get; set; }
    public string DisplayName { get; set; } = string.Empty;
}

public sealed class ClearAuditLogRequest
{
    public string? Confirmation { get; set; }
    public string? Password { get; set; }
}

public sealed class ClearAuditLogResult
{
    public int Deleted { get; set; }
}

public sealed class ClearBrigadeCatalogRequest
{
    public string? Confirmation { get; set; }
    public string? Password { get; set; }
}

public sealed class ClearBrigadeCatalogResult
{
    public int Deleted { get; set; }
}

public sealed class UserListItem
{
    public Guid Id { get; set; }
    public string UserName { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string? BrigadeNumber { get; set; }
    public string? BrigadeWorkshop { get; set; }
    public string Role { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
    public string? Email { get; set; }
    public Guid? IgnoreNotifyUserId { get; set; }
    public DateTime? LastActivityAtUtc { get; set; }
}

public sealed class DepartmentOption
{
    public Guid Id { get; set; }
    public string DisplayName { get; set; } = string.Empty;
}

public sealed class DocumentationLibrary
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public bool CanWrite { get; set; }
    public bool CanManageMembers { get; set; }
    public int FileCount { get; set; }
    public long TotalSizeBytes { get; set; }
    public int SortOrder { get; set; }
    public bool IsActive { get; set; }
    public string? InboxFolderKey { get; set; }
}

public sealed class DocumentationGlobalSearch
{
    public string Query { get; set; } = string.Empty;
    public List<DocumentationGlobalSearchHit> Hits { get; set; } = [];
}

public sealed class DocumentationGlobalSearchHit
{
    public Guid LibraryId { get; set; }
    public string LibraryName { get; set; } = string.Empty;
    public bool IsFolder { get; set; }
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? PathLabel { get; set; }
    public Guid? FolderId { get; set; }
    public long? SizeBytes { get; set; }
    public DateTimeOffset? At { get; set; }
}

public sealed class DocumentationFolderItem
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public Guid? ParentFolderId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public string? PathLabel { get; set; }
}

public sealed class DocumentationFileItem
{
    public Guid Id { get; set; }
    public string FileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public Guid? FolderId { get; set; }
    public DateTimeOffset UploadedAt { get; set; }
    public string? PathLabel { get; set; }
}

public sealed class DocumentationBrowse
{
    public Guid LibraryId { get; set; }
    public string LibraryName { get; set; } = string.Empty;
    public Guid? FolderId { get; set; }
    public string? FolderName { get; set; }
    public Guid? ParentFolderId { get; set; }
    public bool CanWrite { get; set; }
    public bool DeletesPermanently { get; set; }
    public bool CanViewTrash { get; set; }
    public bool CanClearTrash { get; set; }
    public string? SearchQuery { get; set; }
    public List<DocumentationFolderItem> Folders { get; set; } = [];
    public List<DocumentationFileItem> Files { get; set; } = [];
}

public sealed class DocumentationTrashItem
{
    public Guid Id { get; set; }
    public bool IsFolder { get; set; }
    public string Name { get; set; } = string.Empty;
    public long? SizeBytes { get; set; }
    public DateTimeOffset DeletedAt { get; set; }
    public string? PathLabel { get; set; }
}

public sealed class DocumentationTrash
{
    public Guid LibraryId { get; set; }
    public string LibraryName { get; set; } = string.Empty;
    public bool CanClearTrash { get; set; }
    public int RetentionDays { get; set; }
    public List<DocumentationTrashItem> Items { get; set; } = [];
}

public sealed class DocumentationAclUser
{
    public Guid UserId { get; set; }
    public string DisplayName { get; set; } = string.Empty;
    public string UserName { get; set; } = string.Empty;
    public string Role { get; set; } = string.Empty;
    public string? BrigadeWorkshop { get; set; }
    public bool IsActive { get; set; }
}

public sealed class DocumentationLibraryMember
{
    public Guid UserId { get; set; }
    public string DisplayName { get; set; } = string.Empty;
    public string UserName { get; set; } = string.Empty;
    public bool CanWrite { get; set; }
}

public sealed class DocumentationInboxInfo
{
    public Guid LibraryId { get; set; }
    public string FolderKey { get; set; } = string.Empty;
    public string HostInboxPath { get; set; } = string.Empty;
    public string RelativeInboxPath { get; set; } = string.Empty;
    public int PendingFileCount { get; set; }
    public long MaxInboxFileBytes { get; set; }
}

public sealed class DocumentationInboxSyncResult
{
    public Guid? LibraryId { get; set; }
    public string? FolderKey { get; set; }
    public string HostInboxPath { get; set; } = string.Empty;
    public int Imported { get; set; }
    public int Updated { get; set; }
    public int Skipped { get; set; }
    public int Failed { get; set; }
    public int FoldersCreated { get; set; }
    public int PendingBefore { get; set; }
    public List<string> Messages { get; set; } = [];
}

public sealed class DepartmentPermissionUser
{
    public Guid UserId { get; set; }
    public string DisplayName { get; set; } = string.Empty;
    public string UserName { get; set; } = string.Empty;
    public string Role { get; set; } = string.Empty;
    public string? BrigadeNumber { get; set; }
    public string? BrigadeWorkshop { get; set; }
    public bool IsActive { get; set; }
    public bool CanBeExecutor { get; set; }
    public bool CanCreateTransportRequests { get; set; }
    public bool CanManageEquipment { get; set; }
    public bool CanViewTransport { get; set; }
    public bool CanViewSpecialVehicles { get; set; }
    public bool CanViewWarehouse { get; set; }
    public bool CanViewSummary { get; set; }
    public bool CanViewAllRequests { get; set; }
    public bool CanManageAllPersonnel { get; set; }
    public bool CanFillTimesheet { get; set; }
    public bool CanManageTimesheets { get; set; }
    public bool CanViewBrigadeRating { get; set; }
    public bool CanOperateBrigadeRating { get; set; }
    public bool DocumentationEnabled { get; set; }
}

public sealed class UpdateDepartmentPermissionsRequest
{
    public List<DepartmentPermissionUserToggle> Users { get; set; } = [];
}

public sealed class DepartmentPermissionUserToggle
{
    public Guid UserId { get; set; }
    public bool CanBeExecutor { get; set; }
    public bool CanCreateTransportRequests { get; set; }
    public bool CanManageEquipment { get; set; }
    public bool CanViewTransport { get; set; }
    public bool CanViewSpecialVehicles { get; set; }
    public bool CanViewWarehouse { get; set; }
    public bool CanViewSummary { get; set; }
    public bool CanViewAllRequests { get; set; }
    public bool CanManageAllPersonnel { get; set; }
    public bool CanFillTimesheet { get; set; }
    public bool CanManageTimesheets { get; set; }
    public bool CanViewBrigadeRating { get; set; }
    public bool CanOperateBrigadeRating { get; set; }
    public bool DocumentationEnabled { get; set; }
}

public sealed class BrigadeParticipant
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string UserName { get; set; } = string.Empty;
    public string? Workshop { get; set; }
    public string? Number { get; set; }
}

public sealed class StoppageActItem
{
    public Guid Id { get; set; }
    public string Text { get; set; } = string.Empty;
    public bool IsActive { get; set; }
    public int SortOrder { get; set; }
    public int? UsageCount { get; set; }
}

public sealed class StoppageActItemUsage
{
    public string Source { get; set; } = string.Empty;
    public Guid RecordId { get; set; }
    public string Kind { get; set; } = string.Empty;
    public DateOnly ReportDate { get; set; }
    public string Brigade { get; set; } = string.Empty;
    public int? SequenceNo { get; set; }
    public string? Comment { get; set; }
    public bool? IsResolved { get; set; }
}

public sealed class SaveStoppageActItemRequest
{
    public string Text { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
    public int SortOrder { get; set; }
}

public sealed class MergeStoppageActItemsRequest
{
    public List<Guid> Ids { get; set; } = [];
    public string Text { get; set; } = string.Empty;
}

public sealed class MergeStoppageActItemsResult
{
    public Guid Id { get; set; }
    public string Text { get; set; } = string.Empty;
    public int MergedCount { get; set; }
    public int UsageUpdated { get; set; }
}

public sealed class StoppageWorkItem
{
    public Guid Id { get; set; }
    public string Text { get; set; } = string.Empty;
    public bool IsActive { get; set; }
    public int SortOrder { get; set; }
}

public sealed class SaveStoppageWorkItemRequest
{
    public string Text { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
    public int SortOrder { get; set; }
}

public sealed class CatalogLinesImportResult
{
    public int Parsed { get; set; }
    public int Imported { get; set; }
    public int SkippedDuplicates { get; set; }
}

public sealed class CatalogLinesImportAnalyzeResult
{
    public int Parsed { get; set; }
    public int WouldImport { get; set; }
    public int SkippedDuplicates { get; set; }
}

public sealed class StoppageActItemsList
{
    public List<StoppageActItem> Items { get; set; } = [];
    public int Total { get; set; }
}

public sealed class StoppageWorkItemsList
{
    public List<StoppageWorkItem> Items { get; set; } = [];
    public int Total { get; set; }
}

public sealed class PersonnelPerson
{
    public Guid Id { get; set; }
    public Guid OwnerUserId { get; set; }
    public string OwnerDisplayName { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string? Position { get; set; }
    public string? TabNumber { get; set; }
    public bool IsActive { get; set; }
}

public sealed class SavePersonnelPersonRequest
{
    public Guid? OwnerUserId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string? Position { get; set; }
    public string? TabNumber { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class TimesheetMonth
{
    public Guid OwnerUserId { get; set; }
    public int Year { get; set; }
    public int Month { get; set; }
    public bool CanEditFreely { get; set; }
    public int CommentMinLength { get; set; }
    public List<TimesheetPersonRow> People { get; set; } = [];
    public List<TimesheetChangeRow> Changes { get; set; } = [];
}

public sealed class TimesheetPersonRow
{
    public Guid Id { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string? Position { get; set; }
    public string? TabNumber { get; set; }
    public bool HasNorm { get; set; }
    public List<TimesheetDayMark> Days { get; set; } = [];
}

public sealed class TimesheetDayMark
{
    public int Day { get; set; }
    public string Code { get; set; } = string.Empty;
}

public sealed class TimesheetChangeRow
{
    public Guid PersonId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public DateOnly WorkDate { get; set; }
    public string? OldCode { get; set; }
    public string? NewCode { get; set; }
    public string? Comment { get; set; }
    public string ChangedBy { get; set; } = string.Empty;
    public DateTime ChangedAtUtc { get; set; }
}

public sealed class SaveTimesheetRequest
{
    public Guid? OwnerUserId { get; set; }
    public int Year { get; set; }
    public int Month { get; set; }
    public List<SaveTimesheetMark> Marks { get; set; } = [];
}

public sealed class SaveTimesheetMark
{
    public Guid PersonId { get; set; }
    public int Day { get; set; }
    public string? Code { get; set; }
    public string? Comment { get; set; }
}

public sealed class StoppageRemarkItem
{
    public Guid Id { get; set; }
    public Guid? ActItemId { get; set; }
    public string Text { get; set; } = string.Empty;
    public string Comment { get; set; } = string.Empty;
    public bool IsManual { get; set; }
    public bool IsResolved { get; set; }
    public DateTimeOffset? ResolvedAt { get; set; }
    public int SortOrder { get; set; }
}

public class BrigadeStoppageListItem
{
    public Guid Id { get; set; }
    public DateOnly ReportDate { get; set; }
    public Guid BrigadeUserId { get; set; }
    public string BrigadeName { get; set; } = string.Empty;
    public string MasterName { get; set; } = string.Empty;
    public Guid? MasterPersonId { get; set; }
    public string StoppedByName { get; set; } = string.Empty;
    public Guid? StoppedByUserId { get; set; }
    public Guid? StoppedByPersonId { get; set; }
    public TimeOnly StoppedAt { get; set; }
    public TimeOnly? RestartedAt { get; set; }
    public decimal Hours { get; set; }
    public string WorkDescription { get; set; } = string.Empty;
    public Guid? WorkItemId { get; set; }
    public bool IsWorkManual { get; set; } = true;
    public string? Notes { get; set; }
    public int RemarkCount { get; set; }
    public int UnresolvedRemarkCount { get; set; }
}

public sealed class BrigadeStoppageDetail : BrigadeStoppageListItem
{
    public List<StoppageRemarkItem> Remarks { get; set; } = [];
}

public sealed class BrigadeStoppagesPage
{
    public List<BrigadeStoppageListItem> Items { get; set; } = [];
    public bool HasMore { get; set; }
    public string Period { get; set; } = "month";
    public DateOnly PeriodStart { get; set; }
    public DateOnly PeriodEnd { get; set; }
    public int EarliestYear { get; set; }
}

public sealed class SaveStoppageRemarkRequest
{
    public Guid? Id { get; set; }
    public Guid? ActItemId { get; set; }
    public string Text { get; set; } = string.Empty;
    public string Comment { get; set; } = string.Empty;
    public bool IsManual { get; set; }
    public bool IsResolved { get; set; }
}

public sealed class SaveBrigadeStoppageRequest
{
    public Guid BrigadeUserId { get; set; }
    public DateOnly ReportDate { get; set; }
    public string? MasterName { get; set; }
    public Guid? MasterPersonId { get; set; }
    public Guid? StoppedByUserId { get; set; }
    public Guid? StoppedByPersonId { get; set; }
    public string? StoppedByName { get; set; }
    public TimeOnly StoppedAt { get; set; }
    public TimeOnly? RestartedAt { get; set; }
    public string WorkDescription { get; set; } = string.Empty;
    public Guid? WorkItemId { get; set; }
    public bool IsWorkManual { get; set; } = true;
    public string? Notes { get; set; }
    public List<SaveStoppageRemarkRequest> Remarks { get; set; } = [];
}

public sealed class SetRemarkResolvedRequest
{
    public bool IsResolved { get; set; }
}

// ---------- Проверки бригад ----------

public enum BrigadeInspectionKind
{
    Supervising = 1,
    Pdk = 2,
    Pbiot = 3,
    Ppk = 4,
    Okn = 5
}

public enum BrigadeInspectionOutcome
{
    Prescription = 1,
    Remark = 2,
    Stoppage = 3
}

public sealed class BrigadeInspectionRemarkItem
{
    public Guid Id { get; set; }
    public Guid? ActItemId { get; set; }
    public string Text { get; set; } = string.Empty;
    public string? Comment { get; set; }
    public bool IsManual { get; set; }
    public bool IsResolved { get; set; }
    public DateTimeOffset? ResolvedAt { get; set; }
    public int SortOrder { get; set; }
}

public class BrigadeInspectionListItem
{
    public Guid Id { get; set; }
    public BrigadeInspectionKind Kind { get; set; }
    public int SequenceNo { get; set; }
    public DateOnly ReportDate { get; set; }
    public string Workshop { get; set; } = string.Empty;
    public Guid BrigadeUserId { get; set; }
    public string BrigadeNumber { get; set; } = string.Empty;
    public Guid? MasterPersonId { get; set; }
    public string MasterName { get; set; } = string.Empty;
    public string? Well { get; set; }
    public Guid? CheckerPersonId { get; set; }
    public string CheckerName { get; set; } = string.Empty;
    public string? CheckerPosition { get; set; }
    public DateOnly? FixDate { get; set; }
    public bool FixDateIsManual { get; set; }
    public string? FixDateManualText { get; set; }
    public BrigadeInspectionOutcome? Outcome { get; set; }
    public bool StopPoint { get; set; }
    public bool HasExplanation { get; set; }
    public Guid? DepartmentUserId { get; set; }
    public string? DepartmentName { get; set; }
    public string? FixResponsibleText { get; set; }
    public string? PrescriptionNumber { get; set; }
    public DateOnly? ReportSentDate { get; set; }
    public string? FixReportText { get; set; }
    public Guid? FixResponsiblePersonId { get; set; }
    public string? FixResponsibleName { get; set; }
    public bool IsUpp { get; set; }
    public string? Notes { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public int RemarkCount { get; set; }
    public int UnresolvedRemarkCount { get; set; }
    public List<string> RemarkTexts { get; set; } = [];
}

public sealed class BrigadeInspectionsPage
{
    public List<BrigadeInspectionListItem> Items { get; set; } = [];
    public bool HasMore { get; set; }
    public string Period { get; set; } = "month";
    public DateOnly PeriodStart { get; set; }
    public DateOnly PeriodEnd { get; set; }
    public int EarliestYear { get; set; }
}

public sealed class BrigadeInspectionDetail : BrigadeInspectionListItem
{
    public List<BrigadeInspectionRemarkItem> Remarks { get; set; } = [];
}

public sealed class SaveInspectionRemarkRequest
{
    public Guid? ActItemId { get; set; }
    public string Text { get; set; } = string.Empty;
    public string? Comment { get; set; }
    public bool IsManual { get; set; }
    public bool IsResolved { get; set; }
}

public sealed class SaveBrigadeInspectionRequest
{
    public BrigadeInspectionKind Kind { get; set; }
    public DateOnly ReportDate { get; set; }
    public Guid BrigadeUserId { get; set; }
    public Guid? MasterPersonId { get; set; }
    public string? MasterName { get; set; }
    public string? NewMasterFullName { get; set; }
    public string? NewMasterPosition { get; set; }
    public string? Well { get; set; }
    public Guid? DepartmentUserId { get; set; }
    public Guid? CheckerPersonId { get; set; }
    public string? CheckerName { get; set; }
    public string? CheckerPosition { get; set; }
    public string? NewCheckerFullName { get; set; }
    public string? NewCheckerPosition { get; set; }
    public DateOnly? FixDate { get; set; }
    public bool FixDateIsManual { get; set; }
    public string? FixDateManualText { get; set; }
    public BrigadeInspectionOutcome? Outcome { get; set; }
    public bool StopPoint { get; set; }
    public bool HasExplanation { get; set; }
    public string? FixResponsibleText { get; set; }
    public string? PrescriptionNumber { get; set; }
    public DateOnly? ReportSentDate { get; set; }
    public string? FixReportText { get; set; }
    public Guid? FixResponsiblePersonId { get; set; }
    public string? FixResponsibleName { get; set; }
    public bool IsUpp { get; set; }
    public string? Notes { get; set; }
    public List<SaveInspectionRemarkRequest> Remarks { get; set; } = [];
}

public sealed class WorkshopPersonnelItem
{
    public Guid Id { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string? Position { get; set; }
    public Guid OwnerUserId { get; set; }
    public string BrigadeName { get; set; } = string.Empty;
}

public sealed class BrigadeRatingDashboard
{
    public string Period { get; set; } = "month";
    public int EarliestYear { get; set; }
    public DateOnly PeriodStart { get; set; }
    public DateOnly PeriodEnd { get; set; }
    public int StoppageCount { get; set; }
    public int RemarkCount { get; set; }
    public int ResolvedRemarkCount { get; set; }
    public int UnresolvedRemarkCount { get; set; }
    public decimal TotalHours { get; set; }
    public decimal ResolutionRatePercent { get; set; }
    public decimal AverageHours { get; set; }
    public int ClaimCount { get; set; }
    public int ResolvedClaimCount { get; set; }
    public int UnresolvedClaimCount { get; set; }
    public decimal ClaimResolutionRatePercent { get; set; }
    public int InspectionCount { get; set; }
    public int PpkCount { get; set; }
    public int UppCount { get; set; }
    public int PdkCount { get; set; }
    public int OknCount { get; set; }
    public BrigadeRatingPeriodComparison PeriodComparison { get; set; } = new();
    public List<BrigadeDailyTrendPoint> DailyTrend { get; set; } = [];
    public List<StopperTopItem> TopStoppers { get; set; } = [];
    public List<BrigadeRankItem> BrigadeRanking { get; set; } = [];
    public List<RemarkTopItem> TopClaims { get; set; } = [];
    public List<RemarkTopItem> TopRemarks { get; set; } = [];
    public List<WorkTopItem> TopWorks { get; set; } = [];
    public List<WorkTopItem> TopWorksByHours { get; set; } = [];
    public List<BrigadeStoppageListItem> Stoppages { get; set; } = [];
}

public sealed class BrigadeRatingPeriodComparison
{
    public DateOnly PreviousPeriodStart { get; set; }
    public DateOnly PreviousPeriodEnd { get; set; }
    public int PreviousStoppageCount { get; set; }
    public int PreviousRemarkCount { get; set; }
    public int PreviousResolvedRemarkCount { get; set; }
    public int PreviousUnresolvedRemarkCount { get; set; }
    public decimal PreviousTotalHours { get; set; }
    public decimal PreviousResolutionRatePercent { get; set; }
    public decimal PreviousAverageHours { get; set; }
    public int PreviousClaimCount { get; set; }
    public int PreviousResolvedClaimCount { get; set; }
    public int PreviousUnresolvedClaimCount { get; set; }
    public decimal PreviousClaimResolutionRatePercent { get; set; }
    public int PreviousInspectionCount { get; set; }
}

public sealed class BrigadeDailyTrendPoint
{
    public DateOnly Date { get; set; }
    public string Label { get; set; } = string.Empty;
    public int StoppageCount { get; set; }
    public decimal Hours { get; set; }
    public int RemarkCount { get; set; }
    public int UnresolvedRemarkCount { get; set; }

    /// <summary>Нарушения в бакете: пункты остановок + проверки/ППК + сводка СВ.</summary>
    public int ClaimCount { get; set; }
}

public sealed class StopperTopItem
{
    public string Name { get; set; } = string.Empty;
    public int StoppageCount { get; set; }
    public decimal TotalHours { get; set; }
}

public sealed class BrigadeRankItem
{
    public Guid BrigadeUserId { get; set; }
    public string BrigadeName { get; set; } = string.Empty;
    public string MasterName { get; set; } = string.Empty;
    public string? Workshop { get; set; }
    public int StoppageCount { get; set; }
    public int RemarkCount { get; set; }
    public int UnresolvedRemarkCount { get; set; }
    public int ClaimCount { get; set; }
    public int UnresolvedClaimCount { get; set; }
    public int ResolvedClaimCount { get; set; }
    public int InspectionCount { get; set; }
    public int PpkCount { get; set; }
    public int UppCount { get; set; }
    public int PenaltyCount { get; set; }
    public decimal PenaltyHours { get; set; }
    public decimal TotalHours { get; set; }
    public decimal Score { get; set; }
}

public sealed class RemarkTopItem
{
    public string Text { get; set; } = string.Empty;
    public int Count { get; set; }
}

public sealed class WorkTopItem
{
    public string Text { get; set; } = string.Empty;
    public int Count { get; set; }
    public decimal TotalHours { get; set; }
}

public sealed class BrigadeTopDetails
{
    public string Kind { get; set; } = string.Empty;
    public string Key { get; set; } = string.Empty;
    public List<BrigadeTopDetailItem> Items { get; set; } = [];
}

public sealed class BrigadeTopDetailItem
{
    public string Source { get; set; } = string.Empty;
    public Guid Id { get; set; }
    public DateOnly ReportDate { get; set; }
    public string BrigadeName { get; set; } = string.Empty;
    public decimal? Hours { get; set; }
    public string? Summary { get; set; }
    public string? InspectionKind { get; set; }
}

public sealed class SpreadsheetImportPreview
{
    public List<string> Headers { get; set; } = [];
    public List<List<string>> SampleRows { get; set; } = [];
    public int TotalRows { get; set; }
}

public sealed class SpreadsheetImportCommitRequest
{
    public string FileBase64 { get; set; } = string.Empty;
    public int? NameColumn { get; set; }
    public int? InventoryNumberColumn { get; set; }
    public int? CategoryColumn { get; set; }
    public int? DescriptionColumn { get; set; }
    public int? LocationColumn { get; set; }

    // Остановки
    public int? ReportDateColumn { get; set; }
    public int? BrigadeColumn { get; set; }
    public int? MasterColumn { get; set; }
    public int? StoppedByColumn { get; set; }
    public int? StoppedAtColumn { get; set; }
    public int? RestartedAtColumn { get; set; }
    public int? WorkColumn { get; set; }
    public int? RemarksColumn { get; set; }

    // Проверки / ППК
    public string? InspectionKind { get; set; }
    public int? OutcomeColumn { get; set; }
    public int? WellColumn { get; set; }
    public int? CheckerColumn { get; set; }
    public int? CheckerPositionColumn { get; set; }
    public int? StopPointColumn { get; set; }
    public int? HasExplanationColumn { get; set; }
    public int? FixDateColumn { get; set; }
    public int? FixReportColumn { get; set; }
    public int? FixResponsibleColumn { get; set; }
    public int? PrescriptionNumberColumn { get; set; }
    public int? ReportSentColumn { get; set; }
}

public sealed class SpreadsheetImportCommitResult
{
    public int Created { get; set; }
    public int Skipped { get; set; }
    public int Errors { get; set; }
    public List<SpreadsheetImportRowError> ErrorRows { get; set; } = [];
}

public sealed class SpreadsheetImportAnalyzeResult
{
    public int TotalRows { get; set; }
    public int OkRows { get; set; }
    public int Skipped { get; set; }
    public int Errors { get; set; }
    public int MergedRows { get; set; }
    public int Duplicates { get; set; }
    public List<string> MissingBrigades { get; set; } = [];
    public List<string> MissingLocations { get; set; } = [];
    public List<SpreadsheetImportRowError> SampleErrors { get; set; } = [];
}

public sealed class SpreadsheetImportRowError
{
    public int RowNumber { get; set; }
    public string Code { get; set; } = string.Empty;
    public string? Detail { get; set; }
}

// ---------- Сводка супервайзера ----------

public sealed class SupervisorViolationItem
{
    public Guid Id { get; set; }
    public Guid? ActItemId { get; set; }
    public string ViolationTypeText { get; set; } = string.Empty;
    public bool IsManual { get; set; }
    public string? Description { get; set; }
    public string? MeasuresTaken { get; set; }
    public decimal StopHours { get; set; }
    public decimal PenaltyHours { get; set; }
    public string? FixProposal { get; set; }
    public string? Note { get; set; }
    public int SortOrder { get; set; }
}

public class SupervisorVisitListItem
{
    public Guid Id { get; set; }
    public Guid BrigadeUserId { get; set; }
    public string BrigadeName { get; set; } = string.Empty;
    public string BrigadeNumber { get; set; } = string.Empty;
    public string WellNumber { get; set; } = string.Empty;
    public string? OilField { get; set; }
    public string? Workshop { get; set; }
    public string? Enterprise { get; set; }
    public string? RepairCode { get; set; }
    public string? WorkType { get; set; }
    public string? WorkDuringVisit { get; set; }
    public DateOnly VisitDate { get; set; }
    public TimeOnly? StartedAt { get; set; }
    public TimeOnly? EndedAt { get; set; }
    public string SupervisorName { get; set; } = string.Empty;
    public int ViolationCount { get; set; }
    public decimal TotalStopHours { get; set; }
    public decimal TotalPenaltyHours { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
}

public sealed class SupervisorVisitDetail : SupervisorVisitListItem
{
    public List<SupervisorViolationItem> Violations { get; set; } = [];
}

public sealed class SupervisorVisitsPage
{
    public List<SupervisorVisitListItem> Items { get; set; } = [];
    public bool HasMore { get; set; }
    public string Period { get; set; } = "month";
    public DateOnly PeriodStart { get; set; }
    public DateOnly PeriodEnd { get; set; }
    public int EarliestYear { get; set; }
}

public sealed class SaveSupervisorViolationRequest
{
    public Guid? ActItemId { get; set; }
    public string? ViolationTypeText { get; set; }
    public bool IsManual { get; set; }
    public string? Description { get; set; }
    public string? MeasuresTaken { get; set; }
    public decimal StopHours { get; set; }
    public decimal PenaltyHours { get; set; }
    public string? FixProposal { get; set; }
    public string? Note { get; set; }
}

public sealed class SaveSupervisorVisitRequest
{
    public Guid BrigadeUserId { get; set; }
    public string? WellNumber { get; set; }
    public string? OilField { get; set; }
    public string? Workshop { get; set; }
    public string? Enterprise { get; set; }
    public string? RepairCode { get; set; }
    public string? WorkType { get; set; }
    public string? WorkDuringVisit { get; set; }
    public DateOnly VisitDate { get; set; }
    public TimeOnly? StartedAt { get; set; }
    public TimeOnly? EndedAt { get; set; }
    public string? SupervisorName { get; set; }
    public List<SaveSupervisorViolationRequest> Violations { get; set; } = [];
}

public sealed class SupervisorSummaryImportCommitRequest
{
    public string FileBase64 { get; set; } = string.Empty;
    public int? WellNumberColumn { get; set; }
    public int? OilFieldColumn { get; set; }
    public int? WorkshopColumn { get; set; }
    public int? EnterpriseColumn { get; set; }
    public int? ContractorColumn { get; set; }
    public int? BrigadeColumn { get; set; }
    public int? RepairCodeColumn { get; set; }
    public int? WorkTypeColumn { get; set; }
    public int? WorkDuringVisitColumn { get; set; }
    public int? VisitDateColumn { get; set; }
    public int? StartedAtColumn { get; set; }
    public int? EndedAtColumn { get; set; }
    public int? SupervisorColumn { get; set; }
    public int? ViolationTypeColumn { get; set; }
    public int? DescriptionColumn { get; set; }
    public int? MeasuresTakenColumn { get; set; }
    public int? StopHoursColumn { get; set; }
    public int? PenaltyHoursColumn { get; set; }
    public int? FixProposalColumn { get; set; }
    public int? NoteColumn { get; set; }
}

public sealed class SupervisorSummaryImportAnalyzeResult
{
    public int TotalRows { get; set; }
    public int SkipNotMasterneft { get; set; }
    public int ErrorRows { get; set; }
    public int OkRows { get; set; }
    public int EstimatedVisits { get; set; }
    public int DuplicateVisits { get; set; }
    public List<string> MissingBrigades { get; set; } = [];
    public List<SpreadsheetImportRowError> SampleErrors { get; set; } = [];
}

public sealed class SaveUserRequest
{
    public string UserName { get; set; } = string.Empty;
    public string? Password { get; set; }
    public string? CurrentPassword { get; set; }
    public string DisplayName { get; set; } = string.Empty;
    public string? BrigadeNumber { get; set; }
    public string? BrigadeWorkshop { get; set; }
    public string Role { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
    public string? Email { get; set; }
    public Guid? IgnoreNotifyUserId { get; set; }
}

public sealed class FeedbackListItem
{
    public Guid Id { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset LastActivityAt { get; set; }
    public bool AwaitingStaff { get; set; }
    public Guid UserId { get; set; }
    public string DisplayName { get; set; } = string.Empty;
    public string? SectionKey { get; set; }
    public string? SectionLabel { get; set; }
    public string BodyPreview { get; set; } = string.Empty;
    public int AttachmentCount { get; set; }
    public int MessageCount { get; set; }
    public bool HasStaffReply { get; set; }
    public bool Shared { get; set; }
    public int ViewerCount { get; set; }
}

public sealed class FeedbackViewerItem
{
    public Guid UserId { get; set; }
    public string DisplayName { get; set; } = string.Empty;
    public DateTimeOffset GrantedAt { get; set; }
}

public sealed class FeedbackShareCandidate
{
    public Guid Id { get; set; }
    public string DisplayName { get; set; } = string.Empty;
    public string UserName { get; set; } = string.Empty;
}

public sealed class FeedbackDetail
{
    public Guid Id { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset LastActivityAt { get; set; }
    public bool AwaitingStaff { get; set; }
    public Guid UserId { get; set; }
    public string DisplayName { get; set; } = string.Empty;
    public string? SectionKey { get; set; }
    public string? SectionLabel { get; set; }
    public string Body { get; set; } = string.Empty;
    public List<FeedbackAttachmentItem> Attachments { get; set; } = [];
    public List<FeedbackMessageItem> Messages { get; set; } = [];
}

public sealed class FeedbackMessageItem
{
    public Guid Id { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public Guid AuthorUserId { get; set; }
    public string AuthorDisplayName { get; set; } = string.Empty;
    public bool IsStaff { get; set; }
    public string Body { get; set; } = string.Empty;
}

public sealed class FeedbackAttachmentItem
{
    public Guid Id { get; set; }
    public string FileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
}

public sealed class SettingsResponse
{
    public string TimeZoneId { get; set; } = string.Empty;
    public string Theme { get; set; } = "light";
    public string CurrencyCode { get; set; } = "RUB";
    public int CurrencyDecimalPlaces { get; set; } = 2;
    public bool HideArchivedByDefault { get; set; } = true;
    public bool DispatcherCanHardDelete { get; set; }
    public bool WarehouseEnabled { get; set; }
    public int AuditRetentionDays { get; set; } = 30;
    public int DocumentationTrashRetentionDays { get; set; } = 7;
    public int ListPageSize { get; set; } = 30;
    public int MaxAttachmentFileMb { get; set; } = 100;
    public int MaxAttachmentFileMbCap { get; set; } = 500;
    public string BrandLogoMode { get; set; } = "standard";
    public bool HasCustomLogo { get; set; }
    public string? LogoDataUrl { get; set; }
    public string AttachmentsHostPath { get; set; } = string.Empty;
    public string AttachmentsContainerPath { get; set; } = "/data/attachments";
    public string? AttachmentsLegacyHostPath { get; set; }
    public bool AttachmentsLegacyActive { get; set; }
    public string BrigadeMorningWindowStart { get; set; } = "04:00";
    public string BrigadeMorningWindowEnd { get; set; } = "07:00";
    public string BrigadeEveningWindowStart { get; set; } = "15:00";
    public string BrigadeEveningWindowEnd { get; set; } = "18:00";
    public int RequestIgnoreCheckMinutes { get; set; } = 120;
    public int RequestIgnoreCheckIntervalMinutes { get; set; } = 5;
}

public sealed class UpdateSettingsRequest
{
    public string? TimeZoneId { get; set; }
    public string? Theme { get; set; }
    public string? CurrencyCode { get; set; }
    public bool? HideArchivedByDefault { get; set; }
    public bool? DispatcherCanHardDelete { get; set; }
    public bool? WarehouseEnabled { get; set; }
    public int? AuditRetentionDays { get; set; }
    public int? DocumentationTrashRetentionDays { get; set; }
    public int? ListPageSize { get; set; }
    public int? MaxAttachmentFileMb { get; set; }
    public string? BrandLogoMode { get; set; }
    public string? BrigadeMorningWindowStart { get; set; }
    public string? BrigadeMorningWindowEnd { get; set; }
    public string? BrigadeEveningWindowStart { get; set; }
    public string? BrigadeEveningWindowEnd { get; set; }
    public int? RequestIgnoreCheckMinutes { get; set; }
    public int? RequestIgnoreCheckIntervalMinutes { get; set; }
}

public sealed class SmtpSettingsResponse
{
    public string Host { get; set; } = string.Empty;
    public int Port { get; set; } = 465;
    public bool UseSsl { get; set; } = true;
    public string User { get; set; } = string.Empty;
    public string From { get; set; } = string.Empty;
    public bool PasswordSet { get; set; }
}

public sealed class UpdateSmtpSettingsRequest
{
    public string? Host { get; set; }
    public int? Port { get; set; }
    public bool? UseSsl { get; set; }
    public string? User { get; set; }
    public string? From { get; set; }
    public string? Password { get; set; }
}

public sealed class UploadOrganizationLogoRequest
{
    public string ContentType { get; set; } = string.Empty;
    public string DataBase64 { get; set; } = string.Empty;
}

public sealed class OrganizationProfileResponse
{
    public bool HasLogo { get; set; }
    public string? LogoDataUrl { get; set; }
}

public sealed class UpdateTimeZoneRequest
{
    public string TimeZoneId { get; set; } = string.Empty;
}

public sealed class BackupStatus
{
    public bool IsConfigured { get; set; }
    public string? LastRunUtc { get; set; }
    public string? LastStatus { get; set; }
    public string? LastMessage { get; set; }
    public long? LastBackupSizeBytes { get; set; }
    public bool ResticEnabled { get; set; }
    public bool BackupOkToday { get; set; }
    public bool IsRunning { get; set; }
    public int ProgressPercent { get; set; }
    public int IntervalSeconds { get; set; }
    public string? DailyAt { get; set; }
    public string? TimeZoneId { get; set; }
    public int DailyRetentionDays { get; set; }
    public int WeeklyRetentionWeeks { get; set; }
}

public sealed class BackupFileInfo
{
    public string RelativePath { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public string Folder { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public string CreatedUtc { get; set; } = string.Empty;
}

public sealed class DiskVolume
{
    public string Name { get; set; } = string.Empty;
    public string Mount { get; set; } = string.Empty;
    public long TotalBytes { get; set; }
    public long UsedBytes { get; set; }
    public long FreeBytes { get; set; }
    public int UsedPercent { get; set; }
}

public sealed class ComposeServiceStatus
{
    public string Name { get; set; } = string.Empty;
    public string State { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string? Health { get; set; }
}

public sealed class SystemHealthDetails
{
    public bool DatabaseHealthy { get; set; }
    public bool DatabaseSchemaUpToDate { get; set; }
    public int PendingMigrationCount { get; set; }
    public List<string> PendingMigrations { get; set; } = [];
    public string? LastAppliedMigration { get; set; }
    public bool BackupOkToday { get; set; }
    public string? BackupLastStatus { get; set; }
    public string? BackupLastRunUtc { get; set; }
    public List<DiskVolume> Disks { get; set; } = [];
    public List<ComposeServiceStatus> Containers { get; set; } = [];
}

public sealed class SystemStatusResponse
{
    public string ApplicationVersion { get; set; } = string.Empty;
    public bool DatabaseHealthy { get; set; }
    public bool DatabaseSchemaUpToDate { get; set; }
    public int PendingMigrationCount { get; set; }
    public string? LastAppliedMigration { get; set; }
    public string ServerTimeUtc { get; set; } = string.Empty;
    public string AppTimeZoneId { get; set; } = string.Empty;
    public string ServerLocalTime { get; set; } = string.Empty;
    public int AuditLogEntryCount { get; set; }
    public string MachineName { get; set; } = string.Empty;
    public string PublicHostname { get; set; } = string.Empty;
    public List<string> AdvertiseAddresses { get; set; } = [];
    public List<string> InterfaceAddresses { get; set; } = [];
    public BackupStatus Backup { get; set; } = new();
    public List<BackupFileInfo> AvailableBackups { get; set; } = [];
    public SystemHealthDetails Health { get; set; } = new();
}

public sealed class ManualBackupResponse
{
    public bool Success { get; set; }
    public string? ErrorCode { get; set; }
    public string? Message { get; set; }
}

public sealed class SystemAdminAlerts
{
    public bool HasBackupAlert { get; set; }
    public bool HasBackupFailedAlert { get; set; }
    public bool HasBackupStaleAlert { get; set; }
    public bool HasSchemaAlert { get; set; }
    public bool HasDiskAlert { get; set; }
    public bool HasDatabaseAlert { get; set; }
    public bool HasAnyAlert { get; set; }
}

public sealed class HostPowerResponse
{
    public bool Started { get; set; }
    public string? ErrorCode { get; set; }
    public string? Message { get; set; }
}

public sealed class SupportContactResponse
{
    public bool Sent { get; set; }
    public bool WebhookConfigured { get; set; }
    public string ReportText { get; set; } = string.Empty;
    public string? ErrorCode { get; set; }
    public string? Message { get; set; }
}

public sealed class ResetSessionsResponse
{
    public bool Success { get; set; }
    public int UsersAffected { get; set; }
    public string? Message { get; set; }
}

public sealed class SummaryResponse
{
    public string Period { get; set; } = "today";
    public DateOnly PeriodStart { get; set; }
    public DateOnly PeriodEnd { get; set; }
    public Guid UserId { get; set; }
    public string UserDisplayName { get; set; } = string.Empty;
    public List<SummaryUserOption>? AvailableUsers { get; set; }
    public int OutgoingCount { get; set; }
    public int IncomingCount { get; set; }
    public int TotalCount { get; set; }
    public int CompletedOutgoingCount { get; set; }
    public int CompletedIncomingCount { get; set; }
    public int CompletedTotalCount { get; set; }
    public decimal CompletionRatePercent { get; set; }
    public decimal OutgoingSharePercent { get; set; }
    public decimal IncomingSharePercent { get; set; }
    public decimal? AverageReactionHours { get; set; }
    public int OpenOutgoingCount { get; set; }
    public int OpenIncomingCount { get; set; }
    public int OverdueOutgoingCount { get; set; }
    public int OverdueIncomingCount { get; set; }
    public int WaitingAcceptIncomingCount { get; set; }
    public int UnacknowledgedIncomingCount { get; set; }
    public int ReturnedOutgoingCount { get; set; }
    public int UrgentPeriodCount { get; set; }
    public int OpenUrgentCount { get; set; }
    public int ComplaintsPeriodCount { get; set; }
    public decimal? AverageCompletionHours { get; set; }
    public SummaryStatusBreakdown OutgoingStatusBreakdown { get; set; } = new();
    public SummaryStatusBreakdown IncomingStatusBreakdown { get; set; } = new();
    public SummaryKindBreakdown KindBreakdown { get; set; } = new();
    public SummaryPeriodComparison PeriodComparison { get; set; } = new();
    public List<SummaryDailyTrendItem> DailyTrend { get; set; } = [];
}

public sealed class SummaryUserOption
{
    public Guid Id { get; set; }
    public string UserName { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
}

public sealed class SummaryStatusBreakdown
{
    public int SubmittedCount { get; set; }
    public int InProgressCount { get; set; }
    public int ReturnedCount { get; set; }
    public int RejectedCount { get; set; }
    public int CompletedCount { get; set; }
    public int CancelledCount { get; set; }
}

public sealed class SummaryKindBreakdown
{
    public int OtherCount { get; set; }
    public int EquipmentCount { get; set; }
    public int SpecTechCount { get; set; }
}

public sealed class SummaryPeriodComparison
{
    public DateOnly PreviousPeriodStart { get; set; }
    public DateOnly PreviousPeriodEnd { get; set; }
    public int PreviousOutgoingCount { get; set; }
    public int PreviousIncomingCount { get; set; }
    public int PreviousTotalCount { get; set; }
    public int PreviousCompletedTotalCount { get; set; }
    public decimal PreviousCompletionRatePercent { get; set; }
}

public sealed class SummaryDailyTrendItem
{
    public DateOnly Date { get; set; }
    public string Label { get; set; } = string.Empty;
    public int SubmittedCount { get; set; }
    public int CompletedCount { get; set; }
}

public enum VehicleTripStatus
{
    Reserved = 1,
    Active = 2,
    Returned = 3,
    Cancelled = 4
}

public sealed class ParkingLotItem
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Address { get; set; }
    public bool IsActive { get; set; }
}

public sealed class TransportVehicleItem
{
    public Guid Id { get; set; }
    public string PlateNumber { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? VehicleType { get; set; }
    public string? Vin { get; set; }
    public bool IsInRepair { get; set; }
    public Guid? CurrentParkingId { get; set; }
    public string? CurrentParkingName { get; set; }
    public bool IsActive { get; set; }
    public string Availability { get; set; } = "free";
    public Guid? ActiveTripId { get; set; }
    public string? ActiveBorrowerName { get; set; }
    public DateTimeOffset? ActivePlannedEndAt { get; set; }
    public bool IsOverdue { get; set; }
}

public sealed class VehicleFuelRefuelItem
{
    public Guid Id { get; set; }
    public Guid VehicleId { get; set; }
    public DateTimeOffset RefueledAt { get; set; }
    public decimal Liters { get; set; }
    public string FuelType { get; set; } = string.Empty;
    public decimal PricePerLiter { get; set; }
    public decimal Cost { get; set; }
    public string? Note { get; set; }
}

public sealed class VehicleRepairItem
{
    public Guid Id { get; set; }
    public Guid VehicleId { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset? EndedAt { get; set; }
    public decimal? DurationHours { get; set; }
    public bool IsOpen { get; set; }
    public string? Note { get; set; }
}

public sealed class VehicleDetailResponse
{
    public TransportVehicleItem Vehicle { get; set; } = new();
    public List<VehicleFuelRefuelItem> Refuels { get; set; } = [];
    public List<VehicleTripItem> Trips { get; set; } = [];
    public List<VehicleRepairItem> Repairs { get; set; } = [];
    public decimal TotalLiters { get; set; }
    public decimal TotalCost { get; set; }
}

public sealed class SaveVehicleFuelRefuelRequest
{
    public DateTimeOffset? RefueledAt { get; set; }
    public decimal Liters { get; set; }
    public string FuelType { get; set; } = string.Empty;
    public decimal PricePerLiter { get; set; }
    public string? Note { get; set; }
}

public sealed class VehicleTripItem
{
    public Guid Id { get; set; }
    public Guid VehicleId { get; set; }
    public string PlateNumber { get; set; } = string.Empty;
    public string VehicleName { get; set; } = string.Empty;
    public Guid BorrowerUserId { get; set; }
    public string BorrowerName { get; set; } = string.Empty;
    public VehicleTripStatus Status { get; set; }
    public string StatusLabel { get; set; } = string.Empty;
    public DateTimeOffset PlannedStartAt { get; set; }
    public DateTimeOffset PlannedEndAt { get; set; }
    public DateTimeOffset? ActualStartAt { get; set; }
    public DateTimeOffset? ActualEndAt { get; set; }
    public decimal? UsedHours { get; set; }
    public int? LateMinutes { get; set; }
    public string? Purpose { get; set; }
    public int? OdometerStart { get; set; }
    public int? OdometerEnd { get; set; }
    public decimal? FuelStart { get; set; }
    public decimal? FuelEnd { get; set; }
    public Guid? ReturnParkingId { get; set; }
    public string? ReturnParkingName { get; set; }
    public string? Note { get; set; }
    public bool IsOverdue { get; set; }
}

public sealed class TransportBorrowerOption
{
    public Guid Id { get; set; }
    public string UserName { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
}

public sealed class TransportBoardResponse
{
    public List<TransportVehicleItem> Free { get; set; } = [];
    public List<TransportVehicleItem> Busy { get; set; } = [];
    public List<ParkingLotItem> Parkings { get; set; } = [];
    public List<VehicleTripItem> RecentReturns { get; set; } = [];
    public List<TransportBorrowerOption> Borrowers { get; set; } = [];
}

public sealed class SaveParkingLotRequest
{
    public string Name { get; set; } = string.Empty;
    public string? Address { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class SaveVehicleRequest
{
    public string PlateNumber { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? VehicleType { get; set; }
    public string? Vin { get; set; }
    public bool IsInRepair { get; set; }
    public Guid? CurrentParkingId { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class CreateVehicleTripRequest
{
    public Guid VehicleId { get; set; }
    public Guid BorrowerUserId { get; set; }
    public DateTimeOffset? PlannedStartAt { get; set; }
    public DateTimeOffset PlannedEndAt { get; set; }
    public string? Purpose { get; set; }
    public int? OdometerStart { get; set; }
    public decimal? FuelStart { get; set; }
    public string? Note { get; set; }
}

public sealed class StartVehicleTripRequest
{
    public int? OdometerStart { get; set; }
    public decimal? FuelStart { get; set; }
}

public sealed class ReturnVehicleTripRequest
{
    public Guid? ReturnParkingId { get; set; }
    public int? OdometerEnd { get; set; }
    public decimal? FuelEnd { get; set; }
    public string? Note { get; set; }
}

public sealed class PbiotSettingsResponse
{
    public string UserName { get; set; } = "test";
    public bool PasswordSet { get; set; }
    public int QuestionCount { get; set; }
    public int DurationMinutes { get; set; }
    public int MaxErrors { get; set; }
}

public sealed class UpdatePbiotMaxErrorsRequest
{
    public int? MaxErrors { get; set; }
}

public sealed class UpdatePbiotDurationRequest
{
    public int? DurationMinutes { get; set; }
}

public sealed class PbiotQuestionImportRequest
{
    public string FileBase64 { get; set; } = string.Empty;
    public bool IsJson { get; set; }
    public int? QuestionColumn { get; set; }
    public int? IdColumn { get; set; }
    public int? CorrectColumn { get; set; }
    public List<int?> OptionColumns { get; set; } = [];
}

public sealed class PbiotQuestionImportCommitResponse
{
    public int QuestionCount { get; set; }
}

public sealed class UpdatePbiotPasswordRequest
{
    public string? Password { get; set; }
    public string? ConfirmPassword { get; set; }
}

public sealed class PbiotQuizResponse
{
    public string Title { get; set; } = string.Empty;
    public Guid AttemptId { get; set; }
    public DateTimeOffset StartedAtUtc { get; set; }
    public int RemainingSeconds { get; set; }
    public List<PbiotQuestionResponse> Questions { get; set; } = [];
}

public sealed class PbiotQuestionResponse
{
    public string Id { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;
    public bool IsText { get; set; }
    public bool IsMultiple { get; set; }
    public List<PbiotOptionResponse> Options { get; set; } = [];
}

public sealed class PbiotOptionResponse
{
    public string Id { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;
}

public sealed class PbiotCancelRequest
{
    public Guid AttemptId { get; set; }
}

public sealed class ExecutorAccess
{
    public List<ExecutorAccessExecutor> Executors { get; set; } = [];
    public List<ExecutorAccessUser> Users { get; set; } = [];
}

public sealed class ExecutorAccessExecutor
{
    public Guid Id { get; set; }
    public string DisplayName { get; set; } = string.Empty;
}

public sealed class ExecutorAccessUser
{
    public Guid UserId { get; set; }
    public string DisplayName { get; set; } = string.Empty;
    public string Role { get; set; } = string.Empty;
    public string? BrigadeWorkshop { get; set; }
    public bool IsActive { get; set; }
    public bool Restricted { get; set; }
    public List<Guid> ExecutorIds { get; set; } = [];
}

public sealed class UpdateExecutorAccessRequest
{
    public List<UpdateExecutorAccessRow> Users { get; set; } = [];
}

public sealed class UpdateExecutorAccessRow
{
    public Guid UserId { get; set; }
    public List<Guid> ExecutorIds { get; set; } = [];
}

public sealed class PbiotJournalDeleteRequest
{
    public Guid Id { get; set; }
    public string? Password { get; set; }
}

public sealed class PbiotSubmitRequest
{
    public Guid AttemptId { get; set; }
    public Dictionary<string, string> Answers { get; set; } = new(StringComparer.Ordinal);
}

public sealed class PbiotResultResponse
{
    public Guid Id { get; set; }
    public bool Cancelled { get; set; }
    public DateTimeOffset StartedAtUtc { get; set; }
    public DateTimeOffset FinishedAtUtc { get; set; }
    public int CorrectCount { get; set; }
    public int QuestionCount { get; set; }
    public bool Passed { get; set; }
    public int MaxErrors { get; set; }
    public string FullName { get; set; } = string.Empty;
    public DateOnly BirthDate { get; set; }
    public string Position { get; set; } = string.Empty;
    public List<PbiotTextAnswerResponse> TextAnswers { get; set; } = [];
}

public sealed class PbiotTextAnswerResponse
{
    public int Number { get; set; }
    public string Question { get; set; } = string.Empty;
    public string Answer { get; set; } = string.Empty;
}

public sealed class PbiotJournalRequest
{
    public string? Password { get; set; }
}

public sealed class PbiotJournalResponse
{
    public List<PbiotResultResponse> Items { get; set; } = [];
    public string ExcelBase64 { get; set; } = string.Empty;
}

public sealed class PbiotStartRequest
{
    public string? FullName { get; set; }
    public DateOnly? BirthDate { get; set; }
    public string? Position { get; set; }
}

public sealed class PbiotExamInfoResponse
{
    public List<string> Positions { get; set; } = [];
    public int DurationMinutes { get; set; }
    public int MaxErrors { get; set; }
    public Guid? ActiveAttemptId { get; set; }
    public string? ActiveCandidateName { get; set; }
}

public sealed class PbiotStartResponse
{
    public Guid AttemptId { get; set; }
    public DateTimeOffset StartedAtUtc { get; set; }
    public int QuestionCount { get; set; }
}
