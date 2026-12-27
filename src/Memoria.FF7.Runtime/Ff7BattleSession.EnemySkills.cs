using System.Buffers.Binary;

namespace Memoria.FF7.Runtime;

public sealed partial class Ff7BattleSession
{
    private IReadOnlyList<byte> NativeEnemySkills(int slot)
    {
        uint equipped = Ff7NativeBattleCommandGrants.ReadEnemySkillMask(characters[slot]!, kernel).GetValueOrDefault();
        return Ff7NativeBattleCommandGrants.EnemySkills(equipped | Actor(slot).LearnedEnemySkills);
    }

    private Ff7BattleActorState LearnEnemySkill(Ff7BattleQueuedCommand command, Ff7BattleActorState target)
    {
        int slot = target.Actor.Slot;
        if (command.ActorSlot < 4 || command.CommandId != (byte)Ff7BattleCommand.EnemySkill || (state.RequestFlags & 0x40) != 0 || IsVisitor(slot) || ResidentPlayerStats(slot) is null)
        {
            return target;
        }
        if (command.Argument >= 24 || command.AttackId != 0x48 + command.Argument)
        {
            throw new InvalidDataException("An enemy skill contact requires a matching native attack identity.");
        }
        uint bit = 1u << command.Argument;
        if (Ff7NativeBattleCommandGrants.ReadEnemySkillMask(characters[slot]!, kernel) is not uint equipped || ((equipped | target.LearnedEnemySkills) & bit) != 0)
        {
            return target;
        }
        if (systemMessages is not null && installation is not null)
        {
            string message = systemMessages.FormatEnemySkillLearned(installation.KernelText.SpellNames[command.AttackId.Value]);
            state = state with { Messages = Ff7NativeBattleMessage.Enqueue(state.Messages ?? Ff7BattleMessageState.Empty, message) };
        }
        return target with { LearnedEnemySkills = target.LearnedEnemySkills | bit };
    }

    private void ValidateLearnedEnemySkills(Ff7BattleActorState actor, ushort requestFlags)
    {
        int slot = actor.Actor.Slot;
        if (actor.RemovedFromParty || actor.LearnedEnemySkills == 0)
        {
            return;
        }
        if (actor.LearnedEnemySkills > 0xFFFFFF || slot >= 3 || guestEquipmentSlots.Contains(slot) || (requestFlags & 0x40) != 0 || Ff7NativeBattleCommandGrants.ReadEnemySkillMask(characters[slot]!, kernel) is not uint equipped || (actor.LearnedEnemySkills & equipped) != 0)
        {
            throw new InvalidDataException("Learned enemy skills must be new abilities for an equipped resident.");
        }
    }

    private Ff7Progress PublishEnemySkills(Ff7Progress progress)
    {
        if (RewardsSuppressed)
        {
            return progress;
        }
        Ff7CharacterState[]? characters = null;
        foreach (Ff7BattleActorState actor in state.Actors)
        {
            if (actor.RemovedFromParty || actor.LearnedEnemySkills == 0)
            {
                continue;
            }
            characters ??= progress.Characters.ToArray();
            int index = Array.FindIndex(characters, character => character.Id == Ff7NativeCharacterIdentity.RecordId(actor.Identity));
            Ff7CharacterState character = characters[index];
            byte[] record = character.NativeRecord.ToArray();
            // Only the skills gained in this battle are shared by all equipped copies.
            for (int offset = 64; offset < 128; offset += 4)
            {
                if (Ff7NativeBattleCommandGrants.IsEnemySkillMateria(record[offset], kernel[8].Data.Span))
                {
                    Span<byte> materia = record.AsSpan(offset, 4);
                    uint original = BinaryPrimitives.ReadUInt32LittleEndian(materia);
                    BinaryPrimitives.WriteUInt32LittleEndian(materia, original | (actor.LearnedEnemySkills << 8));
                }
            }
            characters[index] = character with { NativeRecord = record };
        }
        return characters is null ? progress : progress with { Characters = characters };
    }
}
