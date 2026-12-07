using System.Collections.Immutable;

namespace Memoria.FF8.Runtime.Tests;

public sealed class GameplaySaveStockIdentityTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ReplacedItemsResetAndUnchangedItemsSurviveBothDirections(bool enable)
    {
        var foreign = new SavedStockIdentity(new Dictionary<byte, string> { [18] = "example/grenade", [199] = "example/new-item" }.ToImmutableSortedDictionary());
        NativeEconomy empty = new() { Version = 1, Rule = NativeEconomy.InitializationRule, InitOutSha256 = new string('0', 64), Items = Enumerable.Repeat(new NativeItemStock(0, 0), 198).ToArray(), Gil = 12, PastGil = 7, EventBankGil72 = 11, EventBankPastGil76 = 6 };
        NativeEconomy extended = empty with { Items = Enumerable.Repeat(new NativeItemStock(0, 0), 255).ToArray(), ItemIdentities = foreign };
        NativeEconomy source = (enable ? empty : extended).DeepCopy();
        source.Items[5] = new(18, 3);
        source.Items[^1] = new(23, 7);
        if (!enable)
        {
            source.Items[220] = new(199, 2);
            source.Items[221] = new(203, 4);
        }
        GameplaySaveEconomy saved = GameplaySaveEconomy.Capture(source);
        Assert.Equal(source.Items, saved.Restore(source).Items);
        NativeEconomy result = saved.Restore(enable ? extended : empty);
        Assert.Collection(result.Items.Where(item => item.Count > 0), item => Assert.Equal(new NativeItemStock(23, 7), item));
        Assert.Equal(source.Gil, result.Gil);
        Assert.Equal(result.Items, GameplaySaveEconomy.Capture(result).Restore(result).Items);
        Assert.Equal(new NativeItemStock(18, 3), saved.Items[5]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ReplacedSpellsLoseStockJunctionsAndUseHistoryOnProfileChange(bool enable)
    {
        var foreign = new SavedStockIdentity(new Dictionary<byte, string> { [54] = "example/quake" }.ToImmutableSortedDictionary());
        NativeCharacterVitals stock = MagicSystemFixture.Create();
        NativeCharacterVitals extended = stock with { SpellIdentities = foreign };
        NativeCharacterVitals source = (enable ? stock : extended).DeepCopy();
        source.Records[0].MagicInventory[0] = new(54, 25);
        source.Records[0].MagicInventory[1] = new(23, 7);
        source.Records[0].Junction.MagicJunctions[0] = 54;
        source.Records[0].Junction.MagicJunctions[1] = 23;
        source.MagicSystem.PersonalFieldMasks[0][54] = 7;
        source.MagicSystem.PersonalFieldMasks[0][23] = 3;
        GameplaySaveCharacters saved = GameplaySaveCharacters.Capture(source);
        Assert.Contains(new NativeMagicStock(54, 25), saved.Restore(source).Records[0].MagicInventory);
        NativeCharacterVitals result = saved.Restore(enable ? extended : stock);
        Assert.DoesNotContain(result.Records[0].MagicInventory, slot => slot.SpellId == 54);
        Assert.Contains(new NativeMagicStock(23, 7), result.Records[0].MagicInventory);
        Assert.Equal(0, result.Records[0].Junction.MagicJunctions[0]);
        Assert.Equal(23, result.Records[0].Junction.MagicJunctions[1]);
        Assert.Equal(0, result.MagicSystem.PersonalFieldMasks[0][54]);
        Assert.Equal(3, result.MagicSystem.PersonalFieldMasks[0][23]);
        Assert.Equal(result.Records, GameplaySaveCharacters.Capture(result).Restore(result).Records);
        Assert.Equal(new NativeMagicStock(54, 25), saved.Records[0].MagicInventory[0]);
    }
}
