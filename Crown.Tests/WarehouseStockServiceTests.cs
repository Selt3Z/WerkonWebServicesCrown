using Crown.Contracts.Common;
using Crown.Domain.Entities;
using Crown.Infrastructure.Warehouse;

namespace Crown.Tests;

public sealed class WarehouseStockServiceTests
{
    [Fact]
    public async Task Deduct_ReducesStock_AndWritesMovement()
    {
        await using var db = TestDb.Create();
        var part = NewPart(qty: 10);
        db.WarehouseParts.Add(part);
        await db.SaveChangesAsync();

        var svc = new WarehouseStockService(db, SettingsHarness.Create(db));
        var error = await svc.TryDeductAsync(part, 3, CancellationToken.None);

        Assert.Null(error);
        Assert.Equal(7, part.QuantityOnHand);
        await db.SaveChangesAsync();
        Assert.Single(db.WarehouseStockMovements);
    }

    [Fact]
    public async Task Deduct_Insufficient_ReturnsError()
    {
        await using var db = TestDb.Create();
        var part = NewPart(qty: 1);
        db.WarehouseParts.Add(part);
        await db.SaveChangesAsync();

        var svc = new WarehouseStockService(db, SettingsHarness.Create(db));
        var error = await svc.TryDeductAsync(part, 5, CancellationToken.None);

        Assert.Equal(ApiErrorCodes.InsufficientWarehouseStock, error);
        Assert.Equal(1, part.QuantityOnHand);
    }

    [Fact]
    public async Task Adjust_RejectsNegativeResult()
    {
        await using var db = TestDb.Create();
        var part = NewPart(qty: 2);
        var svc = new WarehouseStockService(db, SettingsHarness.Create(db));

        var error = await svc.AdjustQuantityAsync(part, -3, CancellationToken.None);
        Assert.Equal(ApiErrorCodes.InsufficientWarehouseStock, error);
        Assert.Equal(2, part.QuantityOnHand);
    }

    [Fact]
    public async Task Deduct_WhenWarehouseDisabled_ReturnsError()
    {
        await using var db = TestDb.Create();
        var settings = SettingsHarness.Create(db);
        await settings.SetWarehouseEnabledAsync(false);
        var part = NewPart(qty: 10);
        var svc = new WarehouseStockService(db, settings);

        var error = await svc.TryDeductAsync(part, 1, CancellationToken.None);

        Assert.Equal(ApiErrorCodes.WarehouseDisabled, error);
        Assert.Equal(10, part.QuantityOnHand);
    }

    [Fact]
    public async Task Return_RestoresDeductedQuantity()
    {
        await using var db = TestDb.Create();
        var part = NewPart(qty: 4);
        db.WarehouseParts.Add(part);
        await db.SaveChangesAsync();

        var svc = new WarehouseStockService(db, SettingsHarness.Create(db));
        var ok = await svc.TryReturnAsync(true, part.Id, part.Code, part.Name, 2, null, CancellationToken.None);

        Assert.True(ok);
        Assert.Equal(6, part.QuantityOnHand);
    }

    private static WarehousePart NewPart(decimal qty) =>
        new()
        {
            Id = Guid.NewGuid(),
            Name = "Фильтр",
            Code = "F-1",
            QuantityOnHand = qty,
            CreatedAtUtc = DateTime.UtcNow
        };
}
