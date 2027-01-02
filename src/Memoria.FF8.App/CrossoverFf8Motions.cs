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
    private readonly byte summon = NativeBattleActionGraphics.ResolvePlayerSequence(254, 0, 0, commands);
    internal const byte MugCommand = 12;
    private readonly byte mug = NativeBattleActionGraphics.ResolvePlayerSequence(MugCommand, 0, 0, commands);
    private const byte Hit = 4;
    private static byte Knockout => NativeBattleGraphicsModels.PlayerStandingSequence(2);
    internal static byte Weakened => NativeBattleGraphicsModels.PlayerStandingSequence(0x1000);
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
            if (sequence == summon)
            {
                return CrossoverMotion.Summon;
            }
            if (sequence == Weakened)
            {
                return CrossoverMotion.Weakened;
            }
        }
        return CrossoverMotion.Battle;
    }

    internal (byte? Pose, int? Contact) Clip(NativeBattleGraphicsResource resource, CrossoverMotion motion)
    {
        if (motion is CrossoverMotion.Attack or CrossoverMotion.Mug)
        {
            return NativeBattleSequenceDependencies.ReadPlayerAttackTiming(resource, motion == CrossoverMotion.Mug ? mug : attack);
        }
        byte? pose = motion switch
        {
            CrossoverMotion.Cast => NativeBattleSequenceDependencies.ReadPlayerHeldPose(resource, magic),
            CrossoverMotion.Summon => NativeBattleSequenceDependencies.ReadPlayerHeldPose(resource, summon),
            CrossoverMotion.Item or CrossoverMotion.Throw => NativeBattleSequenceDependencies.ReadPlayerHeldPose(resource, item),
            CrossoverMotion.Knockout => NativeBattleSequenceDependencies.ReadPlayerReactionPose(resource, Knockout, knockedOut: true),
            CrossoverMotion.Hit => NativeBattleSequenceDependencies.ReadPlayerReactionPose(resource, Hit, knockedOut: false),
            _ => null
        };
        return (pose, null);
    }
}
