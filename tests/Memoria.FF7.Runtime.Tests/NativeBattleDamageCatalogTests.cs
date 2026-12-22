using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeBattleDamageCatalogTests
{
    public static void Run()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(root);
        IReadOnlyList<KernelSection> kernel = KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel).Path));
        IReadOnlyList<SceneFormation> formations = SceneArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path));
        EnemyElementRates(installation, kernel, formations);
        CarryArmor(installation, kernel, formations[780]);
        EnemyAttackBank(kernel, formations);
    }

    private static void EnemyElementRates(Ff7Installation installation, IReadOnlyList<KernelSection> kernel, IReadOnlyList<SceneFormation> formations)
    {
        using Ff7Session basis = Ff7Session.NewGame(installation);
        IReadOnlyList<short> modifiers = Ff7PcExecutableData.Load(installation).NativeMateriaStatModifiers;
        Ff7BattleSession Start(Ff7BattleSnapshot? snapshot = null) => new(formations[649], basis.Progress, kernel, modifiers, 1, snapshot: snapshot, installation: installation);
        Ff7BattleSnapshot opening = Start().Capture();
        Ff7BattleQueuedCommand bio = new(2, 0, (byte)Ff7BattleCommand.Magic, 0x27, 16);
        Ff7BattleSession battle = Start(opening with { Queue = Ff7BattleCommandQueue.Enqueue(opening.Queue, bio) });
        for (int tick = 0; tick < 120 && battle.LastHit is null; tick++)
        {
            battle.Advance(waitForCommand: true);
        }
        Check(battle.LastHit is { Target: 4, NativeResultMarker: -2, Damage.Missed: false }, $"Bio must trigger the installed poison-element death affinity. Last hit {battle.LastHit}.");
        Ff7BattleSession restored = Start(battle.Capture());
        Check(restored.Actors.Single(actor => actor.Actor.Slot == 4).Actor is { HitPoints: 0, Statuses: var statuses } && (statuses & 1) != 0, "Restoring the battle lost the death caused by an element.");

        SceneBattleEnemy pyramid = SceneBattleData.Read(formations[412]).Enemies.Single(enemy => enemy.FormationSlot == 1);
        Ff7BattleAttack demi = Ff7BattleAttack.Read(kernel[1].Data.Span.Slice(0x2A * Ff7BattleAttack.RecordSize, Ff7BattleAttack.RecordSize));
        Ff7BattleDamageAction action = Ff7BattleDamageAction.FromAttack(demi) with { Affinity = Ff7NativeBattleDamage.ResolveEnemyAffinity(pyramid, demi.Elements) };
        Ff7BattleDamageActor caster = new(1, 25, 25, 0, 0, 0, 0, 0, 0);
        Ff7BattleActionVitals vitals = new(1000, 1000, 100, 100, 0);
        Ff7BattleActionReceipt Contact(byte roll)
        {
            byte[] data = new byte[3988];
            data[0xE1C] = roll;
            Ff7BattleRng random = new(data, new(new byte[8]));
            Ff7BattleActionReceipt contact = Ff7NativeBattleActionResolver.Resolve(caster, vitals, Ff7NativeBattleDamage.FromEnemy(pyramid), vitals, action, demi, random);
            Check(random.Capture().Indices[0] == 3, "The death fraction must precede both magic accuracy bytes.");
            return contact;
        }
        Check(Contact(63) is { NativeResultMarker: -2, Target.Hp: 0, AddedStatuses: 1 }, "Demi must defeat Pyramid below the fractional threshold.");
        Check(Contact(64) is { NativeResultMarker: null, Damage.Damage: 0, AddedStatuses: 0, Target.Hp: 1000 }, "A failed fractional threshold must nullify Demi.");

        SceneBattleEnemy sahagin = SceneBattleData.Read(formations[122]).Enemies[0];
        Ff7BattleDamageActor evasive = Ff7NativeBattleDamage.FromEnemy(sahagin) with { Evade = 100, MagicEvade = 100 };
        Ff7BattleDamageAction strike = new(0x11, 16, 1, Affinity: Ff7NativeBattleDamage.ResolveEnemyAffinity(sahagin, 0x1000)) { NativeElements = 0x1000 };
        Ff7BattleDamageResult ContactWith(Ff7BattleDamageAction attack) => Ff7NativeBattleDamage.Resolve(caster, evasive, attack, new(new byte[3988], new(new byte[8])));
        Check(ContactWith(strike) is { Missed: false, Critical: false, Damage: > 0 } && !ContactWith(strike with { Formula = 0x22 }).Missed, "A rate-one element must grant contact without forcing a critical.");
        Check(ContactWith(strike with { IgnoreNativeAffinity = true }).Missed, "Bypassing the enemy's elemental profile must restore ordinary evasion.");
    }

    private static void CarryArmor(Ff7Installation installation, IReadOnlyList<KernelSection> kernel, SceneFormation formation)
    {
        using Ff7Session basis = Ff7Session.NewGame(installation);
        Ff7Progress progress = basis.Progress with { Party = [0, 1, 255] };
        IReadOnlyList<short> modifiers = Ff7PcExecutableData.Load(installation).NativeMateriaStatModifiers;
        Ff7BattleSession Start(Ff7BattleSnapshot? snapshot = null) => new(formation, progress, kernel, modifiers, 1, snapshot: snapshot, installation: installation);
        Ff7BattleSession original = Start();
        Ff7BattleSnapshot opening = original.Capture();
        foreach ((int slot, int id) in new[] { (4, 0x2F8), (5, 0x2F6), (6, 0x2F7) })
        {
            SceneBattleAttack attack = original.Data.Attacks.Single(attack => attack.Id == id);
            Check(attack.Data.AdditionalEffect == 0x1D, "The original captive contact has changed.");
            Ff7BattleQueuedCommand command = new(2, slot, 0x20, checked((ushort)attack.Slot), 1, attack.Id);
            Ff7BattleActorState[] actors = opening.Actors.Select(actor => actor.Actor.Slot == 0 ? actor with
            {
                Actor = actor.Actor with { Statuses = Ff7NativeBattleStatuses.Imprisoned, Conditions = actor.Actor.Conditions & ~8u, HitPoints = 9999, MaxHitPoints = 9999 }
            } : actor).ToArray();
            Ff7BattleSession battle = Start(opening with { Actors = actors, ImprisonedType = 3, AiMasks = null, Queue = Ff7BattleCommandQueue.Enqueue(opening.Queue, command) });
            for (int tick = 0; tick < 120 && battle.LastHit is null; tick++)
            {
                battle.Advance(waitForCommand: true);
            }
            Check(battle.LastHit is { Target: 0, NativeResultMarker: 0x33, Damage.Missed: false } hit && hit.Source == slot && hit.AttackId == id && (hit.Damage.Damage > 0) == (id == 0x2F8), $"The arm contact {id:X} must reach the captive without changing the hurt animation. Last hit {battle.LastHit}.");
            Ff7BattleSession restored = Start(battle.Capture());
            Check((restored.Actors.Single(actor => actor.Actor.Slot == 0).Actor.Statuses & Ff7NativeBattleStatuses.Imprisoned) != 0, "A captive contact must leave the release to the AI script.");
        }
    }

    private static void EnemyAttackBank(IReadOnlyList<KernelSection> kernel, IReadOnlyList<SceneFormation> formations)
    {
        HashSet<(int Scene, int Slot)> records = [];
        HashSet<(int Scene, int Slot)> linked = [];
        Ff7BattleDamageActor player = new(40, 100, 100, 20, 20, 0, 0, 25, 25) { EquippedMateriaCount = 3, Kills = 12 };
        Ff7BattleActionVitals target = new(7500, 9999, 500, 999, 0);
        Ff7BattleRng random = new(kernel[2].Data.Span, Ff7BattleRng.BeginBattle());
        int links = 0;
        int contacts = 0;
        int empty = 0;
        int ejections = 0;
        foreach (SceneFormation formation in formations)
        {
            int scene = formation.FormationId / 4;
            SceneBattleData data = SceneBattleData.Read(formation);
            Dictionary<ushort, SceneBattleAttack> attacks = data.Attacks.ToDictionary(attack => attack.Id);
            foreach (SceneBattleAttack attack in data.Attacks)
            {
                records.Add((scene, attack.Slot));
            }
            foreach (SceneBattleEnemy enemy in data.Enemies)
            {
                Ff7BattleDamageActor caster = Ff7NativeBattleDamage.FromEnemy(enemy);
                Ff7BattleActionVitals source = new(enemy.MaxHitPoints, enemy.MaxHitPoints, enemy.MaxMagicPoints, enemy.MaxMagicPoints, 0);
                foreach (SceneEnemyAttack command in enemy.Attacks)
                {
                    links++;
                    SceneBattleAttack attack = attacks[command.AttackId];
                    if (!linked.Add((scene, attack.Slot)))
                    {
                        continue;
                    }
                    Ff7BattleAttack record = attack.Data;
                    if (record.DamageCalculation == byte.MaxValue)
                    {
                        Check(!Ff7NativeBattleActionResolver.SupportsResidentAttack(record), "An undefined attack must not acquire a default damage formula.");
                        empty++;
                        continue;
                    }
                    if (record.AdditionalEffect is 0x11 or 0x12)
                    {
                        ejections++;
                        continue;
                    }
                    Check(Ff7NativeBattleActionResolver.SupportsResidentAttack(record), $"Scene {scene}, attack {attack.Id:X} must support formula {record.DamageCalculation:X2} and effect {record.AdditionalEffect:X2}.");
                    if (record.AdditionalEffect == 0)
                    {
                        Check(record.AdditionalEffectModifier == 4, "The installed repeated attack count changed.");
                        record = record with { AdditionalEffect = byte.MaxValue };
                    }
                    Ff7BattleDamageAction action = Ff7NativeBattleDamage.BindBattleOperands(Ff7BattleDamageAction.FromAttack(record), source.Hp, source.MaxHp, 5, 3719);
                    Ff7BattleActionReceipt result = Ff7NativeBattleActionResolver.Resolve(caster, source, player, target, action, record, random);
                    Check(result.Target.Hp <= target.MaxHp && result.Target.Mp <= target.MaxMp && result.Source.Hp <= source.MaxHp && result.Source.Mp <= source.MaxMp, $"Scene {scene}, attack {attack.Id:X} exceeded a contact pool.");
                    contacts++;
                }
            }
        }
        Check(records.SetEquals(linked), "Every installed scene attack must have at least one enemy binding.");
        Check((records.Count, links, contacts, empty, ejections) is (2272, 9673, 2258, 3, 11) or (2277, 9720, 2263, 3, 11) or (2277, 9720, 2262, 4, 11), $"The selected scene bank changed. Found {records.Count} records, {links} bindings, {contacts} contacts, {empty} undefined formulas and {ejections} ejections.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
