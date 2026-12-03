using System.Buffers.Binary;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeMegaAllTests
{
    public static void Run()
    {
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(directory))
        {
            Console.WriteLine("SKIP installed Mega All: MEMORIA_FF7_GAME_DIR unset.");
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(directory);
        using Ff7Session original = Ff7Session.NewGame(installation);
        IReadOnlyList<KernelSection> kernel = KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel).Path));
        IReadOnlyList<short> modifiers = Ff7PcExecutableData.Load(installation).NativeMateriaStatModifiers;
        SceneFormation formation = SceneArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path)).Single(candidate => candidate.FormationId == 300);
        Ff7BattleCommandResources commands = Ff7BattleCommandResources.Load(installation);
        using LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleArchive).Path);
        using LgpArchive magic = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.MagicArchive).Path);
        Ff7BattleAnimationResources animations = new(archive, Ff7PcExecutableData.LoadBattlePlacement(installation), magic, Ff7PcExecutableData.LoadBattleJumpDeltas(installation), Ff7PcExecutableData.LoadBattleHitmarks(installation), Ff7PcExecutableData.LoadBattleActorModelResources(installation));

        const byte fire = 0x1B;
        Ff7Progress equipped = Party(megaAll: true);
        Ff7Progress plain = Party(megaAll: false);
        Ff7BattleSession ready = Ready(equipped, animated: true);
        Ff7BattleCommandOption slash = Command(ready, Ff7BattleCommand.SlashAll);
        Check(slash is { AllTargets: true, SelectSingle: false, DefaultsToEnemies: true, GroupUses: 0 } && System.Numerics.BitOperations.PopCount(slash.ValidTargets) == 2, "Mega All must replace Attack with a fixed, all-enemy Slash-All action.");
        Check(ready.Commands(0).All(option => option.Command != Ff7BattleCommand.Attack), "The replaced Attack command must not remain in the native menu.");
        Check(ready.ReadCommandResistanceProfile(0, slash) == Ready(plain).ReadCommandResistanceProfile(0, Command(Ready(plain), Ff7BattleCommand.Attack)), "Slash-All must retain the resident's weapon element and status profile.");
        Check(!ready.Submit(0, Ff7BattleCommand.SlashAll, 0, (ushort)(slash.ValidTargets & -slash.ValidTargets)), "A fixed all-enemy command must reject a subset of its valid enemy targets.");
        Check(ready.Submit(0, Ff7BattleCommand.SlashAll, 0, slash.ValidTargets), "Slash-All must confirm using its actual all-enemy mask.");
        Ff7BattleActionState slashAction = Start(ready);
        Check(slashAction.Animation == 0x15, "Slash-All must dispatch the original installed model sequence.");
        Finish(ready);
        Check(ready.Actors.Where(actor => actor.Actor.Slot >= 4).All(actor => actor.Actor.HitPoints < actor.Actor.MaxHitPoints), "Slash-All must route the weapon hit to both selected enemy occurrences.");

        Ff7BattleSession scan = Ready(equipped);
        Ff7BattleCommandOption sense = Command(scan, Ff7BattleCommand.Sense);
        Check(sense.GroupUses == 1 && Command(scan, Ff7BattleCommand.Magic, fire).GroupUses == 1, "Rank one Mega All must grant one group use separately to Sense and Fire.");
        Check(Command(Ready(plain), Ff7BattleCommand.Sense).GroupUses == 0, "Sense in an unchanged loadout must remain single-target.");
        Check(scan.Submit(0, Ff7BattleCommand.Sense, 0, sense.ValidTargets, group: true), "Mega All must admit the original grouped Sense.");
        Start(scan);
        Finish(scan);
        Check(scan.LastSenseContacts.Count == 2 && scan.LastSenseContacts.Select(contact => contact.Slot).Distinct().Count() == 2, "One grouped Sense must publish both physical enemy scans.");
        Ff7BattleSnapshot snapshot = JsonSerializer.Deserialize<Ff7BattleSnapshot>(JsonSerializer.Serialize(ReadySnapshot(scan.Capture())))!;
        Ff7BattleSession restored = Create(equipped, snapshot);
        Ff7BattleCommandOption exhausted = Command(restored, Ff7BattleCommand.Sense);
        Check(exhausted.GroupUses == 0 && Command(restored, Ff7BattleCommand.Magic, fire).GroupUses == 1, "Cold restore must retain the exhausted command use and independent spell stock.");
        Check(!restored.Submit(0, Ff7BattleCommand.Sense, 0, exhausted.ValidTargets, group: true), "A spent command group use must not admit another grouped action.");
        Check(restored.Submit(0, Ff7BattleCommand.Sense, 0, (ushort)(exhausted.ValidTargets & -exhausted.ValidTargets)), "A spent Mega All group use must still permit an ordinary single target.");
        Start(restored);
        Finish(restored);
        Check(restored.LastSenseContacts.Count == 1, "A later single Sense must replace the grouped presentation with one scan.");

        Ff7BattleSession guest = new(formation, equipped, kernel, modifiers, 1, guestEquipmentSlots: new HashSet<int> { 0 });
        Check(guest.Actors.Single(actor => actor.Actor.Slot == 0).AllUses is null, "A genuine FFVIII guest must not initialize dormant FFVII Mega All uses.");
        Ff7SessionSave source = original.Capture();
        using Ff7Session menu = Ff7Session.Restore(installation, source with
        {
            Progress = equipped with { Inventory = [new(138, 1)] },
            Process = source.Process with { PlayerLocked = false, MenuDisabled = false, Movie = null }
        });
        Ff7CharacterSheetStats sheet = menu.ReadMenuCharacterStats(0) ?? throw new InvalidOperationException("The resident's Status sheet is unavailable.");
        Check(sheet.GroupTargeting.Contains(new(Ff7BattleCommand.SlashAll, 0, null)) && sheet.GroupTargeting.Contains(new(Ff7BattleCommand.Magic, fire, 1)) && sheet.GroupTargeting.Contains(new(Ff7BattleCommand.Sense, 0, 1)), "Status must show the same original replacement and per-action group stock as battle.");
        Ff7EquipmentPreview preview = menu.PreviewMenuEquipment(0, Ff7EquipmentSlot.Weapon, 138) ?? throw new InvalidOperationException("The slotless weapon preview is unavailable.");
        Check(preview.Stats.GroupTargeting.Count == 0 && preview.ReturnedMateria.Any(materia => materia.MateriaId == 12) && menu.ReadMenuCharacterStats(0)!.GroupTargeting.SequenceEqual(sheet.GroupTargeting), "Equip must preview the loss of Mega All targeting as it returns the materia to stock, with current Status untouched.");
        Console.WriteLine("PASS installed Mega All, Slash-All and independent grouped command/spell stock.");

        Ff7BattleSession Ready(Ff7Progress progress, bool animated = false)
        {
            return Create(progress, ReadySnapshot(Create(progress, animated: animated).Capture()), animated);
        }

        Ff7BattleSession Create(Ff7Progress progress, Ff7BattleSnapshot? snapshot = null, bool animated = false)
            => new(formation, progress, kernel, modifiers, 1, snapshot: snapshot, animations: animated ? animations : null, commandResources: commands);

        Ff7Progress Party(bool megaAll)
        {
            return original.Progress with
            {
                Party = [0, 255, 255],
                Characters = original.Progress.Characters.Select(character =>
                {
                    if (character.Id != 0)
                    {
                        return character;
                    }
                    byte[] record = character.NativeRecord.ToArray();
                    record[28] = 3;
                    record.AsSpan(64, 64).Fill(byte.MaxValue);
                    BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(64), megaAll ? 12u : uint.MaxValue);
                    BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(68), 49);
                    BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(72), 37);
                    return character with { NativeRecord = record };
                }).ToArray()
            };
        }
    }

    private static Ff7BattleSnapshot ReadySnapshot(Ff7BattleSnapshot snapshot)
    {
        return snapshot with
        {
            Actors = snapshot.Actors.Select(actor => actor.Actor.Slot == 0 ? actor with { AwaitingTurn = true, Gauge = ushort.MaxValue } : actor with
            {
                AwaitingTurn = false,
                Gauge = 0,
                Actor = actor.Actor with { HitPoints = 400, MaxHitPoints = 400, PhysicalEvasion = 0, Statuses = actor.Actor.Statuses | Ff7NativeBattleActionResolver.Sleep },
                Timers = Ff7NativeBattleStatusClock.Apply(default, 0, Ff7NativeBattleActionResolver.Sleep)
            }).ToArray()
        };
    }

    private static Ff7BattleCommandOption Command(Ff7BattleSession battle, Ff7BattleCommand command, ushort argument = 0)
        => battle.Commands(0).Single(option => option.Command == command && option.Argument == argument);

    private static Ff7BattleActionState Start(Ff7BattleSession battle)
    {
        for (int tick = 0; tick < 1600 && battle.Action is null; tick++)
        {
            battle.Advance();
        }
        return battle.Action ?? throw new InvalidOperationException("The selected Mega All action did not dispatch.");
    }

    private static void Finish(Ff7BattleSession battle)
    {
        for (int tick = 0; tick < 1600 && battle.Action is not null; tick++)
        {
            battle.Advance();
        }
        Check(battle.Action is null, "The selected Mega All action did not finish its original sequence.");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
