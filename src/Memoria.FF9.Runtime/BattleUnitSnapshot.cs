using System.Text.Json.Serialization;
using Memoria.FF9.Formats;

namespace Memoria.FF9.Runtime;

public sealed partial class BattleUnit
{
    // At command launch the visual timeline samples the whole formation. An impact
    // can subsequently change the very stance, status or target masks it sampled.
    internal readonly record struct Appearance(int Slot, bool Active, int Heading, int Row, int Hp, uint Status, bool TranceModel,
        bool Targetable, bool Hidden, int HiddenMeshes, int Scale, int StandAnimation, int? AttachedTo, byte TargetBone,
        int? CoveredAlly, bool Covered, bool RunningAway, int EscapeDistance, int AnimationFrame, int? AttachmentBone = null, int? ShadowScale = null, bool StatusesReset = false, BattleStance? Stance = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? ScriptMeshes = null);

    internal sealed record Snapshot(Appearance Pose, int? Member, int MaxHp, int MaxMp, int Mp, bool GaugeEnabled, int Trance,
        BattleElementDefense Elements, int[] StatusTime, int[] PulseTime, int Strength, int Magic, int Defense, int Evasion,
        int MagicDefense, int MagicEvasion, int Atb, BattleImpact? LastImpact, bool StartsPaused, int TextureFrame,
        bool ShadowVisible, int? SequenceFade, Dictionary<int, TexturePlayback> Textures, int AttachmentBone,
        bool BonusRegistered, bool EnteredAlive, bool Expelled, BattleKnockoutPose? Knockout, bool FellFromLowHp,
        bool Queued, int JumpTargets, byte[] Steals);

    internal Appearance CapturePose()
    {
        return new Appearance(Slot, Active, Heading, Row, Hp, Status, TranceModel, Targetable, Hidden, HiddenMeshes,
            Scale, StandAnimation, AttachedTo, TargetBone, CoveredAlly?.Slot, Covered, RunningAway, EscapeDistance, AnimationFrame, AttachedTo.HasValue ? AttachmentBone : null, ShadowScale, statusesReset, Stance, HiddenMeshes == ScriptMeshes ? null : ScriptMeshes);
    }

    internal Snapshot Capture()
    {
        return new Snapshot(CapturePose(), Member?.Slot, MaxHp, MaxMp, Mp, GaugeEnabled, Trance, Elements, [.. StatusTime],
            [.. PulseTime], Strength, Magic, Defense, Evasion, MagicDefense, MagicEvasion, Atb, LastImpact, StartsPaused,
            TextureFrame, ShadowVisible, SequenceFade, new(TextureAnimations), AttachmentBone, BonusRegistered, EnteredAlive,
            Expelled, Knockout, FellFromLowHp, Queued, JumpTargets, [.. stealItems]);
    }

    internal void RestorePose(Appearance pose, BattleUnit?[] slots, int savedJoint)
    {
        if (pose.Slot != Slot || (uint)pose.Row > 2 || pose.Hp < 0 || pose.AnimationFrame < 0 ||
            pose.CoveredAlly is int ally && ((uint)ally >= 4 || slots[ally] == null || ally == Slot) ||
            pose.AttachedTo is int owner && ((uint)owner >= slots.Length || slots[owner] == null || owner == Slot) ||
            (uint)(pose.AttachmentBone ?? savedJoint) > byte.MaxValue || pose.ScriptMeshes is < 0 or > ushort.MaxValue)
        {
            throw new InvalidDataException($"Invalid saved battle pose in slot {Slot}.");
        }
        Active = pose.Active;
        Heading = pose.Heading;
        Row = pose.Row;
        Hp = pose.Hp;
        statusesReset = pose.StatusesReset;
        if (pose.Stance is { } stance && (!IsPlayer || stance.Frame < 0 ||
            stance.Motion is not (2 or 3 or 5 or 6 or 9) && (stance.Waiting ? stance.Motion is not (10 or 11 or 14) : stance.Motion is not (12 or 13 or 32))))
        {
            throw new InvalidDataException($"Invalid saved command pose in slot {Slot}.");
        }
        Stance = pose.Stance;
        Status = pose.Status;
        TranceModel = pose.TranceModel;
        Targetable = pose.Targetable;
        Hidden = pose.Hidden;
        HiddenMeshes = pose.HiddenMeshes;
        ScriptMeshes = pose.ScriptMeshes ?? pose.HiddenMeshes;
        // Earlier poses applied Mini at draw time and stored no independent shadow transform.
        bool legacyMini = !pose.ShadowScale.HasValue && Has(BattleCondition.Mini);
        Scale = legacyMini ? pose.Scale / 2 : pose.Scale;
        ShadowScale = pose.ShadowScale ?? (legacyMini ? 2048 : 4096);
        StandAnimation = pose.StandAnimation;
        AttachedTo = pose.AttachedTo;
        // The opening pose in an older command snapshot does not contain its own bone.
        AttachmentBone = pose.AttachmentBone ?? savedJoint;
        TargetBone = pose.TargetBone;
        CoveredAlly = pose.CoveredAlly is int target ? slots[target] : null;
        Covered = pose.Covered;
        RunningAway = pose.RunningAway;
        EscapeDistance = pose.EscapeDistance;
        AnimationFrame = pose.AnimationFrame;
    }

    internal void Restore(Snapshot state, BattleUnit?[] slots)
    {
        if (state.Member != Member?.Slot || state.MaxHp < 0 || state.Mp < 0 || state.Atb < 0 || state.TextureFrame < 0 ||
            state.StatusTime?.Length != StatusTime.Length || state.PulseTime?.Length != PulseTime.Length ||
            state.Textures == null || state.Steals?.Length != stealItems.Length)
        {
            throw new InvalidDataException($"Invalid saved battle state in slot {Slot}.");
        }

        RestorePose(state.Pose, slots, state.AttachmentBone);
        MaxHp = state.MaxHp;
        MaxMp = state.MaxMp;
        Mp = state.Mp;
        GaugeEnabled = state.GaugeEnabled;
        Trance = state.Trance;
        Elements = state.Elements;
        state.StatusTime.CopyTo(StatusTime, 0);
        state.PulseTime.CopyTo(PulseTime, 0);
        Strength = state.Strength;
        Magic = state.Magic;
        Defense = state.Defense;
        Evasion = state.Evasion;
        MagicDefense = state.MagicDefense;
        MagicEvasion = state.MagicEvasion;
        Atb = state.Atb;
        StartsPaused = state.StartsPaused;
        RestorePresentation(state.TextureFrame, state.Textures, state.ShadowVisible, state.LastImpact, state.SequenceFade, state.Knockout);
        BonusRegistered = state.BonusRegistered;
        EnteredAlive = state.EnteredAlive;
        Expelled = state.Expelled;
        FellFromLowHp = state.FellFromLowHp;
        Queued = state.Queued;
        JumpTargets = state.JumpTargets;
        state.Steals.CopyTo(stealItems, 0);
    }

    internal void RestorePresentation(int textureFrame, Dictionary<int, TexturePlayback> textures, bool shadowVisible, BattleImpact? hit, int? fade, BattleKnockoutPose? knockout)
    {
        TextureFrame = textureFrame;
        ShadowVisible = shadowVisible;
        LastImpact = hit;
        SequenceFade = fade;
        Knockout = knockout;
        TextureAnimations.Clear();
        foreach ((int id, TexturePlayback animation) in textures)
        {
            TextureAnimations.Add(id, animation);
        }
    }
}

public sealed partial class BattleRewards
{
    internal readonly record struct Drop(int Type, int Slot);
    internal sealed record Snapshot(int Gil, int Experience, int AbilityPoints, int? Card, int[] Items, Drop[] Taken);

    internal Snapshot Capture(BattleScene scene)
    {
        Drop[] taken = _taken.Select(item => new Drop(Enumerable.Range(0, scene.Monsters.Count).First(type => ReferenceEquals(scene.Monsters[type], item.Monster)), item.Slot)).ToArray();
        return new Snapshot(Gil, Experience, AbilityPoints, Card, [.. _items], taken);
    }

    internal static BattleRewards Restore(BattleScene scene, Snapshot state)
    {
        if (state.Gil < 0 || state.Experience < 0 || state.Card is < 0 or >= 100 || state.Taken == null ||
            state.Items == null || state.Items.Length > 16 || state.Items.Any(id => (uint)id >= byte.MaxValue))
        {
            throw new InvalidDataException("Invalid pending battle rewards.");
        }

        BattleRewards rewards = new() { Gil = state.Gil, Experience = state.Experience, AbilityPoints = state.AbilityPoints, Card = state.Card };
        rewards._items.AddRange(state.Items);
        foreach (Drop drop in state.Taken)
        {
            if ((uint)drop.Type >= scene.Monsters.Count || drop.Slot is < 1 or > 3 || !rewards._taken.Add((scene.Monsters[drop.Type], drop.Slot)))
            {
                throw new InvalidDataException("Invalid pending battle drop.");
            }
        }
        return rewards;
    }
}
