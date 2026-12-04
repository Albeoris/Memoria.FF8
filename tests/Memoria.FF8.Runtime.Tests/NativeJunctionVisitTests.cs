using System.Text.Json;

namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeJunctionVisitTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ConfirmationRestoresOnlyOwnedRowsAndClampsEntryHpAgainstTheChosenAssignments(bool keepPrevious)
    {
        NativeCharacterVitals source = MagicSystemFixture.Stock(MagicSystemFixture.Create(), 0, 1, 100).SetJunctionMagic(0, 0, 1).WithSavedHitPoints(0, 90);
        NativeJunctionVisit visit = new(source);
        NativeCharacterVitals cleared = source.RemoveJunctions(0, all: false);
        visit.ObserveMutation(source, cleared);
        Assert.True(visit.RequiresHitPointConfirmation);

        NativeCharacterVitals resolved = visit.Resolve(cleared, keepPrevious);
        Assert.Equal(keepPrevious ? new NativeHpWord(90, 90) : new NativeHpWord(10, 10), resolved.Records[0].HitPoints);
        Assert.Equal((byte)(keepPrevious ? 1 : 0), resolved.Records[0].Junction.MagicJunctions[0]);
        Assert.Equal(cleared.Records.Skip(1), resolved.Records.Skip(1));
        Assert.Equal(cleared.Records[0].MagicInventory, resolved.Records[0].MagicInventory);
        Assert.Equal(JsonSerializer.Serialize(cleared.MagicSystem), JsonSerializer.Serialize(resolved.MagicSystem));
        Assert.Equal(new NativeHpWord(10, 10), cleared.Records[0].HitPoints);
        Assert.Equal(new NativeHpWord(90, 90), source.Records[0].HitPoints);
    }

    [Fact]
    public void MaximumHpLossAloneDoesNotRequireConfirmationAndChangedStockCannotBeReverted()
    {
        NativeCharacterVitals source = MagicSystemFixture.Stock(MagicSystemFixture.Create(), 0, 1, 100).SetJunctionMagic(0, 0, 1).WithSavedHitPoints(0, 5);
        NativeJunctionVisit visit = new(source);
        NativeCharacterVitals cleared = source.RemoveJunctions(0, all: false);
        visit.ObserveMutation(source, cleared);
        Assert.False(visit.RequiresHitPointConfirmation);
        Assert.True(visit.IsCurrent(cleared));

        NativeCharacterVitals changedStock = MagicSystemFixture.Stock(cleared, 1, 2, 20);
        Assert.False(visit.IsCurrent(changedStock));
        Assert.Throws<InvalidOperationException>(() => visit.Resolve(changedStock, keepPreviousSettings: true));
        Assert.Equal(20, changedStock.GetMagicCount(1, 2));
    }

    [Fact]
    public void AcceptUsesTheOriginalHpAfterMultipleSuccessfulEdits()
    {
        NativeCharacterVitals source = MagicSystemFixture.Stock(MagicSystemFixture.Create(), 0, 1, 100).SetJunctionMagic(0, 0, 1).WithSavedHitPoints(0, 90);
        NativeJunctionVisit visit = new(source);
        NativeCharacterVitals cleared = source.RemoveJunctions(0, all: false);
        visit.ObserveMutation(source, cleared);
        NativeCharacterVitals reassigned = cleared.SetJunctionMagic(0, 0, 1);
        visit.ObserveMutation(cleared, reassigned);

        Assert.True(visit.RequiresHitPointConfirmation);
        Assert.Equal(new NativeHpWord(90, 90), visit.Resolve(reassigned, keepPreviousSettings: false).Records[0].HitPoints);
    }
}
