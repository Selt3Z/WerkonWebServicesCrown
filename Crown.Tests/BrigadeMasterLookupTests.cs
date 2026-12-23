using Crown.Features.BrigadeRating;

namespace Crown.Tests;

public sealed class BrigadeMasterLookupTests
{
    [Fact]
    public void PersonnelMaster_WinsOverEmptySnapshot()
    {
        var name = BrigadeMasterLookup.Resolve(
            [new BrigadeMasterLookup.Person("Эрзиханов Ислам Шарафутдинович", "Мастер", true)],
            ["", "  "]);

        Assert.Equal("Эрзиханов Ислам Шарафутдинович", name);
    }

    [Theory]
    [InlineData("мастер")]
    [InlineData("  МАСТЕР бригады  ")]
    [InlineData("Мастер ПРС")]
    public void MasterPosition_IsRecognized(string position) =>
        Assert.True(BrigadeMasterLookup.IsMasterPosition(position));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Инженер")]
    [InlineData("Помощник мастера")]
    public void NonMasterPosition_IsRejected(string? position) =>
        Assert.False(BrigadeMasterLookup.IsMasterPosition(position));

    [Fact]
    public void PrefersMasterPosition_OverOtherStaff()
    {
        var name = BrigadeMasterLookup.FromPersonnel(
        [
            new BrigadeMasterLookup.Person("Бурильщиков Б.Б.", "Бурильщик", true),
            new BrigadeMasterLookup.Person("Катаев А.А.", "Мастер бригады", true)
        ]);

        Assert.Equal("Катаев А.А.", name);
    }

    [Fact]
    public void EmptyPosition_UsesActiveBrigadeStaff()
    {
        var name = BrigadeMasterLookup.FromPersonnel(
        [
            new BrigadeMasterLookup.Person("Какунов", null, true)
        ]);

        Assert.Equal("Какунов", name);
    }

    [Fact]
    public void InactivePersonnel_FallsBackToSnapshot()
    {
        var name = BrigadeMasterLookup.Resolve(
            [new BrigadeMasterLookup.Person("Скрытый Мастер", "Мастер", false)],
            ["Аюбов Ислам Хамзатович"]);

        Assert.Equal("Аюбов Ислам Хамзатович", name);
    }

    [Fact]
    public void NoPersonnelAndNoSnapshot_ReturnsEmpty()
    {
        Assert.Equal(string.Empty, BrigadeMasterLookup.Resolve([], [null, ""]));
    }

    [Fact]
    public void MultipleMasters_AreJoined()
    {
        var name = BrigadeMasterLookup.FromPersonnel(
        [
            new BrigadeMasterLookup.Person("Яковлев", "мастер", true),
            new BrigadeMasterLookup.Person("Аюбов Ислам Хамзатович", "Мастер", true)
        ]);

        Assert.Equal("Аюбов Ислам Хамзатович, Яковлев", name);
    }
}
