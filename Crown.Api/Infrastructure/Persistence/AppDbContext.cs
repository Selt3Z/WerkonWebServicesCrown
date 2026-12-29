using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Crown.Domain.Entities;
using Crown.Infrastructure.Identity;

namespace Crown.Infrastructure.Persistence;

public sealed class AppDbContext : IdentityDbContext<ApplicationUser, IdentityRole<Guid>, Guid>
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
    }

    public DbSet<AppSetting> AppSettings => Set<AppSetting>();
    public DbSet<AuditLogEntry> AuditLogEntries => Set<AuditLogEntry>();
    public DbSet<CatalogPart> CatalogParts => Set<CatalogPart>();
    public DbSet<WarehousePart> WarehouseParts => Set<WarehousePart>();
    public DbSet<WarehouseStockMovement> WarehouseStockMovements => Set<WarehouseStockMovement>();
    public DbSet<ServiceRequest> ServiceRequests => Set<ServiceRequest>();
    public DbSet<RequestAttachment> RequestAttachments => Set<RequestAttachment>();
    public DbSet<FeedbackReport> FeedbackReports => Set<FeedbackReport>();
    public DbSet<FeedbackAttachment> FeedbackAttachments => Set<FeedbackAttachment>();
    public DbSet<FeedbackMessage> FeedbackMessages => Set<FeedbackMessage>();
    public DbSet<FeedbackViewer> FeedbackViewers => Set<FeedbackViewer>();
    public DbSet<ParkingLot> ParkingLots => Set<ParkingLot>();
    public DbSet<Vehicle> Vehicles => Set<Vehicle>();
    public DbSet<VehicleTrip> VehicleTrips => Set<VehicleTrip>();
    public DbSet<VehicleFuelRefuel> VehicleFuelRefuels => Set<VehicleFuelRefuel>();
    public DbSet<VehicleRepair> VehicleRepairs => Set<VehicleRepair>();
    public DbSet<DocumentationLibrary> DocumentationLibraries => Set<DocumentationLibrary>();
    public DbSet<DocumentationLibraryMember> DocumentationLibraryMembers => Set<DocumentationLibraryMember>();
    public DbSet<DocumentationFolder> DocumentationFolders => Set<DocumentationFolder>();
    public DbSet<DocumentationFile> DocumentationFiles => Set<DocumentationFile>();
    public DbSet<EquipmentAsset> EquipmentAssets => Set<EquipmentAsset>();
    public DbSet<EquipmentMovement> EquipmentMovements => Set<EquipmentMovement>();
    public DbSet<SpecialVehicleUnit> SpecialVehicleUnits => Set<SpecialVehicleUnit>();
    public DbSet<BrigadeStoppage> BrigadeStoppages => Set<BrigadeStoppage>();
    public DbSet<StoppageRemark> StoppageRemarks => Set<StoppageRemark>();
    public DbSet<StoppageActItem> StoppageActItems => Set<StoppageActItem>();
    public DbSet<StoppageWorkItem> StoppageWorkItems => Set<StoppageWorkItem>();
    public DbSet<PersonnelPerson> PersonnelPeople => Set<PersonnelPerson>();
    public DbSet<TimesheetMark> TimesheetMarks => Set<TimesheetMark>();
    public DbSet<TimesheetMarkChange> TimesheetMarkChanges => Set<TimesheetMarkChange>();
    public DbSet<BrigadeInspection> BrigadeInspections => Set<BrigadeInspection>();
    public DbSet<BrigadeInspectionRemark> BrigadeInspectionRemarks => Set<BrigadeInspectionRemark>();
    public DbSet<SupervisorVisit> SupervisorVisits => Set<SupervisorVisit>();
    public DbSet<SupervisorViolation> SupervisorViolations => Set<SupervisorViolation>();
    public DbSet<UserExecutorAccess> UserExecutorAccess => Set<UserExecutorAccess>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<ServiceRequest>(entity =>
        {
            entity.Property(x => x.Id).ValueGeneratedOnAdd();
            entity.Property(x => x.Phone).HasMaxLength(40).IsRequired();
            entity.Property(x => x.InitiatorName).HasMaxLength(200).IsRequired();
            entity.Property(x => x.ExecutorName).HasMaxLength(200).IsRequired();
            entity.Property(x => x.TransportType).HasMaxLength(100);
            entity.Property(x => x.Body).HasColumnType("text").IsRequired();
            entity.Property(x => x.ExecutorComment).HasColumnType("text");
            entity.Property(x => x.ComplaintText).HasColumnType("text");
            entity.Property(x => x.ComplaintByName).HasMaxLength(200);
            entity.Property(x => x.SpecOperation).HasMaxLength(200);
            entity.Property(x => x.LastEditReason).HasMaxLength(2000);
            entity.Property(x => x.Status).HasConversion<int>();
            entity.Property(x => x.Kind).HasConversion<int>();
            entity.Property(x => x.Xmin)
                .HasColumnName("xmin")
                .HasColumnType("xid")
                .ValueGeneratedOnAddOrUpdate()
                .IsConcurrencyToken();
            entity.HasIndex(x => x.Status);
            entity.HasIndex(x => x.Kind);
            entity.HasIndex(x => x.IsUrgent);
            entity.HasIndex(x => x.SubmittedAt);
            entity.HasIndex(x => x.IsArchived);
            entity.HasIndex(x => x.IgnoreAckMailSentAt);
            entity.HasIndex(x => x.IgnoreWorkMailSentAt);
            entity.HasQueryFilter(x => !x.IsArchived);
            entity.HasIndex(x => x.InitiatorUserId);
            entity.HasIndex(x => x.ExecutorUserId);
            entity.HasIndex(x => x.EquipmentAssetId);
            entity.HasIndex(x => x.SpecialVehicleUnitId);
            // SetNull: заявка остаётся, имя — снимок текстом.
            entity.HasOne<ApplicationUser>()
                .WithMany()
                .HasForeignKey(x => x.InitiatorUserId)
                .OnDelete(DeleteBehavior.SetNull);
            entity.HasOne<ApplicationUser>()
                .WithMany()
                .HasForeignKey(x => x.ExecutorUserId)
                .OnDelete(DeleteBehavior.SetNull);
            entity.HasOne<EquipmentAsset>()
                .WithMany()
                .HasForeignKey(x => x.EquipmentAssetId)
                .OnDelete(DeleteBehavior.SetNull);
            entity.HasOne<SpecialVehicleUnit>()
                .WithMany()
                .HasForeignKey(x => x.SpecialVehicleUnitId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<RequestAttachment>(entity =>
        {
            entity.Property(x => x.FileName).HasMaxLength(260).IsRequired();
            entity.Property(x => x.ContentType).HasMaxLength(120);
            entity.Property(x => x.StoragePath).HasMaxLength(500).IsRequired();
            entity.HasIndex(x => x.ServiceRequestId);
            entity.HasOne(x => x.ServiceRequest)
                .WithMany(x => x.Attachments)
                .HasForeignKey(x => x.ServiceRequestId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<FeedbackReport>(entity =>
        {
            entity.Property(x => x.DisplayName).HasMaxLength(200).IsRequired();
            entity.Property(x => x.SectionKey).HasMaxLength(64);
            entity.Property(x => x.SectionLabel).HasMaxLength(120);
            entity.Property(x => x.Body).HasColumnType("text").IsRequired();
            entity.HasIndex(x => x.CreatedAt);
            entity.HasIndex(x => x.LastActivityAt);
            entity.HasIndex(x => x.UserId);
            entity.HasIndex(x => x.AwaitingStaff);
        });

        modelBuilder.Entity<FeedbackAttachment>(entity =>
        {
            entity.Property(x => x.FileName).HasMaxLength(260).IsRequired();
            entity.Property(x => x.ContentType).HasMaxLength(120);
            entity.Property(x => x.StoragePath).HasMaxLength(500).IsRequired();
            entity.HasIndex(x => x.FeedbackReportId);
            entity.HasOne(x => x.FeedbackReport)
                .WithMany(x => x.Attachments)
                .HasForeignKey(x => x.FeedbackReportId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<FeedbackMessage>(entity =>
        {
            entity.Property(x => x.AuthorDisplayName).HasMaxLength(200).IsRequired();
            entity.Property(x => x.Body).HasColumnType("text").IsRequired();
            entity.HasIndex(x => x.FeedbackReportId);
            entity.HasIndex(x => x.CreatedAt);
            entity.HasOne(x => x.FeedbackReport)
                .WithMany(x => x.Messages)
                .HasForeignKey(x => x.FeedbackReportId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<FeedbackViewer>(entity =>
        {
            entity.Property(x => x.DisplayName).HasMaxLength(200).IsRequired();
            entity.HasIndex(x => new { x.FeedbackReportId, x.UserId }).IsUnique();
            entity.HasIndex(x => x.UserId);
            entity.HasOne(x => x.FeedbackReport)
                .WithMany(x => x.Viewers)
                .HasForeignKey(x => x.FeedbackReportId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AppSetting>(entity =>
        {
            entity.HasKey(x => x.Key);
            entity.Property(x => x.Key).HasMaxLength(128);
            entity.Property(x => x.Value).HasColumnType("text");
        });

        modelBuilder.Entity<AuditLogEntry>(entity =>
        {
            entity.HasIndex(x => x.OccurredAtUtc);
            // IX_AuditLogEntries_UserId — в миграции 20261119160000_PerfSearchIndexes (без правки snapshot).
            entity.Property(x => x.UserDisplayName).HasMaxLength(200);
            entity.Property(x => x.Action).HasMaxLength(32);
            entity.Property(x => x.EntityType).HasMaxLength(64);
            entity.Property(x => x.Summary).HasMaxLength(500);
            entity.Property(x => x.EntityUrl).HasMaxLength(256);
        });

        modelBuilder.Entity<CatalogPart>(entity =>
        {
            entity.HasIndex(x => x.Name);
            entity.HasIndex(x => x.Code);
            entity.HasIndex(x => x.Category);
            entity.HasIndex(x => x.OwnerUserId);
            entity.Property(x => x.Name).HasMaxLength(200);
            entity.Property(x => x.Code).HasMaxLength(50);
            entity.Property(x => x.Category).HasMaxLength(100);
            entity.Property(x => x.DefaultUnit).HasMaxLength(20);
            entity.Property(x => x.Description).HasMaxLength(1000);
            entity.Property(x => x.DefaultUnitPrice).HasPrecision(18, 2);
            entity.HasOne<ApplicationUser>()
                .WithMany()
                .HasForeignKey(x => x.OwnerUserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<WarehousePart>(entity =>
        {
            entity.HasIndex(x => x.Name);
            entity.HasIndex(x => x.Code);
            entity.HasIndex(x => x.Barcode);
            entity.HasIndex(x => x.Category);
            entity.HasIndex(x => x.IsArchived);
            entity.HasQueryFilter(x => !x.IsArchived);
            entity.Property(x => x.Name).HasMaxLength(200);
            entity.Property(x => x.Code).HasMaxLength(50);
            entity.Property(x => x.Barcode).HasMaxLength(100);
            entity.Property(x => x.Category).HasMaxLength(100);
            entity.Property(x => x.DefaultUnit).HasMaxLength(20);
            entity.Property(x => x.Description).HasMaxLength(1000);
            entity.Property(x => x.QuantityOnHand).HasPrecision(18, 1);
            entity.Property(x => x.MinQuantityOnHand).HasPrecision(18, 1).HasDefaultValue(1m);
            entity.Property(x => x.DefaultUnitPrice).HasPrecision(18, 2);
        });

        modelBuilder.Entity<WarehouseStockMovement>(entity =>
        {
            entity.ToTable("WarehouseStockMovements");
            entity.HasIndex(x => x.WarehousePartId);
            entity.HasIndex(x => x.OccurredAtUtc);
            entity.HasIndex(x => x.ServiceRequestId);
            entity.Property(x => x.QuantityDelta).HasPrecision(18, 1);
            entity.Property(x => x.QuantityAfter).HasPrecision(18, 1);
            entity.Property(x => x.Kind).HasConversion<int>();
            entity.Property(x => x.Reason).HasMaxLength(500);
            entity.Property(x => x.UserDisplayName).HasMaxLength(200);

            entity.HasOne(x => x.WarehousePart)
                .WithMany(x => x.StockMovements)
                .HasForeignKey(x => x.WarehousePartId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ApplicationUser>(entity =>
        {
            entity.Property(x => x.DisplayName).HasMaxLength(200);
            entity.Property(x => x.CanBeExecutor).HasDefaultValue(true);
            entity.Property(x => x.CanCreateTransportRequests).HasDefaultValue(false);
            entity.Property(x => x.CanManageEquipment).HasDefaultValue(false);
            entity.Property(x => x.CanViewTransport).HasDefaultValue(false);
            entity.Property(x => x.CanViewSpecialVehicles).HasDefaultValue(false);
            entity.Property(x => x.CanViewWarehouse).HasDefaultValue(false);
            entity.Property(x => x.CanViewSummary).HasDefaultValue(false);
            entity.Property(x => x.CanViewAllRequests).HasDefaultValue(false);
            entity.Property(x => x.CanManageAllPersonnel).HasDefaultValue(false);
            entity.Property(x => x.CanFillTimesheet).HasDefaultValue(false);
            entity.Property(x => x.CanManageTimesheets).HasDefaultValue(false);
            entity.Property(x => x.CanViewBrigadeRating).HasDefaultValue(false);
            entity.Property(x => x.CanOperateBrigadeRating).HasDefaultValue(false);
            entity.Property(x => x.DocumentationEnabled).HasDefaultValue(true);
            entity.Property(x => x.DocumentationTitle).HasMaxLength(200);
            entity.Property(x => x.BrigadeNumber).HasMaxLength(50);
            entity.Property(x => x.BrigadeWorkshop).HasMaxLength(100);
            entity.HasIndex(x => x.IgnoreNotifyUserId);
            // SetNull: подразделение остаётся, ссылка на получателя снимается.
            entity.HasOne<ApplicationUser>()
                .WithMany()
                .HasForeignKey(x => x.IgnoreNotifyUserId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<DocumentationLibrary>(entity =>
        {
            entity.Property(x => x.Name).HasMaxLength(200).IsRequired();
            entity.Property(x => x.InboxFolderKey).HasMaxLength(100);
            entity.HasIndex(x => x.SortOrder);
            entity.HasIndex(x => x.IsActive);
            entity.HasIndex(x => x.InboxFolderKey);
        });

        modelBuilder.Entity<DocumentationLibraryMember>(entity =>
        {
            entity.HasIndex(x => new { x.LibraryId, x.UserId }).IsUnique();
            entity.HasIndex(x => x.UserId);
            entity.HasOne(x => x.Library)
                .WithMany(x => x.Members)
                .HasForeignKey(x => x.LibraryId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<ApplicationUser>()
                .WithMany()
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<DocumentationFolder>(entity =>
        {
            entity.Property(x => x.Name).HasMaxLength(200).IsRequired();
            entity.HasIndex(x => x.LibraryId);
            entity.HasIndex(x => x.OwnerUserId);
            entity.HasIndex(x => x.DeletedAt);
            // Уникальность имени среди живых папок внутри каталога.
            entity.HasIndex(x => new { x.LibraryId, x.ParentFolderId, x.Name })
                .IsUnique()
                .HasFilter("\"DeletedAt\" IS NULL AND \"LibraryId\" IS NOT NULL");
            entity.HasOne(x => x.ParentFolder)
                .WithMany(x => x.Children)
                .HasForeignKey(x => x.ParentFolderId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<DocumentationLibrary>()
                .WithMany()
                .HasForeignKey(x => x.LibraryId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<ApplicationUser>()
                .WithMany()
                .HasForeignKey(x => x.OwnerUserId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<DocumentationFile>(entity =>
        {
            entity.Property(x => x.FileName).HasMaxLength(260).IsRequired();
            entity.Property(x => x.ContentType).HasMaxLength(120);
            entity.Property(x => x.StoragePath).HasMaxLength(500).IsRequired();
            entity.Property(x => x.InboxSourceKey).HasMaxLength(1000);
            entity.HasIndex(x => x.LibraryId);
            entity.HasIndex(x => x.OwnerUserId);
            entity.HasIndex(x => x.FolderId);
            entity.HasIndex(x => x.DeletedAt);
            // Идемпотентность inbox: один живой файл на ключ источника в каталоге.
            entity.HasIndex(x => new { x.LibraryId, x.InboxSourceKey })
                .IsUnique()
                .HasFilter("\"InboxSourceKey\" IS NOT NULL AND \"DeletedAt\" IS NULL AND \"LibraryId\" IS NOT NULL");
            entity.HasOne(x => x.Folder)
                .WithMany(x => x.Files)
                .HasForeignKey(x => x.FolderId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<DocumentationLibrary>()
                .WithMany()
                .HasForeignKey(x => x.LibraryId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<ApplicationUser>()
                .WithMany()
                .HasForeignKey(x => x.OwnerUserId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<ParkingLot>(entity =>
        {
            entity.Property(x => x.Name).HasMaxLength(200).IsRequired();
            entity.Property(x => x.Address).HasMaxLength(400);
            entity.HasIndex(x => x.Name);
            entity.HasIndex(x => x.IsActive);
        });

        modelBuilder.Entity<Vehicle>(entity =>
        {
            entity.Property(x => x.PlateNumber).HasMaxLength(32).IsRequired();
            entity.Property(x => x.Name).HasMaxLength(200).IsRequired();
            entity.Property(x => x.VehicleType).HasMaxLength(100);
            entity.Property(x => x.Vin).HasMaxLength(32);
            entity.HasIndex(x => x.PlateNumber).IsUnique();
            entity.HasIndex(x => x.IsActive);
            entity.HasIndex(x => x.IsInRepair);
            entity.HasOne(x => x.CurrentParking)
                .WithMany()
                .HasForeignKey(x => x.CurrentParkingId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<VehicleTrip>(entity =>
        {
            entity.Property(x => x.BorrowerName).HasMaxLength(200).IsRequired();
            entity.Property(x => x.Purpose).HasMaxLength(500);
            entity.Property(x => x.Note).HasMaxLength(1000);
            entity.Property(x => x.Status).HasConversion<int>();
            entity.Property(x => x.UsedHours).HasPrecision(10, 2);
            entity.Property(x => x.FuelStart).HasPrecision(8, 1);
            entity.Property(x => x.FuelEnd).HasPrecision(8, 1);
            entity.HasIndex(x => x.VehicleId);
            entity.HasIndex(x => x.BorrowerUserId);
            entity.HasIndex(x => x.Status);
            entity.HasIndex(x => x.PlannedStartAt);
            entity.HasIndex(x => x.PlannedEndAt);
            entity.HasOne(x => x.Vehicle)
                .WithMany()
                .HasForeignKey(x => x.VehicleId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<ApplicationUser>()
                .WithMany()
                .HasForeignKey(x => x.BorrowerUserId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<ParkingLot>()
                .WithMany()
                .HasForeignKey(x => x.ReturnParkingId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<VehicleFuelRefuel>(entity =>
        {
            entity.Property(x => x.FuelType).HasMaxLength(40).IsRequired();
            entity.Property(x => x.Note).HasMaxLength(500);
            entity.Property(x => x.Liters).HasPrecision(10, 2);
            entity.Property(x => x.PricePerLiter).HasPrecision(12, 2);
            entity.Property(x => x.Cost).HasPrecision(12, 2);
            entity.HasIndex(x => x.VehicleId);
            entity.HasIndex(x => x.RefueledAt);
            entity.HasOne(x => x.Vehicle)
                .WithMany()
                .HasForeignKey(x => x.VehicleId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<VehicleRepair>(entity =>
        {
            entity.Property(x => x.Note).HasMaxLength(500);
            entity.HasIndex(x => x.VehicleId);
            entity.HasIndex(x => x.StartedAt);
            entity.HasOne(x => x.Vehicle)
                .WithMany()
                .HasForeignKey(x => x.VehicleId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<EquipmentAsset>(entity =>
        {
            entity.Property(x => x.Name).HasMaxLength(200).IsRequired();
            entity.Property(x => x.InventoryNumber).HasMaxLength(80).IsRequired();
            entity.Property(x => x.Category).HasMaxLength(100);
            entity.Property(x => x.Description).HasMaxLength(1000);
            entity.Property(x => x.CurrentLocationLabel).HasMaxLength(200);
            entity.Property(x => x.OwnerLabel).HasMaxLength(200);
            entity.Property(x => x.Availability).HasConversion<int>();
            entity.HasIndex(x => x.InventoryNumber).IsUnique();
            entity.HasIndex(x => x.IsArchived);
            entity.HasIndex(x => x.Availability);
            entity.HasIndex(x => x.CurrentLocationUserId);
            entity.HasIndex(x => x.OwnerUserId);
            entity.HasQueryFilter(x => !x.IsArchived);
            entity.HasOne<ApplicationUser>()
                .WithMany()
                .HasForeignKey(x => x.CurrentLocationUserId)
                .OnDelete(DeleteBehavior.SetNull);
            entity.HasOne<ApplicationUser>()
                .WithMany()
                .HasForeignKey(x => x.OwnerUserId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<EquipmentMovement>(entity =>
        {
            entity.Property(x => x.FromLocationLabel).HasMaxLength(200);
            entity.Property(x => x.ToLocationLabel).HasMaxLength(200);
            entity.Property(x => x.Note).HasMaxLength(500);
            entity.Property(x => x.ByUserDisplayName).HasMaxLength(200);
            entity.HasIndex(x => x.EquipmentAssetId);
            entity.HasIndex(x => x.OccurredAt);
            entity.HasIndex(x => x.ServiceRequestId);
            entity.HasOne(x => x.EquipmentAsset)
                .WithMany(x => x.Movements)
                .HasForeignKey(x => x.EquipmentAssetId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<SpecialVehicleUnit>(entity =>
        {
            entity.Property(x => x.Name).HasMaxLength(200).IsRequired();
            entity.Property(x => x.PlateOrNote).HasMaxLength(120);
            entity.Property(x => x.Availability).HasConversion<int>();
            entity.HasIndex(x => x.Name);
            entity.HasIndex(x => x.Availability);
            entity.HasIndex(x => x.IsActive);
        });

        modelBuilder.Entity<BrigadeStoppage>(entity =>
        {
            entity.Property(x => x.BrigadeName).HasMaxLength(200).IsRequired();
            entity.Property(x => x.MasterName).HasMaxLength(200).IsRequired();
            entity.Property(x => x.StoppedByName).HasMaxLength(300).IsRequired();
            entity.Property(x => x.WorkDescription).HasMaxLength(500);
            entity.Property(x => x.Notes).HasMaxLength(2000);
            entity.Property(x => x.Hours).HasPrecision(10, 2);
            entity.HasIndex(x => x.ReportDate);
            entity.HasIndex(x => x.BrigadeUserId);
            entity.HasIndex(x => x.WorkItemId);
            entity.HasIndex(x => x.MasterPersonId);
            entity.HasIndex(x => x.StoppedByPersonId);
            entity.HasOne<ApplicationUser>()
                .WithMany()
                .HasForeignKey(x => x.BrigadeUserId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<ApplicationUser>()
                .WithMany()
                .HasForeignKey(x => x.StoppedByUserId)
                .OnDelete(DeleteBehavior.SetNull);
            entity.HasOne<StoppageWorkItem>()
                .WithMany()
                .HasForeignKey(x => x.WorkItemId)
                .OnDelete(DeleteBehavior.SetNull);
            entity.HasOne<PersonnelPerson>()
                .WithMany()
                .HasForeignKey(x => x.MasterPersonId)
                .OnDelete(DeleteBehavior.SetNull);
            entity.HasOne<PersonnelPerson>()
                .WithMany()
                .HasForeignKey(x => x.StoppedByPersonId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<StoppageRemark>(entity =>
        {
            entity.Property(x => x.Text).HasMaxLength(2000).IsRequired();
            entity.Property(x => x.Comment).HasMaxLength(1000).IsRequired();
            entity.HasIndex(x => x.BrigadeStoppageId);
            entity.HasIndex(x => x.IsResolved);
            entity.HasIndex(x => x.ActItemId);
            entity.HasOne(x => x.Stoppage)
                .WithMany(x => x.Remarks)
                .HasForeignKey(x => x.BrigadeStoppageId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<StoppageActItem>()
                .WithMany()
                .HasForeignKey(x => x.ActItemId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<StoppageActItem>(entity =>
        {
            entity.Property(x => x.Text).HasMaxLength(2000).IsRequired();
            entity.HasIndex(x => x.IsActive);
            entity.HasIndex(x => x.SortOrder);
        });

        modelBuilder.Entity<StoppageWorkItem>(entity =>
        {
            entity.Property(x => x.Text).HasMaxLength(2000).IsRequired();
            entity.HasIndex(x => x.IsActive);
            entity.HasIndex(x => x.SortOrder);
        });

        modelBuilder.Entity<PersonnelPerson>(entity =>
        {
            entity.Property(x => x.FullName).HasMaxLength(200).IsRequired();
            entity.Property(x => x.Position).HasMaxLength(200);
            entity.Property(x => x.TabNumber).HasMaxLength(40);
            entity.HasIndex(x => x.OwnerUserId);
            entity.HasIndex(x => x.FullName);
            entity.HasIndex(x => x.IsActive);
            entity.HasOne<ApplicationUser>()
                .WithMany()
                .HasForeignKey(x => x.OwnerUserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<TimesheetMark>(entity =>
        {
            entity.Property(x => x.Code).HasMaxLength(8).IsRequired();
            entity.HasIndex(x => new { x.PersonId, x.WorkDate }).IsUnique();
            entity.HasOne<PersonnelPerson>()
                .WithMany()
                .HasForeignKey(x => x.PersonId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<TimesheetMarkChange>(entity =>
        {
            entity.Property(x => x.OldCode).HasMaxLength(8);
            entity.Property(x => x.NewCode).HasMaxLength(8);
            entity.Property(x => x.Comment).HasMaxLength(500);
            entity.HasIndex(x => new { x.PersonId, x.WorkDate });
            entity.HasOne<PersonnelPerson>()
                .WithMany()
                .HasForeignKey(x => x.PersonId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<BrigadeInspection>(entity =>
        {
            entity.Property(x => x.Kind).HasConversion<int>();
            entity.Property(x => x.Workshop).HasMaxLength(100).IsRequired();
            entity.Property(x => x.BrigadeNumberSnapshot).HasMaxLength(50).IsRequired();
            entity.Property(x => x.MasterName).HasMaxLength(200).IsRequired();
            entity.Property(x => x.Well).HasMaxLength(200);
            entity.Property(x => x.CheckerName).HasMaxLength(200).IsRequired();
            entity.Property(x => x.CheckerPosition).HasMaxLength(200);
            entity.Property(x => x.FixDateManualText).HasMaxLength(200);
            entity.Property(x => x.DepartmentName).HasMaxLength(200);
            entity.Property(x => x.FixResponsibleText).HasMaxLength(500);
            entity.Property(x => x.PrescriptionNumber).HasMaxLength(50);
            entity.Property(x => x.FixReportText).HasMaxLength(2000);
            entity.Property(x => x.FixResponsibleName).HasMaxLength(200);
            entity.Property(x => x.Notes).HasMaxLength(2000);
            // Номер «№» уникален внутри вида проверки.
            entity.HasIndex(x => new { x.Kind, x.SequenceNo }).IsUnique();
            entity.HasIndex(x => x.ReportDate);
            entity.HasIndex(x => x.BrigadeUserId);
            entity.HasIndex(x => x.MasterPersonId);
            entity.HasIndex(x => x.CheckerPersonId);
            entity.HasIndex(x => x.FixResponsiblePersonId);
            entity.HasIndex(x => x.DepartmentUserId);
            entity.HasOne<ApplicationUser>()
                .WithMany()
                .HasForeignKey(x => x.BrigadeUserId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<ApplicationUser>()
                .WithMany()
                .HasForeignKey(x => x.DepartmentUserId)
                .OnDelete(DeleteBehavior.SetNull);
            entity.HasOne<PersonnelPerson>()
                .WithMany()
                .HasForeignKey(x => x.MasterPersonId)
                .OnDelete(DeleteBehavior.SetNull);
            entity.HasOne<PersonnelPerson>()
                .WithMany()
                .HasForeignKey(x => x.CheckerPersonId)
                .OnDelete(DeleteBehavior.SetNull);
            entity.HasOne<PersonnelPerson>()
                .WithMany()
                .HasForeignKey(x => x.FixResponsiblePersonId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<BrigadeInspectionRemark>(entity =>
        {
            // Формулировки ОКН из журнала бывают длиннее обычных пунктов акта.
            entity.Property(x => x.Text).HasMaxLength(4000).IsRequired();
            entity.Property(x => x.Comment).HasMaxLength(1000);
            entity.HasIndex(x => x.InspectionId);
            entity.HasIndex(x => x.IsResolved);
            entity.HasIndex(x => x.ActItemId);
            entity.HasOne(x => x.Inspection)
                .WithMany(x => x.Remarks)
                .HasForeignKey(x => x.InspectionId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<StoppageActItem>()
                .WithMany()
                .HasForeignKey(x => x.ActItemId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<SupervisorVisit>(entity =>
        {
            entity.Property(x => x.BrigadeName).HasMaxLength(200).IsRequired();
            entity.Property(x => x.BrigadeNumberSnapshot).HasMaxLength(50).IsRequired();
            entity.Property(x => x.WellNumber).HasMaxLength(100).IsRequired();
            entity.Property(x => x.OilField).HasMaxLength(200);
            entity.Property(x => x.Workshop).HasMaxLength(200);
            entity.Property(x => x.Enterprise).HasMaxLength(300);
            entity.Property(x => x.Contractor).HasMaxLength(300);
            entity.Property(x => x.RepairCode).HasMaxLength(100);
            entity.Property(x => x.WorkType).HasMaxLength(500);
            entity.Property(x => x.WorkDuringVisit).HasMaxLength(2000);
            entity.Property(x => x.SupervisorName).HasMaxLength(200).IsRequired();
            entity.HasIndex(x => x.VisitDate);
            entity.HasIndex(x => x.BrigadeUserId);
            entity.HasOne<ApplicationUser>()
                .WithMany()
                .HasForeignKey(x => x.BrigadeUserId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<SupervisorViolation>(entity =>
        {
            entity.Property(x => x.ViolationTypeText).HasMaxLength(2000).IsRequired();
            entity.Property(x => x.Description).HasMaxLength(4000);
            entity.Property(x => x.MeasuresTaken).HasMaxLength(500);
            entity.Property(x => x.FixProposal).HasMaxLength(2000);
            entity.Property(x => x.Note).HasMaxLength(2000);
            entity.Property(x => x.StopHours).HasPrecision(10, 2);
            entity.Property(x => x.PenaltyHours).HasPrecision(10, 2);
            entity.HasIndex(x => x.VisitId);
            entity.HasIndex(x => x.ActItemId);
            entity.HasOne(x => x.Visit)
                .WithMany(x => x.Violations)
                .HasForeignKey(x => x.VisitId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<StoppageActItem>()
                .WithMany()
                .HasForeignKey(x => x.ActItemId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        // Доступ к исполнителям: без записей у пользователя — доступны все.
        modelBuilder.Entity<UserExecutorAccess>(entity =>
        {
            entity.HasKey(x => new { x.UserId, x.ExecutorUserId });
            entity.HasIndex(x => x.ExecutorUserId);
            entity.HasOne<ApplicationUser>()
                .WithMany()
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Cascade);
            // ExecutorUserId = Guid.Empty — заглушка «ни одного исполнителя». FK на пользователя её не пускает.
        });
    }
}
