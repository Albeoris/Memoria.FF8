using System.Buffers.Binary;
using System.Text.Json;
using Memoria.FF7.Events;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeQuadraMagicTests
{
    public static void Run()
    {
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(directory))
        {
            Console.WriteLine("SKIP installed FFVII Quadra Magic: MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(directory);
        IReadOnlyList<KernelSection> kernel = KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel).Path));
        using Ff7Session source = Ff7Session.NewGame(installation);
        Ff7CharacterState cloud = source.Progress.Characters.Single(character => character.Id == 0);
        byte[] record = cloud.NativeRecord.ToArray();
        record[28] = 4;
        record.AsSpan(64, 64).Fill(byte.MaxValue);
        PutMateria(record, 0, 0x23);
        PutMateria(record, 1, 49);
        PutMateria(record, 2, 49);
        PutMateria(record, 3, 0x23, 40_000);
        PutMateria(record, 4, 23);
        PutMateria(record, 5, 49);
        PutMateria(record, 6, 0x23);
        PutMateria(record, 7, 75);
        RunCast(installation, source, cloud with { NativeRecord = record }, Ff7BattleCommand.Magic, 27, casts: 5, uses: 3, group: true);
        RunCast(installation, source, cloud with { NativeRecord = record }, Ff7BattleCommand.Summon, 0x39, casts: 4, uses: 1, group: false);

        PutMateria(record, 7, 89);
        IReadOnlyList<Ff7LinkedCommandEffect> links = Ff7NativeBattlePlayerStats.Create(cloud with { NativeRecord = record }, kernel, Ff7PcExecutableData.Load(installation).NativeMateriaStatModifiers).LinkedCommandEffects;
        Check(links.Any(entry => entry is { Command: 3, Argument: 0x47, QuadraMagicCasts: 4, QuadraMagicUses: 1 }), "The original direct summon link includes index 15, with separate repeat and contact counts.");
        Console.WriteLine("PASS installed FFVII Quadra Magic linking, casts, battle stock, and cold continuation");
    }

    private static void RunCast(Ff7Installation installation, Ff7Session source, Ff7CharacterState cloud, Ff7BattleCommand command, byte ability, int casts, int uses, bool group)
    {
        Ff7SessionSave initial = source.Capture();
        Ff7Progress progress = initial.Progress with
        {
            Party = [0, 255, 255],
            FullCombatEnabled = true,
            Characters = initial.Progress.Characters.Select(character => character.Id == 0 ? cloud : character).ToArray()
        };
        using Ff7Session entry = Ff7Session.Restore(installation, initial with { Progress = progress });
        entry.Host.StartEncounter(new FieldHostRequest(1L << 40, entry.Host.Process.Actors[0].Entity, 7, 0, new FieldBattleCommand(300)), 0);
        Ff7SessionSave captured = entry.Capture();
        Ff7BattleSnapshot snapshot = captured.Battle! with { Intro = null };
        Ff7BattleActorState caster = snapshot.Actors[0];
        snapshot.Actors[0] = caster with { AwaitingTurn = true, Gauge = ushort.MaxValue, Actor = caster.Actor with { MagicPoints = 999, MaxMagicPoints = 999 } };
        for (int index = 1; index < snapshot.Actors.Length; index++)
        {
            Ff7BattleActorState target = snapshot.Actors[index];
            snapshot.Actors[index] = target with { Actor = target.Actor with { HitPoints = 9999, MaxHitPoints = 9999 } };
        }
        using Ff7Session host = Ff7Session.Restore(installation, captured with { Battle = snapshot });
        Ff7BattleSession battle = host.Battle!;
        Ff7BattleCommandOption option = battle.Commands(0).Single(candidate => candidate.Command == command && candidate.Argument == ability);
        Check(option.QuadraMagicUses == uses && option.QuadraMagicCasts == casts && (!group || option.GroupUses == 1), "Quadra must add each support rank for the selected ability, while preserving its original All uses.");
        ushort selected = (ushort)(option.ValidTargets & -option.ValidTargets);
        Check(battle.Submit(0, command, ability, selected, group), "Quadra must use the ordinary command queue.");
        HashSet<int> shown = [];
        bool continued = false;
        for (int update = 0; update < 5600; update++)
        {
            battle.Advance(waitForCommand: true);
            if (battle.Action is { Applied: true, Command.QuadraMagic: { } series } && shown.Add(series.Remaining))
            {
                Ff7BattleActorState actor = battle.Actors[0];
                Check(actor.QuadraMagicUses?[ability] == uses - 1 && actor.Actor.MagicPoints == 999 - option.Cost, "Every Quadra cast must share one charge and one MP payment.");
                Check(group ? actor.AllUses?[ability] == 1 : actor.SummonUses?.ContainsKey(ability) != true, "Quadra must not spend an ordinary All or summon use.");
                if (!continued && series.Followup)
                {
                    using Ff7Session cold = Ff7Session.Restore(installation, JsonSerializer.Deserialize<Ff7SessionSave>(JsonSerializer.Serialize(host.Capture()))!);
                    battle.Advance(waitForCommand: true);
                    cold.Battle!.Advance(waitForCommand: true);
                    Check(JsonSerializer.Serialize(battle.Capture()) == JsonSerializer.Serialize(cold.Battle.Capture()), "Restoring a live Quadra command must retain the exact next combat and presentation update.");
                    continued = true;
                }
            }
            if (shown.Count != 0 && battle.Action is null)
            {
                break;
            }
        }
        Check(shown.SetEquals(Enumerable.Range(1, casts)) && continued && battle.Action is null, $"The queued quadra action must present {casts} separate casts and finish. Observed={string.Join(", ", shown.Order())}.");
    }

    private static void PutMateria(byte[] character, int slot, byte id, uint abilityPoints = 0)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(character.AsSpan(64 + slot * 4), abilityPoints << 8 | id);
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
