using System.Buffers.Binary;
using Memoria.FF7.Events;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeLinkedEquipmentCommandTests
{
    internal static void Run()
    {
        MasterMpTurbo();
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(directory))
        {
            Console.WriteLine("SKIP installed FFVII linked commands: MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(directory);
        var kernel = KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel).Path));
        using Ff7Session basis = Ff7Session.NewGame(installation);
        Ff7SessionSave initial = basis.Capture();
        Ff7CharacterState cloud = initial.Progress.Characters[0];
        byte[] record = cloud.NativeRecord.ToArray();
        record.AsSpan(64, 64).Fill(byte.MaxValue);
        record[28] = (byte)Enumerable.Range(0, 16).First(id => kernel[5].Data.Span[id * 44 + 28] == 6 && kernel[5].Data.Span[id * 44 + 30] == 6);
        Put(0, 0x31);
        Put(1, 0x1B);
        Put(2, 0x1C);
        Put(3, 0x31);
        var linkedStats = Ff7NativeBattlePlayerStats.Create(cloud with { NativeRecord = record }, kernel, Ff7PcExecutableData.Load(installation).NativeMateriaStatModifiers);
        Check(linkedStats.LinkedCommandEffects.Single() == new Ff7LinkedCommandEffect(2, 27, Ff7MateriaCommandEffect.AbsorbHp | Ff7MateriaCommandEffect.AbsorbMp), "The two links must compose on Fire, in either socket orientation.");

        Ff7BattleActionVitals source = new(100, 500, 10, 100, 0);
        Ff7BattleActionVitals target = new(500, 500, 15, 15, 0);
        Ff7BattleDamageAction action = new(0x26, 0, byte.MaxValue) { AlwaysHits = true, FixedDamage = 232, LinkedMateriaEffects = linkedStats.LinkedCommandEffects[0].Effects };
        Ff7BattleRng random = new(kernel[2].Data.Span, Ff7BattleRng.BeginBattle(1));
        Ff7BattleActionReceipt absorbed = Ff7NativeBattleActionResolver.Resolve(new(), source, new(), target, action, null, random);
        Check(absorbed.Target.Hp == 268 && absorbed.Target.Mp == 15 && absorbed.Source.Hp == 123 && absorbed.Source.Mp == 12, "HP/MP Absorb must return a tenth/hundredth of contact damage to the source.");
        Ff7BattleActionReceipt nullified = Ff7NativeBattleActionResolver.Resolve(new(), source, new(), target, action with { Affinity = Ff7BattleDamageAffinity.Nullify }, null, random);
        Check(nullified.Source == source, "A nullified contact must not activate absorption.");

        Array.Fill(record, byte.MaxValue, 64, 64);
        Put(0, 0x5A);
        Put(1, 0x1A);
        Ff7CharacterState[] characters = initial.Progress.Characters.ToArray();
        characters[0] = cloud with { NativeRecord = record };
        Ff7Progress progress = initial.Progress with { Party = [0, 1, 255], Characters = characters, FullCombatEnabled = true };
        using Ff7Session host = Ff7Session.Restore(installation, initial with { Progress = progress });
        host.Host.StartEncounter(new FieldHostRequest(1L << 40, host.Host.Process.Actors[0].Entity, 7, 0, new FieldBattleCommand(300)), 0);
        Ff7SessionSave entry = host.Capture();
        Ff7BattleSnapshot snapshot = entry.Battle!;
        Ff7BattleActorState[] actors = snapshot.Actors.ToArray();
        actors[0] = actors[0] with { AwaitingTurn = true, Gauge = ushort.MaxValue, Actor = actors[0].Actor with { MagicPoints = 999, MaxMagicPoints = 999 } };
        actors[1] = actors[1] with { Actor = actors[1].Actor with { HitPoints = 0, Statuses = Ff7NativeBattleActionResolver.Death } };
        Ff7BattleSnapshot ready = snapshot with { Actors = actors, Intro = null };
        foreach (byte summon in Enumerable.Range(0x38, 16).Select(id => (byte)id))
        {
            using Ff7Session run = Ff7Session.Restore(installation, entry with { Battle = ready });
            Ff7BattleSession battle = run.Battle!;
            Ff7BattleCommandOption option = battle.Commands(0).Single(candidate => candidate.Command == Ff7BattleCommand.Summon && candidate.Argument == summon);
            Check(option.Cost == BoostedCost(summon) && option.RemainingUses == byte.MaxValue && option.ValidTargets != 0 && battle.Submit(0, option.Command, option.Argument, option.ValidTargets), $"Installed summon {summon:X2} must enter through its public battle menu with the linked Master Summon cost.");
            for (int tick = 0; tick < 220 && battle.Actors[0].Actor.MagicPoints == 999; tick++)
            {
                battle.Advance(waitForCommand: true);
            }
            Check(battle.Actors[0].Actor.MagicPoints == 999 - option.Cost && battle.Actors[0].SummonUses?.GetValueOrDefault(summon) == byte.MaxValue, $"Summon {summon:X2} must spend its native MP exactly once and keep unlimited Master stock.");
            if (summon == 0x42)
            {
                var member = battle.Actors[1].Actor;
                Check(member.HitPoints == member.MaxHitPoints && (member.Statuses & Ff7NativeBattleActionResolver.Death) == 0, "Phoenix must revive the other side of the action to full HP.");
            }
        }
        Put(0, 0x49);
        var formations = SceneArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path));
        SceneFormation escapable = formations.Skip(300).First(formation => formation.Layout == 0 && formation.Enemies.Count > 0 && Ff7NativeBattleEscape.IsAllowed(formation));
        using Ff7Session escapeHost = Ff7Session.Restore(installation, initial with { Progress = progress });
        escapeHost.Host.StartEncounter(new FieldHostRequest(1L << 40, escapeHost.Host.Process.Actors[0].Entity, 7, 0, new FieldBattleCommand((ushort)escapable.FormationId)), 0);
        Ff7SessionSave escapeEntry = escapeHost.Capture();
        Ff7BattleSnapshot escapeReady = escapeEntry.Battle! with { Intro = null };
        escapeReady.Actors[0] = escapeReady.Actors[0] with { AwaitingTurn = true, Gauge = ushort.MaxValue, Actor = escapeReady.Actors[0].Actor with { MagicPoints = 999, MaxMagicPoints = 999 } };
        foreach (bool blocked in new[] { false, true })
        {
            using Ff7Session run = WithEquipment(escapeReady with { RequestFlags = (ushort)(blocked ? 8 : 0) }, escapeEntry);
            Ff7BattleSession battle = run.Battle!;
            Ff7BattleCommandOption escape = battle.Commands(0).Single(candidate => candidate.Command == Ff7BattleCommand.Magic && candidate.Argument == 0x19);
            Check(escape.Cost == BoostedCost(0x19) && escape.ValidTargets == 1 && !escape.SelectSingle && battle.Submit(0, escape.Command, escape.Argument, 1), "Escape must charge the linked Master Magic cost and target the caster automatically.");
            bool denied = false;
            for (int tick = 0; tick < 650 && battle.Outcome == Ff7BattleOutcome.Fighting; tick++)
            {
                battle.Advance(waitForCommand: true);
                denied |= battle.EscapeBlocked;
                if (denied && battle.Action is null)
                {
                    break;
                }
            }
            Check(battle.Outcome == (blocked ? Ff7BattleOutcome.Fighting : Ff7BattleOutcome.Escaped) && denied == blocked && battle.Actors[0].Actor.MagicPoints == 999 - escape.Cost, $"Escape with request restriction {blocked} and formation flags {battle.Formation.BattleFlags:X} ended {battle.Outcome}, denial {denied}, MP {battle.Actors[0].Actor.MagicPoints}, cost {escape.Cost}.");
        }

        Put(0, 0x21);
        Put(1, 0x31);
        using (Ff7Session run = WithEquipment(ready))
        {
            Ff7BattleSession battle = run.Battle!;
            Ff7BattleCommandOption fire = battle.Commands(0).First(candidate => candidate.Command == Ff7BattleCommand.Magic);
            ushort enemy = (ushort)(fire.ValidTargets & 0x10);
            Check(enemy != 0 && battle.Submit(0, fire.Command, fire.Argument, enemy), "The spell linked to Added Cut must be selectable.");
            for (int tick = 0; tick < 400 && battle.Actors[0].Actor.MagicPoints == 999; tick++)
            {
                battle.Advance(waitForCommand: true);
            }
            Ff7BattleQueuedCommand followup = battle.Capture().Queue.Slots.OfType<Ff7BattleQueueEntry>().Single(slot => slot.Command.AddedCut).Command;
            Check(followup.Priority == 3 && followup.TargetMask == enemy && followup.CommandId == (byte)Ff7BattleCommand.Attack, "Added Cut must schedule one ordinary weapon strike against the spell target.");
        }
        Console.WriteLine("PASS installed absorption, Added Cut, Escape permissions and all sixteen equipped summon commands.");

        int BoostedCost(byte id)
        {
            int cost = Ff7BattleAttack.Read(kernel[1].Data.Span.Slice(id * Ff7BattleAttack.RecordSize, Ff7BattleAttack.RecordSize)).CastingCost;
            return Math.Min(255, cost + cost / 10 + 1);
        }

        Ff7Session WithEquipment(Ff7BattleSnapshot snapshot, Ff7SessionSave? source = null)
        {
            source ??= entry;
            Ff7CharacterState[] members = source.Progress.Characters.Select(character => character.Id == 0 ? character with { NativeRecord = record.ToArray() } : character).ToArray();
            return Ff7Session.Restore(installation, source with { Progress = source.Progress with { Characters = members }, Battle = snapshot });
        }

        void Put(int slot, byte id)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(64 + slot * 4), id);
        }
    }

    private static void MasterMpTurbo()
    {
        byte[] materia = new byte[96 * 20];
        materia.AsSpan(0, 8).Fill(byte.MaxValue);
        BinaryPrimitives.WriteUInt16LittleEndian(materia, 1);
        materia[13] = 5;
        materia[14] = 0x58;
        materia[20 + 13] = 10;
        materia[40 + 13] = 12;
        byte[] weapon = new byte[128 * 44];
        byte[] armor = new byte[32 * 36];
        new byte[] { 6, 7, 6, 7 }.CopyTo(weapon, 28);
        new byte[] { 2, 3 }.CopyTo(armor, 9);
        byte[] attacks = new byte[128 * Ff7BattleAttack.RecordSize];
        for (int id = 0; id < 128; id++)
        {
            attacks[id * Ff7BattleAttack.RecordSize + 4] = 10;
        }
        KernelSection[] kernel = [new(1, attacks), new(5, weapon), new(6, armor), new(8, materia)];
        byte[] record = new byte[132];
        record.AsSpan(64, 64).Fill(byte.MaxValue);
        Ff7CharacterState actor = new(0, "", 1, 0, 1, 1, record);
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(64), 100u << 8);
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(68), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(96), 2);
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(100), 0);
        var spells = Ff7NativeBattleSpells.Read(actor, kernel);
        var summons = Ff7NativeBattleSummons.Read(actor, kernel);
        Check(spells.Count == 54 && spells.All(spell => spell is { MpTurboLevel: 2, Attack.CastingCost: 13 }), "Master Magic must apply its linked MP Turbo rank to every learned spell.");
        Check(summons.Count == 16 && summons.All(summon => summon is { MpTurboLevel: 1, Attack.CastingCost: 12, InitialUses: byte.MaxValue }), "Master Summon must boost every summon independently of Master Magic and preserve unlimited stock.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
