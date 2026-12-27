using System.Buffers.Binary;
using Memoria.Battle;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF7.Runtime;

public sealed partial class Ff7Session
{
    public sealed class VisitingCharacter
    {
        private readonly IReadOnlyList<KernelSection> kernel;
        private readonly IReadOnlyList<ReadOnlyMemory<byte>> materia;
        private readonly IReadOnlyList<short> modifiers;

        public VisitingCharacter(Ff7Installation installation, Ff7Progress source, int identity)
        {
            using Ff7Session reader = new(installation);
            kernel = reader.MenuKernel();
            materia = reader.materiaRecords;
            modifiers = reader.executable.NativeMateriaStatModifiers;
            Character = Project(source, identity);
            LimitGauge = Character.NativeRecord[15];
            Stats = reader.ProjectCharacterSheet(Character, identity);
            Spells = Ff7NativeBattleSpells.Read(Character, kernel);
        }

        public Ff7CharacterState Character { get; }
        public byte LimitGauge { get; private set; }

        public CombatGaugeRules? LimitRules()
        {
            if (Stats.LimitTechniques.Count == 0)
            {
                return null;
            }
            int divisor = Ff7NativeBattleLimits.ReadGaugeDivisor(Character, kernel);
            byte status = Character.NativeRecord[31];
            return new CombatGaugeRules(Measure(LimitGauge), ReceiveHit, (gauge, _) => gauge, gauge => gauge.Value, _ => default)
            {
                Consume = gauge => Measure(Ff7NativeBattleLimits.Consume(gauge.Value))
            };

            static CombatGauge Measure(byte amount) => new(amount, Ff7NativeBattleLimits.IsReady(amount));

            CombatGauge ReceiveHit(CombatGauge gauge, CombatCondition conditions, int damage, int maximumHp, Func<int> randomWord)
            {
                return Measure(Ff7NativeBattleLimits.GainFromEnemyDamage(gauge.Value, damage, checked((uint)maximumHp), status, divisor));
            }
        }

        public void TakeEnemyHit(int damage, int maximumHp)
        {
            if (Stats.LimitTechniques.Count > 0)
            {
                int divisor = Ff7NativeBattleLimits.ReadGaugeDivisor(Character, kernel);
                LimitGauge = Ff7NativeBattleLimits.GainFromEnemyDamage(LimitGauge, damage, checked((uint)maximumHp), Character.NativeRecord[31], divisor);
            }
        }

        public void KnockOut()
        {
            LimitGauge = 0;
        }

        public bool SpendLimit()
        {
            if (!Ff7NativeBattleLimits.IsReady(LimitGauge))
            {
                return false;
            }
            LimitGauge = Ff7NativeBattleLimits.Consume(LimitGauge);
            return true;
        }

        public int WeaponModel => Ff7BattleSession.WeaponModelSelector(Character, kernel) & 15;
        public int AttackAnimation => Ff7BattleSession.PlayerAttackAnimation(Character, kernel);
        public Ff7CharacterSheetStats Stats { get; }
        public IReadOnlyList<Ff7BattleSpell> Spells { get; }
        public IEnumerable<Ff7BattleSpell> SpellCatalog => Ff7NativeBattleSpells.Catalog(kernel);
        public IReadOnlyList<Ff7BattleSummon> Summons => Ff7NativeBattleSummons.Read(Character, kernel);
        public Ff7BattlePlayerStats BattleStats => Ff7NativeBattlePlayerStats.Create(Character, kernel, modifiers, requireBattleEffects: false);

        public IEnumerable<Ff7BattleSpell> EnemySkills()
        {
            ReadOnlyMemory<byte> attacks = kernel.Single(section => section.Type == 1).Data;
            foreach (byte skill in Stats.GrantedEnemySkills)
            {
                byte attackId = checked((byte)(0x48 + skill));
                Ff7BattleAttack record = Ff7BattleAttack.Read(attacks.Span.Slice(attackId * Ff7BattleAttack.RecordSize, Ff7BattleAttack.RecordSize));
                yield return new Ff7BattleSpell(attackId, record);
            }
        }

        private Ff7CharacterState Project(Ff7Progress source, int identity)
        {
            Ff7Progress projected = Ff7NativePartyRecovery.Publish(source with { Party = [identity, 255, 255] }, materia, modifiers).Progress;
            return projected.Characters.Single(character => character.Id == identity);
        }

        public Ff7Progress Settle(Ff7Progress destination, int hp, int mp, int experience, int abilityPoints, CombatGauge? gauge = null)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(experience);
            ArgumentOutOfRangeException.ThrowIfNegative(abilityPoints);
            Ff7CharacterState resident = destination.Characters.Single(character => character.Id == Character.Id);
            if (!Project(destination, resident.Id).NativeRecord.AsSpan().SequenceEqual(Character.NativeRecord))
            {
                throw new InvalidOperationException("The visiting FFVII character changed during the encounter.");
            }
            if ((uint)hp > Stats.MaximumHitPoints || (uint)mp > Stats.MaximumMagicPoints)
            {
                throw new InvalidDataException("The visiting FFVII character's vitals exceed their equipped maximum.");
            }

            byte[] record = Character.NativeRecord.ToArray();
            record[15] = hp == 0 ? (byte)0 : gauge?.Value ?? LimitGauge;
            BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(44), (ushort)hp);
            BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(48), (ushort)mp);
            Ff7CharacterState updated = Character with { NativeRecord = record, HitPoints = hp, MagicPoints = mp };
            if (hp > 0 && (experience > 0 || abilityPoints > 0))
            {
                Ff7BattleRng random = new(kernel[2].Data.Span, destination.BattleRng ?? Ff7BattleRng.BeginBattle());
                Ff7NativeGrowth growth = new(KernelGrowthTables.Read(kernel[2].Data.Span));
                List<Ff7MateriaState> inventory = [.. destination.Materia];
                updated = Ff7DebugVictory.AwardCharacter(updated, (uint)experience, (uint)abilityPoints, Stats.Equipment.Passives.ExperienceUnits, kernel, inventory, [], growth, random, null);
                destination = destination with { Materia = inventory.ToArray(), BattleRng = random.Capture() };
            }
            Ff7Progress WithCharacter(Ff7CharacterState next) => destination with { Characters = destination.Characters.Select(character => character.Id == next.Id ? next : character).ToArray() };
            Ff7Progress settled = WithCharacter(Project(WithCharacter(updated), updated.Id));
            settled.Validate();
            return settled;
        }
    }
}
