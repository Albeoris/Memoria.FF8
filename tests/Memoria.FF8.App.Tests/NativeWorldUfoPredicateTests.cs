using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class NativeWorldUfoPredicateTests
{
    [Theory]
    [InlineData(0u, 1, false)]
    [InlineData(1u, 1, true)]
    [InlineData(0xFFFFu, 0xFFFF, true)]
    [InlineData(0x10001u, 1, false)]
    public void ComparesTheUnsignedOperandWithTheSavedBattleDword(uint battleValue, ushort operand, bool expected)
    {
        GameSession source = NativeRagnarokFootTests.Fixture();
        GameSession session = new(source.State with { BattleVariables = new NativeBattleVariableState([0, 0, 0, battleValue, 0, 0, 0, 0]) });
        using WorldMapScene scene = new(session, TestResources.GameDirectory);
        Assert.Equal(expected, scene.EvaluateWorldEventPredicate(scene.State, 0, session.State.SavedWorld!, 0xFF39, operand));
    }
}
