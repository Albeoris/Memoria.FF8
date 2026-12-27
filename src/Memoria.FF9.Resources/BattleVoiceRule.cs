namespace Memoria.FF9.Resources;

public enum BattleVoiceMoment
{
    BattleStart, GameOver, Defeated, VictoryPose, Victory, Flee,
    CommandPerform, HitEffect, Damaged, Healed, Ability, Missed, Added, Removed
}

public readonly record struct BattleVoiceSpeaker(int? Character, int? Battle, string? Model);
public readonly record struct BattleVoiceActor(int Character, int Row, int Hp, uint Status, int? Model);

/// <summary>Facts available at one voice cue. An absent value must never satisfy a rule that requires it.</summary>
public readonly record struct BattleVoiceFacts(int BattleId, int Scenario, int PartyMask, int Enemies, int VictoryFocus, BattleVoiceActor? Speaker, BattleVoiceActor? Caster, BattleVoiceActor? Target)
{
    public int? Ability { get; init; }
    public int? RawAbility { get; init; }
    public int? Command { get; init; }
    public int? Item { get; init; }
    public int? Stolen { get; init; }
    public int? Stealable { get; init; }
    public bool? Multiple { get; init; }
    public int? TargetFlags { get; init; }
    public int? Flags { get; init; }
}

public sealed record BattleVoiceRule(BattleVoiceMoment Moment, BattleVoiceSpeaker[] Speakers, int Priority, uint Status, Ff9VoiceVariant[] Variants, Func<BattleVoiceFacts, bool> Allows);
