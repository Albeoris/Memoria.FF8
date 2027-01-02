using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

/// <summary>Inclusive ticks relative to the original AB threshold. The shifted callback still closes at elapsed 27.</summary>
public sealed record NativeGunbladeWindow([property: JsonRequired] int Start, [property: JsonRequired] int End)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public byte? ContactPoseFrame { get; init; }

    internal bool IsValid => Start >= 1 && End > Start && End <= sbyte.MaxValue && End - Start <= 26 && ContactPoseFrame is not (0 or > 127);

    internal int Shift => End - 27;

    internal bool Contains(int distance) => distance >= Start && distance <= End;

    internal int GaugeStep(int distance)
    {
        if (distance < Start)
        {
            return Start - distance;
        }
        if (distance > End)
        {
            return -11 - (distance - End);
        }
        int duration = End - Start;
        return -(22 * (distance - Start) + duration) / (2 * duration);
    }
}

public sealed record NativeGunbladeEffectWindows([property: JsonRequired] ushort MagicId, [property: JsonRequired] ImmutableArray<NativeGunbladeWindow> Windows);

public sealed record NativeGunbladeTriggerPlan([property: JsonRequired] ImmutableArray<NativeGunbladeWindow> Windows, [property: JsonRequired] int BarLead, [property: JsonRequired] int PromptLead)
{
    internal void Validate(int count)
    {
        if (Windows.IsDefaultOrEmpty || Windows.Length != count || BarLead is < 0 or > 27 || PromptLead is < 0 or > 27 || Windows.Any(window => window is not { IsValid: true }))
        {
            throw new InvalidDataException("A gunblade trigger plan requires one valid window per AB contact and valid gauge leads.");
        }
    }
}

public sealed record NativeGunbladeTriggerProfile([property: JsonRequired] byte ModelId, NativeGunbladeWindow? Attack, [property: JsonRequired] ImmutableArray<NativeGunbladeEffectWindows> Effects, [property: JsonRequired] int BarLead, [property: JsonRequired] int PromptLead)
{
    public int AttackPoseDivisor { get; init; } = 1;
    public bool NormalizeAllPoseClocks { get; init; }

    internal bool UsesNativePoseClock(NativeGunbladeTriggerPlan? plan) => plan is not null || NormalizeAllPoseClocks;

    public void Validate()
    {
        if (ModelId >= 16 || Attack is { IsValid: false } or { ContactPoseFrame: not null } || Effects.IsDefault || Attack is null && Effects.IsEmpty || BarLead is < 0 or > 27 || PromptLead is < 0 or > 27 || AttackPoseDivisor is not (1 or 2))
        {
            throw new InvalidDataException("A gunblade profile requires a party model, valid gauge leads and at least one attack or effect window.");
        }
        HashSet<ushort> ids = [];
        foreach (NativeGunbladeEffectWindows effect in Effects)
        {
            if (effect is null || effect.MagicId == 0 || !ids.Add(effect.MagicId) || effect.Windows.IsDefaultOrEmpty || effect.Windows.Length > 16 || effect.Windows.Any(window => window is not { IsValid: true }))
            {
                throw new InvalidDataException("A gunblade effect requires a unique magic ID and one to sixteen inclusive trigger windows.");
            }
        }
    }

    public BattleNativeRenzokukenResource BindContactFrames(BattleNativeRenzokukenResource resource)
    {
        if (Effects.FirstOrDefault(effect => effect.MagicId == resource.MagicId) is not { } selected || !selected.Windows.Any(window => window.ContactPoseFrame.HasValue))
        {
            return resource;
        }
        // The script compares the pose frame (variable 9) with an immediate before publishing B7.
        // Resolve only the immediate in this predicate. AB lengths, branch offsets and the original source stay intact.
        ReadOnlySpan<byte> predicate = [0xC3, 9, 0xE5, 0x7E, 0xC1, 5, 0xCB, 0x7E, 0xEA, 5, 0xB7];
        NativeBattleGraphicsResource graphics = resource.GraphicsResource;
        byte[] section = graphics.SequenceSection.ToArray();
        int cursor = NativeBattleRenzokukenRules.ReadBlockEnd(section, graphics.SequenceStart(1) + resource.AbOffset);
        int end = graphics.SequenceEnd(1);
        for (int index = 0; index < selected.Windows.Length; index++)
        {
            int relative = section.AsSpan(cursor, end - cursor).IndexOf(predicate);
            if (relative < 0)
            {
                throw new InvalidDataException($"Gunblade effect {resource.MagicId} lacks its contact frame comparison for strike {index + 1}.");
            }
            cursor += relative;
            if (selected.Windows[index].ContactPoseFrame is byte frame)
            {
                if (relative < 6 || section[cursor - 6] != 0xA0 || section[cursor - 5] >= resource.AnimationFrameCounts.Length || frame > resource.AnimationFrameCounts[section[cursor - 5]])
                {
                    throw new InvalidDataException($"Gunblade effect {resource.MagicId} has no pose frame {frame} for strike {index + 1}.");
                }
                section[cursor + 5] = frame;
            }
            cursor += predicate.Length;
        }
        return resource with { GraphicsResource = graphics with { SequenceSection = [.. section] } };
    }

    public NativeGunbladeTriggerPlan? Bind(byte modelId, ushort? magicId, BattleNativeRenzokukenBlock block)
    {
        if (modelId != ModelId)
        {
            return null;
        }
        ImmutableArray<short> thresholds = block.Timeline.InputThresholds;
        if (block.ShowBar == 0)
        {
            return Attack is null ? null : new([.. Enumerable.Repeat(Attack, thresholds.Length)], 0, 0);
        }
        if (Effects.FirstOrDefault(effect => effect.MagicId == magicId) is not { } selected)
        {
            return null;
        }
        if (selected.Windows.Length != thresholds.Length)
        {
            throw new InvalidDataException($"Gunblade effect {magicId} requires one trigger window per selected AB contact.");
        }
        var windows = selected.Windows.ToBuilder();
        for (int index = 1; index < windows.Count; index++)
        {
            int earliest = thresholds[index - 1] + windows[index - 1].End - thresholds[index] + 1;
            if (windows[index].Start < earliest)
            {
                windows[index] = windows[index] with { Start = earliest };
            }
        }
        NativeGunbladeTriggerPlan plan = new(windows.MoveToImmutable(), BarLead, PromptLead);
        plan.Validate(thresholds.Length);
        if (thresholds[^1] + plan.Windows[^1].End > 4 * block.Timeline.TotalPoseFrames)
        {
            throw new InvalidDataException($"Gunblade effect {magicId} ends after its AB animation.");
        }
        return plan;
    }
}
