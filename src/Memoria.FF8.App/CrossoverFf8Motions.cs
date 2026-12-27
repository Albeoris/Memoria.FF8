using System.Collections.Immutable;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

/// <summary>Both directions use the command table of the same installed player bank.</summary>
internal readonly struct CrossoverFf8Motions(ImmutableArray<byte> commands)
{
    private readonly byte attack = NativeBattleActionGraphics.ResolvePlayerSequence(1, 0, 0, commands);
    private readonly byte magic = NativeBattleActionGraphics.ResolvePlayerSequence(2, 0, 0, commands);
    private readonly byte item = NativeBattleActionGraphics.ResolvePlayerSequence(4, 0, 0, commands);
    private const byte Hit = 4;
    private static byte Knockout => NativeBattleGraphicsModels.PlayerStandingSequence(2);

    internal CrossoverMotion Motion(byte? sequence, bool fallen)
    {
        if (fallen || sequence == Knockout)
        {
            return CrossoverMotion.Knockout;
        }
        if (sequence == Hit)
        {
            return CrossoverMotion.Hit;
        }
        if (sequence is > 0)
        {
            if (sequence == attack)
            {
                return CrossoverMotion.Attack;
            }
            if (sequence == magic)
            {
                return CrossoverMotion.Cast;
            }
            if (sequence == item)
            {
                return CrossoverMotion.Item;
            }
        }
        return CrossoverMotion.Battle;
    }

    internal byte? Clip(NativeBattleGraphicsResource resource, CrossoverMotion motion)
    {
        return motion switch
        {
            CrossoverMotion.Attack => NativeBattleSequenceDependencies.ReadPlayerAttackPose(resource, attack),
            CrossoverMotion.Cast => NativeBattleSequenceDependencies.ReadPlayerHeldPose(resource, magic),
            CrossoverMotion.Item => NativeBattleSequenceDependencies.ReadPlayerHeldPose(resource, item),
            CrossoverMotion.Knockout => NativeBattleSequenceDependencies.ReadPlayerReactionPose(resource, Knockout, knockedOut: true),
            CrossoverMotion.Hit => NativeBattleSequenceDependencies.ReadPlayerReactionPose(resource, Hit, knockedOut: false),
            _ => null
        };
    }
}
