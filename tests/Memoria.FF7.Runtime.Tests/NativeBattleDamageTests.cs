using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeBattleDamageTests
{
    public static void Run()
    {
        PhysicalRolls();
        PhysicalStatusOnly();
        WardAccuracy();
        SpecialPhysicalFormulas();
        InstalledSpecialPhysicalFormulas();
        NativeBattleDamageCatalogTests.Run();
        StatusAffinities();
        StatusChance();
        DiceRolls();
        InstalledLimitContacts();
        InstalledOpeningAttacks();
        InstalledAireTamStorm();
        InstalledLevelDeath();
        GuestDamageBounds();
        GuestPartialElementDefense();
    }

    internal static void DiceRolls()
    {
        byte[] kernel = new byte[3988];
        byte[] indices = [0, 16, 32, 48, 64, 80, 96, 112];
        byte[] rolls = [0, 43, 86, 86, 86, 255];
        for (int i = 0; i < rolls.Length; i++)
        {
            kernel[0xE1C + indices[i + 1] + (i == 0 ? 1 : 0)] = rolls[i];
        }
        Ff7BattleDamageAction action = new(0x68, 255, 255);
        foreach ((ushort level, int dice, int damage) in new (ushort, int, int)[] { (1, 2, 300), (29, 2, 300), (30, 3, 600), (40, 4, 1800), (50, 5, 3600), (60, 6, 5400), (99, 6, 5400) })
        {
            Ff7BattleRng random = new(kernel, new(indices));
            Ff7BattleDamageActor stats = new(level, 10, 10, 0, 0, 0, 0, 0, 0);
            Ff7BattleDamageResult hit = Ff7NativeBattleDamage.Resolve(stats, stats, action, random);
            uint faces = 0xFF522210u | (uint.MaxValue << (dice * 4));
            Check(hit == new Ff7BattleDamageResult(false, false, damage) { DiceFaces = faces }, $"Dice must preserve each face and multiply the sum by the largest multiplicity at level {level}.");
            Ff7BattleRngState after = random.Capture();
            Check(after.WordCounter == 2 && after.Stream == dice + 1 && after.Indices[0] == 4 && after.Indices[1] == 18 && Enumerable.Range(2, 6).All(index => after.Indices[index] == indices[index] + (index <= dice ? 1 : 0)), "Dice must rotate the RNG stream once per face after physical accuracy and critical.");
        }
    }

    private static void InstalledLimitContacts()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(root);
        IReadOnlyList<Ff7BattleAttack> limits = Ff7PcExecutableData.LoadBattleLimits(installation);
        Ff7BattleDamageActor stats = new(30, 100, 100, 0, 0, 0, 0, 0, 0);
        Ff7BattleActionVitals source = new(100, 1000, 10, 100, 0);
        Ff7BattleActionVitals target = new(100, 1000, 30, 100, 0);
        Ff7BattleActionReceipt Contact(int id, Ff7BattleActionVitals victim)
        {
            Ff7BattleAttack record = limits[id - 0x80];
            return Ff7NativeBattleActionResolver.Resolve(stats, source, stats, victim, Ff7BattleDamageAction.FromAttack(record), record, new(new byte[3988], new(new byte[8])));
        }
        Check(Contact(0x93, target with { Hp = 0, Statuses = 1 }) is { NativeResultMarker: -3, RemovedStatuses: 1, Target: { Hp: 1000, Mp: 100, Statuses: 0 } }, "Pulse of Life must revive and restore both pools in a single contact.");
        Check(Contact(0x94, target) is { NativeResultMarker: -3, AddedStatuses: Ff7NativeBattleStatuses.Peerless, Target: { Hp: 1000, Mp: 100 } }, "Great Gospel must combine full recovery and Peerless.");
        Check(Contact(0x94, target with { StatusImmunities = Ff7NativeBattleStatuses.Peerless }) is { NativeResultMarker: -3, AddedStatuses: 0, Target: { Hp: 1000, Mp: 100 } }, "Status immunity must not suppress the recovery component.");
        foreach (int id in new[] { 0x9D, 0xA5 })
        {
            Check(Contact(id, target) is { Source: { Hp: 130, Mp: 40 }, Target: { Hp: 0, Mp: 30 } }, "Dual absorption must credit MP first and cap the HP credit by that same amount.");
            Check(Contact(id, target with { Hp = 8 }) is { Source: { Hp: 108, Mp: 40 } }, "Dual absorption must apply the old HP limit only to HP.");
            Check(Contact(id, target with { Mp = 0 }).Source == source, "A victim without MP cannot supply either dual-absorption credit.");
        }
        Check(Contact(0xAA, target).Damage.Damage == 900, "The original Dice record must use three dice at level 30.");
    }

    private static void PhysicalStatusOnly()
    {
        Ff7BattleDamageActor stats = new(20, 32, 32, 0, 0, 0, 0, 0, 0);
        Ff7BattleActionVitals vitals = new(200, 200, 50, 50, 0);
        Ff7BattleAttack record = new(48, 0, 0, 0, 0, 0, 0, 7, 0, 0xB0, 16, 0, 63, byte.MaxValue, 0, 1, 0, 0xFFFB);
        Ff7BattleDamageAction action = Ff7BattleDamageAction.FromAttack(record);
        byte[] kernel = new byte[3988];
        foreach (byte high in new byte[] { 121, 122 })
        {
            kernel[0xE1E] = high;
            Ff7BattleRng random = new(kernel, new(new byte[8]));
            Ff7BattleActionReceipt receipt = Ff7NativeBattleActionResolver.Resolve(stats, vitals, stats, vitals, action, record, random);
            bool missed = high == 122;
            Check(receipt.Damage == new Ff7BattleDamageResult(missed, false, 0) && receipt.AddedStatuses == (missed ? 0u : 1u) && receipt.SuppressNumericPopup, "A physical status-only contact must use strict weapon accuracy without producing numeric damage.");
            Check(random.Capture() is { Stream: 0, WordCounter: 1 } && random.Capture().Indices[0] == 3, "Physical status-only contact consumes luck and accuracy but neither critical nor variance.");
        }
        Ff7BattleActionReceipt immune = Ff7NativeBattleActionResolver.Resolve(stats, vitals, stats, vitals with { StatusImmunities = 1, Statuses = 4 }, action, record, new(kernel, new(new byte[8])));
        Check(immune.AddedStatuses == 0 && immune.RemovedStatuses == 4 && !immune.Damage.Missed, "A sleeping target must still wake on a successful physical contact protected from Death.");
        Ff7BattleRng randomHit = new(kernel, new(new byte[8]));
        Ff7BattleAttack ordinary = record with { Accuracy = 255, DamageCalculation = 0x11, Power = 0 };
        Ff7BattleActionReceipt zeroPower = Ff7NativeBattleActionResolver.Resolve(stats, vitals, stats, vitals, Ff7BattleDamageAction.FromAttack(ordinary), ordinary, randomHit);
        Check(zeroPower.AddedStatuses == 1 && zeroPower.Damage.Damage == 0 && randomHit.Capture() is { WordCounter: 2, Stream: 1 } && randomHit.Capture().Indices[1] == 1, "A zero-power physical attack retains the critical callback and skips damage variance.");
    }

    private static void StatusChance()
    {
        Ff7BattleDamageActor stats = new(20, 32, 32, 0, 0, 0, 0, 0, 0);
        Ff7BattleActionVitals vitals = new(100, 100, 50, 50, 0);
        Ff7BattleAttack record = new(255, 0, 0, 0, 0, 0, 0, 3, 0, 0x50, 0, 0, 10, byte.MaxValue, 0, Ff7NativeBattleActionResolver.Sleep, 0, ushort.MaxValue);
        Ff7BattleDamageAction action = Ff7BattleDamageAction.FromAttack(record);
        byte[] kernel = new byte[3988];
        kernel[0xE1C] = 100;
        Ff7BattleRng Random() => new(kernel, new(new byte[8]));
        Ff7BattleActionReceipt Contact(Ff7BattleDamageAction attack, Ff7BattleAttack status, Ff7BattleRng random, bool enemy = false, uint statuses = 0)
        {
            return Ff7NativeBattleActionResolver.Resolve(stats, vitals, stats with { IsEnemy = enemy }, vitals with { Statuses = statuses }, attack, status, random);
        }
        Check(Contact(action, record, Random()).AddedStatuses == 0 && Contact(action with { MpTurboLevel = 1 }, record, Random()).AddedStatuses != 0, "MP Turbo must raise status chance before the strict status roll.");
        kernel[0xE1C] = 75;
        Check(Contact(action with { QuadraMagic = true }, record, Random()).AddedStatuses == 0, "Quadra Magic must halve non-guaranteed status chance.");
        Check(Contact(action with { Split = true }, record, Random()).AddedStatuses == 0 && Contact(action with { Split = true }, record with { TargetFlags = 7 }, Random()).AddedStatuses != 0, "Only a selectable group incurs the status chance split penalty.");
        kernel[0xE1C] = 255;
        foreach (uint mask in new[] { Ff7NativeBattleStatuses.Haste, Ff7NativeBattleStatuses.Shield, Ff7NativeBattleStatuses.Berserk })
        {
            Ff7BattleRng random = Random();
            Ff7BattleAttack special = record with { StatusMask = mask };
            Check(Contact(action, special, random).AddedStatuses == mask && random.Capture().Indices[0] == 0, "A guaranteed party status must skip the chance byte.");
            Check(Contact(action, special, random, enemy: true).AddedStatuses == 0 && random.Capture().Indices[0] == 1, "The same status against an enemy must roll its recorded chance.");
        }
        Ff7BattleAttack small = record with { StatusChange = 0x8A, StatusMask = Ff7NativeBattleStatuses.Small };
        Ff7BattleRng toggle = Random();
        Check(Contact(action, small, toggle, statuses: Ff7NativeBattleStatuses.Small).RemovedStatuses == Ff7NativeBattleStatuses.Small && toggle.Capture().Indices[0] == 0, "Toggling away Small must skip the status chance byte.");
    }

    private static void StatusAffinities()
    {
        const uint poison = Ff7NativeBattleActionResolver.Poison;
        const uint sleep = Ff7NativeBattleActionResolver.Sleep;
        Ff7BattleDamageActor stats = new(20, 32, 32, 0, 0, 0, 0, 0, 0);
        Ff7BattleActionVitals source = new(200, 200, 100, 100, 0);
        Ff7BattleActionVitals target = new(100, 200, 10, 100, poison);
        Ff7BattleAttack record = new(255, 0, 0, 0, 0, 0, 0, 3, 0, 0x26, 1, 0, 63, byte.MaxValue, 0, poison, 0x10, ushort.MaxValue);
        Ff7BattleActionReceipt Contact(Ff7BattleAttack attack, Ff7BattleDamageAffinity affinity, Ff7BattleActionVitals victim, byte roll = 0)
        {
            byte[] kernel = new byte[3988];
            kernel[0xE1C] = roll;
            Ff7BattleDamageAction action = Ff7BattleDamageAction.FromAttack(attack) with { Affinity = affinity };
            return Ff7NativeBattleActionResolver.Resolve(stats, source, stats, victim, action, attack, new(kernel, new(new byte[8])));
        }
        Ff7BattleActionReceipt absorbed = Contact(record, Ff7BattleDamageAffinity.Absorb, target);
        Check(absorbed.Target is { Hp: 120, Statuses: 0 } && absorbed.RemovedStatuses == poison, "Absorbing a Poison attack must reverse both the damage sign and the pending add operation.");
        Ff7BattleActionReceipt nullified = Contact(record, Ff7BattleDamageAffinity.Nullify, target with { Statuses = 0 });
        Check(nullified.Damage.Missed && nullified.Target is { Hp: 100, Statuses: 0 }, "A nullified elemental action must discard any pending status.");
        Ff7BattleActionReceipt ignored = Contact(record with { SpecialFlags = 0xFF7F }, Ff7BattleDamageAffinity.Nullify, target with { Statuses = 0 });
        Check(!ignored.Damage.Missed && ignored.Target is { Hp: 80, Statuses: poison }, "An ignore-affinity action must retain its status and damage.");
        Ff7BattleActionReceipt wake = Contact(record with { DamageCalculation = 0x11, StatusChange = 255 }, Ff7BattleDamageAffinity.Nullify, target with { Statuses = sleep });
        Check(!wake.Damage.Missed && wake.Damage.Damage == 0 && wake.Target.Statuses == sleep, "Nullified physical contact must clear a staged wake without creating a status miss.");
        Ff7BattleActionReceipt earth = Contact(record with { Elements = 8, StatusChange = 255 }, Ff7BattleDamageAffinity.Nullify, target);
        Check(earth.Damage.Missed && earth.Target == target, "A nullified Earth contact is a miss even without pending statuses.");
        Ff7BattleAttack revive = record with { DamageCalculation = 0x24, Elements = 0x200, StatusChange = 127, StatusMask = 1, Power = 8, SpecialFlags = 0xFCFD };
        Ff7BattleActionReceipt killed = Contact(revive, Ff7BattleDamageAffinity.Absorb, target with { StatusImmunities = 1 }, 63);
        Check(killed.NativeResultMarker == -2 && (killed.AddedStatuses & 1) != 0, "An absorbed revival must turn into a forced Death below the power threshold.");
        Ff7BattleActionReceipt survived = Contact(revive, Ff7BattleDamageAffinity.Absorb, target, 64);
        Check(survived.Damage.Missed && survived.Target == target, "A roll equal to absorbed revival power must cancel the entire contact.");
        Ff7BattleActionReceipt restored = Contact(record with { StatusMask = 1, DamageCalculation = 0x22, Power = 0 }, Ff7BattleDamageAffinity.Absorb, target);
        Check(restored.NativeResultMarker == -3 && restored.Target is { Hp: 200, Mp: 100, Statuses: poison }, "An absorbed Death proposal must restore both pools.");
    }

    private static void SpecialPhysicalFormulas()
    {
        Ff7BattleDamageActor source = new(20, 32, 32, 0, 0, 0, 0, 0, 0) { CurrentHitPoints = 420, MaximumHitPoints = 1000 };
        Ff7BattleDamageActor target = source with { Kills = 48, EquippedMateriaCount = 3, CurrentHitPoints = 100 };
        Ff7BattleRng Random() => new(new byte[3988], new(new byte[8]));
        foreach ((byte formula, int expected) in new (byte, int)[] { (0x60, 420), (0x61, 580), (0x69, 300), (0x6A, 99), (0x6B, 212), (0x6C, 480), (0x6D, 3333) })
        {
            Ff7BattleDamageAction action = Ff7NativeBattleDamage.BindBattleOperands(new(formula, 255, 100), 420, 1000, 300, 2 * 3600 + 12 * 60 + 59);
            Ff7BattleRng random = Random();
            Ff7BattleDamageResult hit = Ff7NativeBattleDamage.Resolve(source with { CurrentHitPoints = 840 }, target, action, random);
            Check(hit == new Ff7BattleDamageResult(false, false, expected), $"Special physical formula {formula:X2} lost its original source or target operands.");
            Check(random.Capture() is { WordCounter: 2, Stream: 1 } && random.Capture().Indices.SequenceEqual(new byte[] { 4, 1, 0, 0, 0, 0, 0, 0 }), $"Formula {formula:X2} must use physical accuracy and critical without variance.");
            random = Random();
            Ff7BattleDamageResult miss = Ff7NativeBattleDamage.Resolve(source with { IsEnemy = true }, target with { Luck = 255 }, action, random);
            Check(miss.Missed && random.Capture() is { WordCounter: 1, Stream: 0 } && random.Capture().Indices[0] == 3, $"A physical miss for formula {formula:X2} must skip the critical roll.");
        }
        Check(Ff7NativeBattleDamage.Resolve(source with { CurrentHitPoints = 65537, MaximumHitPoints = 65537 }, target, new(0x60, 255, 255), Random()).Damage == 1, "The source HP operand must read the low word.");
        Check(Ff7NativeBattleDamage.Resolve(source, target with { IsEnemy = true }, new(0x6C, 255, 255), Random()).Damage == 0, "A target outside the party has no player kill count.");
        Check(Ff7NativeBattleDamage.Resolve(source, target with { Kills = 1000 }, new(0x6C, 255, 255), Random()).Damage == 9999, "Damage from the kill counter must respect the native HP cap.");
        foreach (byte formula in new byte[] { 0x04, 0x23, 0x24, 0x83 })
        {
            Ff7BattleDamageAction fraction = new(formula, 16, formula == 0x83 ? (byte)4 : byte.MaxValue, Split: true);
            int amount = formula is 0x04 or 0x24 ? 500 : 50;
            Check(Ff7NativeBattleDamage.Resolve(source, target, fraction, Random()).Damage == amount, "An ordinary group must retain the current or maximum HP fraction.");
            Check(Ff7NativeBattleDamage.Resolve(source, target, fraction with { QuadraMagic = true }, Random()).Damage == amount / 2, "The native repeat counter must halve each fraction before affinity.");
        }
    }

    private static void InstalledSpecialPhysicalFormulas()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(root);
        IReadOnlyList<KernelSection> kernel = KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel).Path));
        Ff7BattleAttack Read(int id) => Ff7BattleAttack.Read(kernel[1].Data.Span.Slice(id * Ff7BattleAttack.RecordSize, Ff7BattleAttack.RecordSize));
        Ff7BattleAttack wind = Read(0x4B);
        Ff7BattleAttack missing = Read(0x58);
        Ff7BattleAttack punch = Read(0x59);
        Ff7BattleAttack escapes = Read(0x5A);
        Check(wind.DamageCalculation == 0x60 && missing.DamageCalculation == 0x61 && punch.AdditionalEffect == 9 && escapes.DamageCalculation == 0x69, "Original Enemy Skill operands changed.");
        Ff7BattleDamageActor stats = new(20, 32, 32, 0, 0, 0, 0, 0, 0);
        Ff7BattleActionVitals source = new(420, 1000, 120, 120, 0);
        Ff7BattleActionVitals target = new(100, 1000, 100, 100, Ff7NativeBattleActionResolver.Poison | Ff7NativeBattleActionResolver.Sleep);
        Ff7BattleActionReceipt Contact(Ff7BattleAttack record, Ff7BattleDamageActor recipient)
        {
            Ff7BattleDamageAction action = Ff7NativeBattleDamage.BindBattleOperands(Ff7BattleDamageAction.FromAttack(record), source.Hp, source.MaxHp, 300, 0);
            return Ff7NativeBattleActionResolver.Resolve(stats, source, recipient, target, action, record, new(kernel[2].Data.Span, Ff7BattleRng.BeginBattle()));
        }
        Check(Contact(wind, stats).Target is { Hp: 520, Statuses: 0 }, "White Wind must heal by the caster's HP and clear the original status mask.");
        Check(Contact(missing, stats).Damage.Damage == 580 && Contact(escapes, stats).Damage.Damage == 300, "The native HP deficit and escape count must reach their contact.");
        int ordinary = Contact(punch with { AdditionalEffect = byte.MaxValue }, stats).Damage.Damage;
        Check(ordinary > 0 && Contact(punch, stats).Damage.Damage == ordinary * 8 && Contact(punch, stats with { Level = 21 }).Damage.Damage == ordinary, "The equal-level bonus must multiply the rolled physical damage only on a level match.");
        IReadOnlyList<SceneFormation> scenes = SceneArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path));
        using Ff7Session basis = Ff7Session.NewGame(installation);
        Ff7CharacterState[] members = basis.Progress.Characters.ToArray();
        members[0] = members[0] with { NativeRecord = members[0].NativeRecord.ToArray() };
        members[0].NativeRecord[0x24] = 15;
        members[0].NativeRecord[0x25] = 0;
        Ff7Progress progress = basis.Progress with { Party = [0, 255, 255], Characters = members, Clock = new(3719) };
        IReadOnlyList<short> modifiers = Ff7PcExecutableData.Load(installation).NativeMateriaStatModifiers;
        foreach ((int formation, int id, int expected) in new[] { (738, 726, 101), (872, 830, 150) })
        {
            Ff7BattleSession Start(Ff7BattleSnapshot? snapshot = null) => new(scenes[formation], progress, kernel, modifiers, 1, snapshot: snapshot, installation: installation);
            Ff7BattleSession original = Start();
            SceneBattleEnemy caster = original.Data.Enemies.Single(enemy => enemy.Attacks.Any(attack => attack.AttackId == id));
            SceneBattleAttack attack = original.Data.Attacks.Single(attack => attack.Id == id);
            Ff7BattleQueuedCommand command = new(2, caster.FormationSlot + 4, 0x20, checked((ushort)attack.Slot), 1, attack.Id);
            Ff7BattleSnapshot opening = original.Capture();
            Ff7BattleSession battle = Start(opening with { Queue = Ff7BattleCommandQueue.Enqueue(opening.Queue, command) });
            for (int tick = 0; tick < 120 && battle.LastHit is null; tick++)
            {
                battle.Advance(waitForCommand: true);
            }
            Check(battle.LastHit is { Source: >= 4, Target: 0 } hit && hit.AttackId == id && hit.Damage.Damage == expected, $"Installed formation {formation} failed to use the clock or target's kill counter after queue restoration. Last contact {battle.LastHit}.");
        }
    }

    private static void WardAccuracy()
    {
        Ff7BattleDamageActor source = new(20, 30, 30, 0, 0, 0, 0, 0, 0);
        Ff7BattleDamageActor target = source with { MagicEvade = 100, Evade = 100, Statuses = Ff7NativeBattleStatuses.Shield };
        Ff7BattleDamageAction spell = new(0x22, 16, 50) { NativeElements = 1 };
        Ff7BattleRng Random() => new(new byte[3988], new(new byte[8]));
        Ff7BattleRng random = Random();
        Check(Ff7NativeBattleDamage.Resolve(source, target, spell, random) is { Missed: false, Damage: < 0 }, "Shield absorption must guarantee a spell hit before magic evasion.");
        Check(random.Capture().Indices[0] == 3, "Guaranteed magic hits still consume evasion, accuracy and variance bytes.");
        Check(Ff7NativeBattleDamage.Resolve(source, target, spell with { IsItem = true }, Random()).Missed, "Shield does not guarantee a hit for an item.");
        Check(Ff7NativeBattleDamage.Resolve(source, target, spell with { IgnoreNativeAffinity = true, Affinity = Ff7BattleDamageAffinity.Absorb }, Random()).Missed, "Ignoring affinity must also bypass the hit guarantee.");
        Ff7BattleDamageAction physical = new(0x11, 16, 50) { NativeElements = 0x800 };
        Check(Ff7NativeBattleDamage.Resolve(source, target, physical, Random()) is { Missed: false, Damage: 0 }, "Shield nullification must precede physical accuracy.");
        Check(Ff7NativeBattleDamage.Resolve(source, target, physical with { NativeElements = 0 }, Random()).Missed, "An unrelated element must retain ordinary physical accuracy.");

        target = target with { Statuses = Ff7NativeBattleStatuses.Reflect };
        Ff7BattleAttack record = new(50, 0, 0, 0, 0, 0, 0, 3, 0, 0x22, 16, 0, byte.MaxValue, byte.MaxValue, 0, 0, 1, 0xFDFF);
        spell = Ff7BattleDamageAction.FromAttack(record);
        random = Random();
        Check(!Ff7NativeBattleDamage.Resolve(source, target, spell, random).Missed && random.Capture().Indices[0] == 3, "Reflectable magic must reach the reflector even at full magic evasion and still consume all preliminary rolls.");
        Check(Ff7NativeBattleDamage.Resolve(source, target, Ff7BattleDamageAction.FromAttack(record with { SpecialFlags = ushort.MaxValue }), Random()).Missed, "Unreflectable magic must retain ordinary evasion.");
    }

    public static void InstalledAdrenaline()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            return;
        }

        Ff7Installation installation = Ff7Installation.Discover(root);
        IReadOnlyList<KernelSection> kernel = KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel).Path));
        SceneBattleData data = SceneBattleData.Read(SceneArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path))[900]);
        Ff7BattleAttack record = data.Attacks.Single(attack => attack.Id == 0x349).Data;
        const uint haste = Ff7NativeBattleStatuses.Haste;
        const uint slow = Ff7NativeBattleActionResolver.Slow;
        const uint barrier = Ff7NativeBattleStatuses.Barrier;
        Check(record is { DamageCalculation: 0x50, Power: 0, StatusChange: 63, StatusMask: 0x00010100, AdditionalEffect: byte.MaxValue, SpecialFlags: 0xFF7F }, "The installed Adrenaline record changed.");
        Ff7BattleDamageActor actor = Ff7NativeBattleDamage.FromEnemy(data.Enemies[0]);
        Ff7BattleActionVitals vitals = new(10000, 10000, 100, 100, slow, slow);
        Ff7BattleDamageAction action = Ff7BattleDamageAction.FromAttack(record);
        Ff7BattleRngState seed = Ff7BattleRng.BeginBattle();
        Ff7BattleRng random = new(kernel[2].Data.Span, seed);
        Ff7BattleActionReceipt applied = Ff7NativeBattleActionResolver.Resolve(actor, vitals, actor, vitals, action, record, random, sameActor: true);
        Check(applied.Target.Statuses == (haste | barrier) && applied.RemovedStatuses == slow && applied.Target.Hp == vitals.Hp, "Adrenaline must bypass ordinary immunity, apply both statuses, and clear Slow without dealing damage.");
        Check(Ff7NativeBattleStatusClock.Apply(default, vitals.Statuses, applied.Target.Statuses).Barrier == 127, "Adrenaline must initialize the native Barrier timer.");

        Ff7BattleActionReceipt immune = Ff7NativeBattleActionResolver.Resolve(actor, vitals, actor, vitals, action, record with { SpecialFlags = ushort.MaxValue }, random, sameActor: true);
        Check(immune.Target.Statuses == (slow | barrier) && immune.RemovedStatuses == 0, "Ordinary immunity to one time status must preserve the opposite status and still admit Barrier.");
        Check(JsonSerializer.Serialize(random.Capture()) == JsonSerializer.Serialize(seed), "Adrenaline must not advance the native damage or status RNG.");
    }

    public static void InstalledSaferAttacks()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            return;
        }

        Ff7Installation installation = Ff7Installation.Discover(root);
        SceneBattleData data = SceneBattleData.Read(SceneArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path))[924]);
        Ff7BattleAttack paleHorse = data.Attacks.Single(attack => attack.Id == 0x3BD).Data;
        Ff7BattleAttack petrify = data.Attacks.Single(attack => attack.Id == 0x030).Data;
        Ff7BattleAttack angel = data.Attacks.Single(attack => attack.Id == 0x3AE).Data;
        Check(paleHorse is { DamageCalculation: 0x22, StatusMask: 0x1810 } && petrify.StatusMask == 0x4000 && angel is { DamageCalculation: 0x6A, StatusChange: byte.MaxValue, AdditionalEffect: byte.MaxValue }, "The installed Safer Sephiroth attack records changed.");

        Ff7BattleDamageActor safer = Ff7NativeBattleDamage.FromEnemy(data.Enemies[0]);
        Ff7BattleDamageActor player = new(1, 50, 0, 0, 0, 0, 0, 0, 0);
        Ff7BattleActionVitals source = new(80000, 80000, 100, 100, 0);
        Ff7BattleActionVitals target = new(5000, 9999, 99, 100, 0);
        byte[] rngTable = new byte[3988];
        Ff7BattleRng NewRandom() => new(rngTable, new(new byte[8]));
        Ff7BattleActionReceipt horse = Ff7NativeBattleActionResolver.Resolve(safer, source, player, target, Ff7BattleDamageAction.FromAttack(paleHorse), paleHorse, NewRandom());
        Check(horse.AddedStatuses == 0x1810 && horse.Damage.Damage > 0, "Pale Horse must admit Sadness, Frog and Small together.");
        Ff7BattleActionReceipt broken = Ff7NativeBattleActionResolver.Resolve(safer, source, player, target with { Hp = target.MaxHp }, Ff7BattleDamageAction.FromAttack(petrify), petrify, NewRandom());
        Check(broken.AddedStatuses == 0x4000 && !Ff7NativeBattleStatuses.IsBattleParticipant(broken.Target.Statuses, 0), $"Break must apply the existing native Petrify condition. Record {petrify}; result {broken}.");

        Ff7BattleDamageAction action = Ff7BattleDamageAction.FromAttack(angel);
        Ff7BattleRng random = NewRandom();
        Ff7BattleRng expected = NewRandom();
        expected.NextByte();
        expected.NextWord();
        expected.NextWord();
        Ff7BattleActionReceipt hit = Ff7NativeBattleActionResolver.Resolve(safer with { Luck = 40 }, source, player, target with { Statuses = Ff7NativeBattleActionResolver.Sleep }, action, angel, random);
        Check(hit.Damage == new Ff7BattleDamageResult(false, true, 4999) && hit.Target.Hp == 1 && hit.RemovedStatuses == Ff7NativeBattleActionResolver.Sleep, "Heartless Angel must retain the physical critical and wake results while leaving exactly 1 HP.");
        Check(JsonSerializer.Serialize(random.Capture()) == JsonSerializer.Serialize(expected.Capture()), "A landed Heartless Angel must consume the physical setup, accuracy and critical draws and no variance.");
        Ff7BattleActionReceipt alreadyAtOne = Ff7NativeBattleActionResolver.Resolve(safer with { Luck = 40 }, source, player, target with { Hp = 1 }, action, angel, NewRandom());
        Check(alreadyAtOne.Damage.Damage == 0 && alreadyAtOne.Target.Hp == 1, "Heartless Angel must deal zero HP damage to its target at 1 HP.");

        random = NewRandom();
        expected = NewRandom();
        expected.NextByte();
        expected.NextWord();
        Ff7BattleActionReceipt missed = Ff7NativeBattleActionResolver.Resolve(safer with { Luck = 0 }, source, player with { Luck = byte.MaxValue }, target, action, angel, random);
        Check(missed.Damage.Missed && missed.Target == target && JsonSerializer.Serialize(random.Capture()) == JsonSerializer.Serialize(expected.Capture()), "Physical luck evasion must discard Heartless Angel and skip its critical draw.");
    }

    private static void PhysicalRolls()
    {
        byte[] kernel = new byte[3988];
        kernel[0xE1C] = 255;
        kernel[0xE1D] = 255;
        kernel[0xE1E] = 255;
        Ff7BattleDamageActor attacker = new(4, 32, 0, 0, 4, 0, 0, 0, 0);
        Ff7BattleDamageActor target = new(4, 0, 0, 0, 0, 0, 0, 0, 0, IsEnemy: true);
        Ff7BattleDamageAction action = new(0x11, 16, 100);
        Ff7BattleRng random = new(kernel, new(new byte[8]));
        Check(Ff7NativeBattleDamage.Resolve(attacker, target, action, random) == new Ff7BattleDamageResult(true, false, 0), "A native physical hit roll equal to accuracy must miss.");
        Check(random.Capture() is { WordCounter: 1, Stream: 0 } && random.Capture().Indices[0] == 4, "A physical miss consumes damage variance and skips critical randomness.");

        kernel[0xE1D] = 0;
        kernel[0xE1E] = 0;
        byte[] indices = [0, 6, 0, 0, 0, 0, 0, 0];
        random = new(kernel, new(indices));
        Check(Ff7NativeBattleDamage.Resolve(attacker, target, action, random) == new Ff7BattleDamageResult(false, true, 67), "A native critical roll equal to its threshold must double base damage before variance.");
        Check(random.Capture() is { WordCounter: 2, Stream: 1 } && random.Capture().Indices.SequenceEqual(new byte[] { 4, 8, 0, 0, 0, 0, 0, 0 }), "A native physical critical changed byte and word ownership.");

        Ff7BattleRng restored = new(kernel, JsonSerializer.Deserialize<Ff7BattleRngState>(JsonSerializer.Serialize(random.Capture()))!);
        Check(Ff7NativeBattleDamage.Resolve(attacker, target, action, random) == Ff7NativeBattleDamage.Resolve(attacker, target, action, restored), "The next damage result changed after restoring native RNG state.");
        Check(JsonSerializer.Serialize(random.Capture()) == JsonSerializer.Serialize(restored.Capture()), "The next damage result advanced a different RNG stream after restoration.");
    }

    private static void InstalledOpeningAttacks()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            return;
        }

        Ff7Installation installation = Ff7Installation.Discover(root);
        IReadOnlyList<KernelSection> kernel = KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel).Path));
        IReadOnlyList<short> materiaModifiers = Ff7PcExecutableData.Load(installation).NativeMateriaStatModifiers;
        KernelInitialData initial = KernelInitialData.Read(kernel[3].Data.Span);
        Ff7CharacterState[] initialParty = initial.Characters.Take(3).Select(character => new Ff7CharacterState(character.Id, "", character.Level, character.Experience, character.CurrentHp, character.CurrentMp, character.Raw.ToArray())).ToArray();
        Ff7BattlePlayerStats[] party = initialParty.Select(character => Ff7NativeBattlePlayerStats.Create(character, kernel, materiaModifiers)).ToArray();

        Ff7BattlePlayerStats cloud = party[0];
        Check(cloud == new Ff7BattlePlayerStats(new(6, 36, 23, 6, 14, 0, 0, 24, 17) { EquippedMateriaCount = 2 }, new(0x11, 16, 96, CanBeBlinded: true) { NativePhysicalCategory = true, NativeElements = 0x400 }, 0x23, 0x400) { AttackFlags = 0xFFFB, Strength = 18, Equipment = new() { AttackElements = 0x400 } }, $"Original Cloud actor and weapon projection changed: {cloud}.");
        Check(party[1] == new Ff7BattlePlayerStats(new(1, 29, 11, 5, 13, 0, 0, 21, 9), new(0x11, 16, 97, LongRange: true, CanBeBlinded: true) { NativePhysicalCategory = true, NativeElements = 0x2000 }, 0x03, 0x2000) { AttackFlags = 0xFFFB, Strength = 15, Equipment = new() { AttackElements = 0x2000 } }, $"Original Barret actor and weapon projection changed: {party[1]}.");
        Check(party[2] == new Ff7BattlePlayerStats(new(1, 24, 11, 7, 14, 0, 0, 19, 10, CriticalBonus: 2), new(0x11, 16, 99, CanBeBlinded: true) { NativePhysicalCategory = true, NativeElements = 0x800 }, 0x23, 0x800) { AttackFlags = 0xFFFB, Strength = 11, Equipment = new() { AttackElements = 0x800 } }, $"Original Tifa actor and weapon projection changed: {party[2]}.");

        IReadOnlyList<SceneFormation> formations = SceneArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path));
        using Ff7Session original = Ff7Session.NewGame(installation);
        Ff7Progress progress = original.Progress with { Party = [0, 1, 255] };
        Ff7BattleSession battle = new(formations[324], progress, kernel, materiaModifiers, 1);
        Ff7BattleAiActor cloudVitals = battle.Actors.Single(row => row.Actor.Slot == 0).Actor;
        Ff7BattleAiActor barretVitals = battle.Actors.Single(row => row.Actor.Slot == 1).Actor;
        Check(cloudVitals is { HitPoints: 302, MaxHitPoints: 302, MagicPoints: 54, MaxMagicPoints: 56 } && barretVitals is { HitPoints: 222, MaxHitPoints: 222, MagicPoints: 15, MaxMagicPoints: 15 }, "Original battle entry must refresh and clamp party HP/MP from equipped base stats, without filling the adjusted MP cap.");
        Ff7BattleSnapshot saved = battle.Capture();
        saved.Actors[0] = saved.Actors[0] with { Actor = cloudVitals with { HitPoints = 201, MagicPoints = 45 } };
        Ff7BattleSession cold = new(formations[324], progress, kernel, materiaModifiers, 1, snapshot: JsonSerializer.Deserialize<Ff7BattleSnapshot>(JsonSerializer.Serialize(saved)));
        Check(cold.Actors.Single(row => row.Actor.Slot == 0).Actor is { HitPoints: 201, MaxHitPoints: 302, MagicPoints: 45, MaxMagicPoints: 56 }, "Cold battle restore must retain its recorded current and maximum vitals.");

        SceneBattleData opening = SceneBattleData.Read(formations[300]);
        Ff7BattleDamageActor mp = Ff7NativeBattleDamage.FromEnemy(opening.Enemies[0]);
        Ff7BattleDamageAction mpAttack = Ff7BattleDamageAction.FromAttack(opening.Attacks.Single(attack => attack.Id == 272).Data);
        CheckInstalledHit(kernel[2], mp, cloud.Actor, mpAttack, 4, 2, 45);
        CheckInstalledHit(kernel[2], cloud.Actor, mp, cloud.Attack, 39, 2, 45);
        byte[] backRowRecord = initialParty[0].NativeRecord.ToArray();
        backRowRecord[32] &= 0xFE;
        Ff7BattlePlayerStats backRowCloud = Ff7NativeBattlePlayerStats.Create(initialParty[0] with { NativeRecord = backRowRecord }, kernel, materiaModifiers);
        Check(backRowCloud.Actor.BackRow, "A clear native row bit must place the actor in back.");
        CheckInstalledHit(kernel[2], backRowCloud.Actor, mp, backRowCloud.Attack, 19, 2, 45);
        CheckInstalledHit(kernel[2], mp, backRowCloud.Actor, mpAttack, 4, 2, 45);

        Ff7BattleAttack boltRecord = Ff7BattleAttack.Read(kernel[1].Data.Span.Slice(0x21 * Ff7BattleAttack.RecordSize, Ff7BattleAttack.RecordSize));
        Ff7BattleDamageAction bolt = Ff7BattleDamageAction.FromAttack(boltRecord);
        Ff7BattleDamageAction cure = Ff7BattleDamageAction.FromAttack(Ff7BattleAttack.Read(kernel[1].Data.Span[..Ff7BattleAttack.RecordSize]));
        Ff7BattleDamageAction potion = Ff7BattleDamageAction.FromAttack(Ff7BattleAttack.Read(kernel[4].Data.Span[..Ff7BattleAttack.RecordSize]));
        CheckInstalledHit(kernel[2], cloud.Actor, mp, bolt, 83, 0, 44);
        CheckInstalledHit(kernel[2], cloud.Actor, cloud.Actor, cure, -271, 0, 44);
        CheckInstalledHit(kernel[2], cloud.Actor, cloud.Actor, potion, -100, 0, 43);

        SceneBattleData reactor = SceneBattleData.Read(formations[324]);
        SceneBattleEnemy scorpion = reactor.Enemies.Single();
        Ff7BattleDamageAffinity scorpionAffinity = Ff7NativeBattleDamage.ResolveEnemyAffinity(scorpion, boltRecord.Elements);
        Check(scorpionAffinity == Ff7BattleDamageAffinity.Double, "The original Guard Scorpion Lightning weakness changed.");
        CheckInstalledHit(kernel[2], cloud.Actor, Ff7NativeBattleDamage.FromEnemy(scorpion), bolt with { Affinity = scorpionAffinity }, 68, 0, 44);

        SceneBattleData corridor = SceneBattleData.Read(formations[337]);
        Ff7BattleDamageActor chuseTank = Ff7NativeBattleDamage.FromEnemy(corridor.Enemies[0]);
        Ff7BattleDamageAction rollingClaw = Ff7BattleDamageAction.FromAttack(corridor.Attacks.Single(attack => attack.Id == 0x125).Data);
        CheckInstalledHit(kernel[2], chuseTank, cloud.Actor with { CurrentHitPoints = 302 }, rollingClaw, 37, 0, 43);

        SceneBattleData subway = SceneBattleData.Read(formations[341]);
        Ff7BattleDamageAction bubbles = Ff7BattleDamageAction.FromAttack(subway.Attacks.Single(attack => attack.Id == 0x127).Data);
        Check(bubbles.HasStatusOperation && bubbles.AddsStatuses, "The original status-only action lost its add-status descriptor.");
        CheckInstalledHit(kernel[2], Ff7NativeBattleDamage.FromEnemy(subway.Enemies.First(enemy => enemy.Placement.EnemyId == 27)), cloud.Actor, bubbles, 0, 0, 41);
        CheckInstalledHit(kernel[2], Ff7NativeBattleDamage.FromEnemy(scorpion), cloud.Actor, Ff7BattleDamageAction.FromAttack(reactor.Attacks.Single(attack => attack.Id == 0x11F).Data), 0, 0, 41);
    }

    private static void InstalledAireTamStorm()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(root);
        IReadOnlyList<KernelSection> kernel = KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel).Path));
        SceneBattleData data = SceneBattleData.Read(SceneArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path))[984]);
        Ff7BattleAttack record = data.Attacks.Single(attack => attack.Id == 0x3E1).Data;
        Ff7BattleDamageAction action = Ff7BattleDamageAction.FromAttack(record);
        Ff7BattleDamageActor attacker = Ff7NativeBattleDamage.FromEnemy(data.Enemies[0]);
        const uint dispelled = 0x10178700;
        const uint poison = 8;
        Ff7BattleDamageActor player = new(99, 255, 255, 255, 0, 0, 0, 255, 255);
        Ff7BattleActionVitals source = new(1_000_000, 1_000_000, 100, 100, 0);
        foreach ((byte count, int damage) in new (byte, int)[] { (0, 0), (1, 1111), (8, 8888), (9, 9999), (16, 9999) })
        {
            Ff7BattleRngState seed = Ff7BattleRng.BeginBattle();
            Ff7BattleRng random = new(kernel[2].Data.Span, seed);
            Ff7BattleRng expected = new(kernel[2].Data.Span, seed);
            expected.NextByte();
            expected.NextWord();
            expected.NextWord();
            Ff7BattleActionReceipt hit = Ff7NativeBattleActionResolver.Resolve(attacker, source, player with { EquippedMateriaCount = count }, new(9999, 9999, 999, 999, dispelled | poison), action, record, random);
            Check(hit.Damage == new Ff7BattleDamageResult(false, false, damage) && hit.RemovedStatuses == dispelled && (hit.Target.Statuses & poison) != 0 && hit.Target.Hp == 9999 - damage &&
                JsonSerializer.Serialize(random.Capture()) == JsonSerializer.Serialize(expected.Capture()), $"Original Aire Tam Storm failed materia count {count}, dispel, damage cap or RNG ownership. {hit} rng={JsonSerializer.Serialize(random.Capture())}");
        }
        Ff7BattleActionVitals evasive = new(9999, 9999, 999, 999, dispelled);
        Ff7BattleActionReceipt evaded = Ff7NativeBattleActionResolver.Resolve(attacker, source, player with { Luck = 255, EquippedMateriaCount = 1 }, evasive, action, record, new(kernel[2].Data.Span, Ff7BattleRng.BeginBattle()));
        Check(evaded.Damage.Missed && evaded.Target == evasive, "Physical luck evasion must discard both Aire Tam Storm damage and the staged dispel.");
        Ff7BattleRng resistRandom = new(kernel[2].Data.Span, Ff7BattleRng.BeginBattle());
        Ff7BattleActionReceipt resisted = Ff7NativeBattleActionResolver.Resolve(attacker, source, player, new(9999, 9999, 999, 999, dispelled | 0x20000000), action, record, resistRandom);
        Check(resisted.RemovedStatuses == 0x20000000 && resisted.Target.Statuses == dispelled, "Native Resist protects the other statuses from the same dispel contact.");
    }

    private static void InstalledLevelDeath()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            return;
        }

        Ff7Installation installation = Ff7Installation.Discover(root);
        IReadOnlyList<KernelSection> kernel = KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel).Path));
        SceneBattleData data = SceneBattleData.Read(SceneArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path))[869]);
        Ff7BattleAttack record = data.Attacks.Single(attack => attack.Id == 0x31E).Data;
        Check(record is { DamageCalculation: 0x83, Accuracy: 4, Power: 0, StatusChange: 63, StatusMask: 1, Elements: 0x2000 }, "The installed level-based Death attack record changed.");

        SceneBattleEnemy enemy = data.Enemies.First(enemy => enemy.Placement.EnemyId == 295);
        Ff7BattleDamageActor attacker = Ff7NativeBattleDamage.FromEnemy(enemy);
        Ff7BattleDamageActor player = new(40, 0, 0, 0, 0, 0, 0, 0, 0);
        Ff7BattleActionVitals source = new(enemy.MaxHitPoints, enemy.MaxHitPoints, enemy.MaxMagicPoints, enemy.MaxMagicPoints, 0);
        Ff7BattleActionVitals target = new(101, 300, 89, 100, 0);
        Ff7BattleDamageAction action = Ff7BattleDamageAction.FromAttack(record);
        Ff7BattleRngState seed = Ff7BattleRng.BeginBattle();
        Ff7BattleRng random = new(kernel[2].Data.Span, seed);

        Ff7BattleActionReceipt matched = Ff7NativeBattleActionResolver.Resolve(attacker, source, player, target, action, record, random);
        Check(matched.Damage == new Ff7BattleDamageResult(false, false, 0) && matched.AddedStatuses == Ff7NativeBattleActionResolver.Death && matched.SuppressNumericPopup, "The matching level must admit Death with zero numeric damage.");

        Ff7BattleActionReceipt missed = Ff7NativeBattleActionResolver.Resolve(attacker, source, player with { Level = 41 }, target, action, record, random);
        Check(missed.Damage.Missed && missed.Target == target && missed.AddedStatuses == 0, "A nonmatching level must discard the pending Death status.");

        Ff7BattleActionReceipt immune = Ff7NativeBattleActionResolver.Resolve(attacker, source, player, target with { StatusImmunities = Ff7NativeBattleActionResolver.Death }, action, record, random);
        Check(immune.Target.Hp == target.Hp && immune.AddedStatuses == 0, "Death immunity must protect a matching level.");

        Ff7BattleActionVitals shielded = target with { Statuses = Ff7NativeBattleStatuses.Shield };
        Ff7BattleActionReceipt nullified = Ff7NativeBattleActionResolver.Resolve(attacker, source, player, shielded, action, record, random);
        Check(nullified.Damage.Missed && nullified.Target == shielded && nullified.AddedStatuses == 0, "Nullification must clear the pending status transaction.");

        Ff7BattleDamageAction fractional = action with { Power = 12, QuadraMagic = true, Affinity = Ff7BattleDamageAffinity.Half };
        Check(Ff7NativeBattleDamage.Resolve(attacker, player with { CurrentHitPoints = target.Hp }, fractional, random) == new Ff7BattleDamageResult(false, false, 9), "A powered level formula must scale current HP, halve for repeated casts, then apply affinity.");
        Check(Ff7NativeBattleDamage.Resolve(attacker, player with { Level = 41, CurrentMagicPoints = target.Mp }, fractional with { Accuracy = 0, TargetsMagicPoints = true }, random) == new Ff7BattleDamageResult(false, false, 8), "A zero divisor skips the level check, and the MP variant must use current MP.");
        Check(JsonSerializer.Serialize(random.Capture()) == JsonSerializer.Serialize(seed), "The level predicate, fraction, and guaranteed status must not advance native RNG.");
    }

    private static void GuestDamageBounds()
    {
        Ff7BattleDamageActor actor = new(1, 0, 0, 0, 0, 0, 0, 0, 0);
        Ff7BattleDamageAction action = new(0x26, 1, 255) { FixedDamage = 30_000, AlwaysHits = true };
        Ff7BattleRng Random() => new(new byte[3988], Ff7BattleRng.BeginBattle());
        Check(Ff7NativeBattleDamage.Resolve(actor, actor, action, Random()).Damage == 9_999, "The resident HP cap must remain 9999.");
        Ff7BattleDamageAction guest = action with { GuestHitPointDamageLimit = 60_000, GuestHitPointRecoveryLimit = 9_999 };
        Check(Ff7NativeBattleDamage.Resolve(actor, actor, guest, Random()).Damage == 30_000, "The guest action cap must be taken from its origin.");
        Check(Ff7NativeBattleDamage.Resolve(actor, actor, guest with { GuestHitPointDamageLimit = 15_000 }, Random()).Damage == 15_000, "An equipped source cap must apply to the final amount.");
        Check(Ff7NativeBattleDamage.Resolve(actor, actor, guest with { Healing = true }, Random()).Damage == -9_999, "A larger damage cap must retain the origin recovery limit.");
        Check(Ff7NativeBattleDamage.Resolve(actor, actor, guest with { TargetsMagicPoints = true }, Random()).Damage == 999, "The MP cap is independent.");
    }

    private static void GuestPartialElementDefense()
    {
        Ff7BattleDamageActor actor = new(1, 0, 0, 0, 0, 0, 0, 0, 0);
        Ff7BattleDamageAction action = new(0x26, 1, 255) { FixedDamage = 100, AlwaysHits = true, NativeElements = 1, GuestElementPercent = 50, GuestElementAdjustment = -100 };
        Ff7BattleRng Random() => new(new byte[3988], Ff7BattleRng.BeginBattle());
        Check(Ff7NativeBattleDamage.Resolve(actor, actor, action, Random()).Damage == 50, "50 percent Fire against 900 Fire defense must halve the incoming HP amount.");
        Check(Ff7NativeBattleDamage.Resolve(actor, actor, action with { GuestElementPercent = 100 }, Random()).Damage == 0, "A fully Fire contact should be negated by 900 Fire defense.");
        Check(Ff7NativeBattleDamage.Resolve(actor, actor, action with { GuestElementPercent = 0 }, Random()).Damage == 100, "An unjunctioned physical contact must remain neutral.");
    }

    private static void CheckInstalledHit(KernelSection randomTable, Ff7BattleDamageActor attacker, Ff7BattleDamageActor target, Ff7BattleDamageAction action, int expectedDamage, uint wordCount, byte firstStreamIndex)
    {
        Ff7BattleRng random = new(randomTable.Data.Span, Ff7BattleRng.BeginBattle());
        Ff7BattleDamageResult result = Ff7NativeBattleDamage.Resolve(attacker, target, action, random);
        Check(result == new Ff7BattleDamageResult(false, false, expectedDamage), $"Native formula 0x{action.Formula:X2} produced {result} with the original RNG table.");
        Ff7BattleRngState state = random.Capture();
        Check(state.WordCounter == wordCount && state.Indices[0] == firstStreamIndex, $"Native formula 0x{action.Formula:X2} advanced different original RNG entries.");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
