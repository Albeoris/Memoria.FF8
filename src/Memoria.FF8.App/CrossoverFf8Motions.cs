using System.Collections.Immutable;
using Memoria.FF8.Assets;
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
    private readonly GameAssets? game;
    private readonly BattleWeaponProfile? weaponProfile;

    internal CrossoverFf8Motions(GameAssets game, BattleWeaponProfile? weaponProfile = null) : this(game.ReadNativeBattleCommandSequences())
    {
        this.game = game;
        this.weaponProfile = weaponProfile;
    }

    internal (NativeBattleGraphicsResource Resource, byte Clip) Victory(BattleAssets assets, int character, int costume, int weapon)
    {
        var sections = game?.ReadNativeBattleGraphicsRules().VictoryModelSections ?? throw new InvalidDataException("A visiting victory pose requires the original model and animation bank table.");
        NativeBattleGraphicsResource resource = assets.ReadNativeGraphicsResource(new() { IsPlayer = true, ModelId = character, Costume = costume, WeaponId = weapon, WeaponProfile = weaponProfile });
        NativeBattleVictoryModelSection? selected = NativeBattleVictoryResources.Section(sections, resource.CombatStyleModelId ?? character);
        byte sequence = NativeBattleVictoryResources.ResidentSequence;
        if (selected is not null)
        {
            resource = NativeBattleVictoryResources.ReadAnimationBank(assets.ReadNativeBattleFile(NativeBattleVictoryResources.FileId), resource, selected.Section);
            sequence = NativeBattleVictoryResources.AlternateSequence;
        }
        return (resource, NativeBattleSequenceDependencies.ReadPlayerVictoryPose(resource, sequence));
    }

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
