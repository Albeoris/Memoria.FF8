using System.Buffers.Binary;
using System.Numerics;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

public readonly record struct BattleSpeech(Ff9VoiceKey Key, int Speakers, int Priority);

public sealed partial class Ff9Battle
{
    public event Action<BattleSpeech>? Voice;
    public Func<int, int?>? VoicePriority { get; set; }
    private readonly Dictionary<BattleVoiceRule, int> lastVoice = [];
    private uint[]? voiceStatuses;
    private int victorySpeaker = byte.MaxValue;

    internal void VoiceMessage(int id, bool shared = false)
    {
        if (Voice != null && Resources.Assets.BattleVoice(shared ? null : Resources.Id, id) is { } key)
        {
            Voice(new BattleSpeech(key, 0, 0));
        }
    }

    private bool HasBattleVoices => Voice != null && Resources.Assets.BattleVoices.Count > 0;

    private void UpdateVoiceStatuses()
    {
        if (!HasBattleVoices)
        {
            return;
        }
        bool first = voiceStatuses == null;
        voiceStatuses ??= new uint[_slots.Length];
        foreach (BattleUnit unit in Units)
        {
            uint previous = voiceStatuses[unit.Slot];
            voiceStatuses[unit.Slot] = unit.Status;
            if (first)
            {
                continue;
            }
            for (uint bits = previous ^ unit.Status; bits != 0; bits &= bits - 1)
            {
                uint bit = bits & (0u - bits);
                Speak((unit.Status & bit) == 0 ? BattleVoiceMoment.Removed : BattleVoiceMoment.Added, unit, status: bit);
            }
        }
        if (first && Frame == 0)
        {
            Speak(BattleVoiceMoment.BattleStart);
        }
    }

    private void VoiceCommand(Command command, BattleUnit actor)
    {
        if (!HasBattleVoices || command.Kind is BattleActionKind.Death or BattleActionKind.ScriptSequence or BattleActionKind.Trance)
        {
            return;
        }
        victorySpeaker = actor.Member?.Slot ?? byte.MaxValue;
        Speak(BattleVoiceMoment.CommandPerform, actor, actor, Units.FirstOrDefault(unit => (unit.Mask & command.TargetMask) != 0), command);
    }

    private void VoiceContact(Command command, BattleUnit actor, BattleUnit target, int? damage, bool critical, BattleImpactSymbol symbols, int stolen)
    {
        if (!HasBattleVoices)
        {
            return;
        }
        int flags = symbols == BattleImpactSymbol.Guard ? 64 : (symbols & BattleImpactSymbol.Miss) != 0 || !damage.HasValue && command.Kind != BattleActionKind.Steal ? 1 : 0;
        int targetFlags = (damage.HasValue ? 1 : 0) | (damage < 0 ? 2 : 0) | (critical ? 4 : 0);
        Speak(BattleVoiceMoment.HitEffect, actor, actor, target, command, targetFlags, flags, stolen);
        Speak(BattleVoiceMoment.Ability, target, actor, target, command, targetFlags, flags, stolen);
        BattleVoiceMoment? moment = flags == 1 ? BattleVoiceMoment.Missed : damage > 0 ? BattleVoiceMoment.Damaged : damage < 0 ? BattleVoiceMoment.Healed : null;
        if (moment.HasValue)
        {
            Speak(moment.Value, target, actor, target, command, targetFlags, flags, stolen);
        }
    }

    private void Speak(BattleVoiceMoment moment, BattleUnit? speaker = null, BattleUnit? caster = null, BattleUnit? target = null, Command? command = null, int? targetFlags = null, int? flags = null, int? stolen = null, uint status = 0)
    {
        if (!HasBattleVoices)
        {
            return;
        }
        int party = 0;
        int enemies = 0;
        foreach (BattleUnit unit in Units)
        {
            if (unit.Member is { } member)
            {
                party |= 1 << member.Slot;
            }
            else if (unit.Active && unit.Alive)
            {
                enemies++;
            }
        }
        int scenario = _machine.Globals.Length >= sizeof(ushort) ? BinaryPrimitives.ReadUInt16LittleEndian(_machine.Globals) : 0;
        bool native = command.HasValue && caster?.Guest == null;
        BattleVoiceFacts facts = new(Resources.Id, scenario, party, enemies, victorySpeaker, Identify(speaker), Identify(caster), Identify(target))
        {
            Ability = native && caster?.IsPlayer == true && command?.Kind != BattleActionKind.Item ? command?.Ability : null,
            RawAbility = native ? command?.Ability : null,
            Command = native ? command?.CommandId : null,
            Item = command?.Kind == BattleActionKind.Item ? command?.Ability : null,
            Stolen = stolen,
            Stealable = target?.StealItems.Count(item => item != byte.MaxValue),
            Multiple = command.HasValue ? BitOperations.PopCount((uint)command.Value.TargetMask) > 1 : null,
            TargetFlags = targetFlags,
            Flags = flags
        };
        BattleVoiceRule? selected = null;
        int selectedSpeakers = 0;
        int ties = 0;
        foreach (BattleVoiceRule rule in Resources.Assets.BattleVoices)
        {
            if (rule.Moment != moment || rule.Status != status || rule.Priority < selected?.Priority || !TrySpeakers(rule, speaker, out int speakers, out BattleUnit? first))
            {
                continue;
            }
            if (!rule.Allows(facts with { Speaker = Identify(first) }))
            {
                continue;
            }
            if (rule.Priority == selected?.Priority)
            {
                if (Random.Shared.Next(++ties) != 0)
                {
                    continue;
                }
            }
            else
            {
                ties = 1;
            }
            selected = rule;
            selectedSpeakers = speakers;
        }
        if (selected == null)
        {
            return;
        }
        // Presentation randomness is independent of encounter rolls and never advances the saved stream.
        int previous = lastVoice.GetValueOrDefault(selected, -1);
        bool exclude = previous >= 0 && selected.Variants.Length > 1;
        int choice = Random.Shared.Next(selected.Variants.Length - (exclude ? 1 : 0));
        if (exclude && choice >= previous)
        {
            choice++;
        }
        if (Resources.Assets.BattleVoice(selected.Variants[choice]) is { } key)
        {
            lastVoice[selected] = choice;
            Voice?.Invoke(new BattleSpeech(key, selectedSpeakers, selected.Priority));
        }
    }

    private bool TrySpeakers(BattleVoiceRule rule, BattleUnit? primary, out int mask, out BattleUnit? first)
    {
        const BattleCondition cannotSpeak = BattleCondition.Petrify | BattleCondition.Venom | BattleCondition.Silence | BattleCondition.Death | BattleCondition.Stop | BattleCondition.Sleep | BattleCondition.Freeze | BattleCondition.Jump;
        mask = 0;
        first = null;
        foreach (BattleVoiceSpeaker identity in rule.Speakers)
        {
            BattleUnit? unit = Units.FirstOrDefault(candidate => identity.Character.HasValue ? candidate.Member?.Slot == identity.Character :
                identity.Battle == Resources.Id && candidate.Monster is { } monster && Resources.Assets.Catalog.Geometry.Names.GetValueOrDefault(monster.ModelId) == identity.Model);
            if (unit == null || !unit.Active || mask == 0 && primary != null && primary != unit)
            {
                return false;
            }
            uint allowed = rule.Moment is BattleVoiceMoment.GameOver or BattleVoiceMoment.Defeated ? (uint)BattleCondition.Death : unit == primary ? rule.Status : 0;
            if (unit.Hidden && allowed != (uint)BattleCondition.Jump || (unit.Status & (uint)cannotSpeak & ~allowed) != 0 || VoicePriority?.Invoke(unit.Mask) >= rule.Priority)
            {
                return false;
            }
            mask |= unit.Mask;
            first ??= unit;
        }
        return true;
    }

    private static BattleVoiceActor? Identify(BattleUnit? unit)
    {
        return unit == null ? null : new BattleVoiceActor(unit.Member?.Slot ?? byte.MaxValue, unit.Row, unit.Hp, unit.Status, unit.Monster?.ModelId);
    }
}
