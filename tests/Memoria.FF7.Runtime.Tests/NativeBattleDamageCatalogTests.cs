using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeBattleDamageCatalogTests
{
    public static void Run()
    {
        LuckySevensDamage();
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(root);
        IReadOnlyList<KernelSection> kernel = KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel).Path));
        IReadOnlyList<SceneFormation> formations = SceneArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path));
        EnemyElementRates(installation, kernel, formations);
        EnemyStatusRates(kernel, formations);
        CarryArmor(installation, kernel, formations[780], guest: false);
        CarryArmor(installation, kernel, formations[780], guest: true);
        CarryArmorRelease(installation, kernel, formations[780], guest: false);
        CarryArmorRelease(installation, kernel, formations[780], guest: true);
        foreach (int id in new[] { 386, 387 })
        {
            for (int slot = 0; slot < 3; slot++)
            {
                SewerWave(installation, kernel, formations[id], slot);
            }
        }
        EnemyAttackBank(kernel, formations);
        foreach (string language in Ff7Installation.AvailableLanguages(root))
        {
            if (language == installation.Language)
            {
                continue;
            }
            Ff7Installation localized = Ff7Installation.Discover(root, language);
            EnemyAttackBank(KernelArchive.Read(File.ReadAllBytes(localized.GetRequired(Ff7ResourceRole.Kernel).Path)), SceneArchive.Read(File.ReadAllBytes(localized.GetRequired(Ff7ResourceRole.BattleScenes).Path)));
        }
    }

    private static void LuckySevensDamage()
    {
        Ff7BattleDamageActor actor = new(25, 30, 30, 0, 0, 0, 0, 0, 0, CurrentHitPoints: 7777);
        Ff7BattleDamageAction action = new(0x26, 1, 255);
        int Damage(Ff7BattleDamageAction attack, uint hp = 7777) => Ff7NativeBattleDamage.Resolve(actor with { CurrentHitPoints = hp }, actor, attack, new(new byte[3988], new(new byte[8]))).Damage;
        Check(Damage(action) == 7777 && Damage(action, 7776) == 20 && Damage(action, 7778) == 20, "The attacker's exact HP word must select the 7777 numeric override.");
        Check(Damage(action with { Healing = true }) == -7777 && Damage(action with { TargetsMagicPoints = true, Power = 200 }) == 7777, "The 7777 override keeps the recovery sign and runs after ordinary pool limits.");
        Check(Damage(action with { Affinity = Ff7BattleDamageAffinity.Nullify }) == 0, "A nullified number must remain zero at 7777 HP.");
    }

    private static void EnemyStatusRates(IReadOnlyList<KernelSection> kernel, IReadOnlyList<SceneFormation> formations)
    {
        Ff7BattleDamageActor caster = new(1, 25, 25, 0, 0, 0, 0, 0, 0);
        Ff7BattleActionVitals vitals = new(500, 1000, 30, 100, 0);
        Ff7BattleActionReceipt Contact(int formation, int id, byte hitRoll, bool bypass = false)
        {
            Ff7BattleDamageActor enemy = Ff7NativeBattleDamage.FromEnemy(SceneBattleData.Read(formations[formation]).Enemies[0]);
            Ff7BattleAttack record = Ff7BattleAttack.Read(kernel[1].Data.Span.Slice(id * Ff7BattleAttack.RecordSize, Ff7BattleAttack.RecordSize));
            Ff7BattleDamageAction action = Ff7BattleDamageAction.FromAttack(record) with { IgnoreNativeAffinity = bypass };
            byte[] data = new byte[3988];
            data[0xE1E] = hitRoll;
            return Ff7NativeBattleActionResolver.Resolve(caster, vitals, enemy, vitals, action, record, new(data, new(new byte[8])));
        }
        Check(Contact(398, 0x18, 0) is { NativeResultMarker: -3, Target: { Hp: 1000, Mp: 100, Statuses: 0 } }, "Ghost must absorb Death even when the attack has no element.");
        Check((Contact(398, 0x18, 0, true).AddedStatuses & 1) != 0, "Ignoring affinity must disable absorption of Death.");
        Check(Contact(437, 0x0C, 255).AddedStatuses == Ff7NativeBattleStatuses.Confusion && Contact(437, 0x0C, 255, true).Damage.Missed, "SOLDIER's Confusion weakness must double the hit chance on a zero-power spell.");
        Check(Contact(437, 0x31, 255).Damage.Missed, "A powered attack must retain its normal accuracy against status weakness.");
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

    private static void SewerWave(Ff7Installation installation, IReadOnlyList<KernelSection> kernel, SceneFormation formation, int slot)
    {
        using Ff7Session basis = Ff7Session.NewGame(installation);
        Ff7Progress progress = basis.Progress with { Party = [0, 2, 3] };
        IReadOnlyList<short> modifiers = Ff7PcExecutableData.Load(installation).NativeMateriaStatModifiers;
        Ff7BattleGuestVitalsBinding guest = new(Guid.NewGuid(), new('A', 64), slot, progress.Party[slot], 0, 0, 9999, 9999, 30, 14, 24, 17);
        Ff7BattleSession battle = new(formation, progress, kernel, modifiers, 1, installation: installation, openingGuests: [new(guest)]);
        for (int tick = 0; tick < 600 && battle.LastHit is null; tick++)
        {
            battle.Advance();
        }
        Check(battle.LastHit is { AttackId: 0x144 or 0x145 } && battle.Actors.Single(a => a.Actor.Slot == slot).Actor.HitPoints < guest.InitialHp, $"Formation {formation.FormationId} did not hit guest {slot} with the opening wave.");
        Ff7BattleSession restored = new(formation, progress, kernel, modifiers, 1, snapshot: battle.Capture(), installation: installation);
        battle.Advance();
        restored.Advance();
        Check(restored.GuestVitals == guest && restored.Actors.Single(a => a.Actor.Slot == slot).Actor == battle.Actors.Single(a => a.Actor.Slot == slot).Actor, "Restoring the wave changed the guest binding or applied damage twice.");
    }

    private static void CarryArmor(Ff7Installation installation, IReadOnlyList<KernelSection> kernel, SceneFormation formation, bool guest)
    {
        using Ff7Session basis = Ff7Session.NewGame(installation);
        Ff7Progress progress = basis.Progress with { Party = [0, 1, 255] };
        IReadOnlyList<short> modifiers = Ff7PcExecutableData.Load(installation).NativeMateriaStatModifiers;
        Ff7BattleSession Start(Ff7BattleSnapshot? snapshot = null) => new(formation, progress, kernel, modifiers, 1, snapshot: snapshot, installation: installation);
        Ff7BattleSession original = Start();
        if (guest)
        {
            original.BindGuestVitals(new(Guid.NewGuid(), new('A', 64), 0, 0, 0, 0, 9999, 9999, 60, 14, 24, 17));
        }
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
            Check(battle.LastHit is { Target: 0, Damage.Missed: false } hit && hit.Source == slot && hit.AttackId == id && (hit.Damage.Damage > 0) == (id == 0x2F8), $"The arm contact {id:X} must reach the captive. Last hit {battle.LastHit}.");
            Ff7BattleSession restored = Start(battle.Capture());
            restored.Advance(waitForCommand: true);
            battle.Advance(waitForCommand: true);
            Check(restored.GuestVitals == original.GuestVitals && restored.Actors.Single(actor => actor.Actor.Slot == 0).Actor == battle.Actors.Single(actor => actor.Actor.Slot == 0).Actor, "Restoring a captive must preserve the bound character and the next contact.");
            Check((restored.Actors.Single(actor => actor.Actor.Slot == 0).Actor.Statuses & Ff7NativeBattleStatuses.Imprisoned) != 0, "A captive contact must leave the release to the AI script.");
        }
    }

    private static void CarryArmorRelease(Ff7Installation installation, IReadOnlyList<KernelSection> kernel, SceneFormation formation, bool guest)
    {
        using Ff7Session basis = Ff7Session.NewGame(installation);
        Ff7Progress progress = basis.Progress with { Party = [0, 1, 2] };
        IReadOnlyList<short> modifiers = Ff7PcExecutableData.Load(installation).NativeMateriaStatModifiers;
        Ff7BattleSession Start(Ff7BattleSnapshot? snapshot = null) => new(formation, progress, kernel, modifiers, 1, snapshot: snapshot, installation: installation);
        Ff7BattleSession battle = Start();
        if (guest)
        {
            battle.BindGuestVitals(new(Guid.NewGuid(), new('A', 64), 0, 0, 0, 0, 9999, 9999, 60, 14, 24, 17));
        }
        Ff7BattleSnapshot opening = battle.Capture();
        for (int index = 0; index < opening.Actors.Length; index++)
        {
            Ff7BattleActorState member = opening.Actors[index];
            Ff7BattleAiActor actor = member.Actor;
            if (actor.Slot < 3)
            {
                opening.Actors[index] = member with { Actor = actor with { HitPoints = 9999, MaxHitPoints = 9999 } };
            }
            else if (actor.Slot is 5 or 6)
            {
                opening.Actors[index] = member with { Actor = actor with { HitPoints = 1 } };
            }
        }
        battle = Start(opening with { AiMasks = null });
        bool held = false;
        bool released = false;
        for (int tick = 0; tick < 6000; tick++)
        {
            battle.Advance();
            Ff7BattleAiActor arm = battle.Actors.Single(a => a.Actor.Slot == 6).Actor;
            Ff7BattleAiActor captive = battle.Actors.Single(a => a.Actor.Slot == 0).Actor;
            if (!held && battle.LastHit is { Source: 6, AttackId: 0x2EC } grab)
            {
                Check(arm.CaptureMask == 1 && grab.Target == 0 && (captive.Statuses & Ff7NativeBattleStatuses.Imprisoned) != 0 && (captive.Conditions & 8) == 0, $"The queued grip must reach the reserved slot. Mask {arm.CaptureMask}, actual slot {grab.Target}, guest {guest}.");
                held = true;
                battle = Start(battle.Capture());
                Check(battle.GuestVitals == opening.GuestVitals, "Restoring the grip changed the guest binding.");
            }
            if (held && battle.LastHit is { Source: 6, Target: 0, AttackId: 0x2F7, Damage.Missed: false })
            {
                Check(arm.HitPoints == 0 && arm.CaptureMask == 0 && (captive.Statuses & Ff7NativeBattleStatuses.Imprisoned) == 0 && (captive.Conditions & 8) != 0, "The arm's death script must release the original captive.");
                released = true;
            }
            if (battle.ReadyPlayer == 0)
            {
                if (released)
                {
                    return;
                }
                battle.CycleReadyPlayer();
            }
            if (battle.ReadyPlayer is int slot && slot != 0)
            {
                bool attack = held && arm.HitPoints > 0;
                Check(battle.Submit(slot, attack ? Ff7BattleCommand.Attack : Ff7BattleCommand.Defend, 0, (ushort)(1 << (attack ? 6 : slot))), "Could not submit the protecting party member's turn.");
            }
        }
        throw new InvalidOperationException($"Carry Armor did not return control to the captive. Grab {held}, release {released}, guest {guest}.");
    }

    private static void EnemyAttackBank(IReadOnlyList<KernelSection> kernel, IReadOnlyList<SceneFormation> formations)
    {
        HashSet<(int Scene, int Slot)> records = [];
        HashSet<(int Scene, int Slot)> linked = [];
        Ff7BattleDamageActor player = new(40, 100, 100, 20, 20, 0, 0, 25, 25) { EquippedMateriaCount = 3, Kills = 12 };
        Ff7BattleActionVitals target = new(7500, 9999, 500, 999, 0);
        Ff7BattleRng random = new(kernel[2].Data.Span, Ff7BattleRng.BeginBattle());
        Ff7BattleRng guestRandom = new(kernel[2].Data.Span, Ff7BattleRng.BeginBattle());
        Ff7BattleRng favorable = new(new byte[3988], new(new byte[8]));
        int links = 0;
        int contacts = 0;
        int resolvedLinks = 0;
        long totalBytes = 0;
        long largestContact = 0;
        ushort largestAttack = 0;
        int empty = 0;
        int ejections = 0;
        int statuses = 0;
        HashSet<uint> masks = [];
        HashSet<byte> formulas = [];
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
                    bool firstBinding = linked.Add((scene, attack.Slot));
                    Ff7BattleAttack record = attack.Data;
                    if (record.DamageCalculation == byte.MaxValue)
                    {
                        Check(!Ff7NativeBattleActionResolver.SupportsResidentAttack(record), "An undefined attack must not acquire a default damage formula.");
                        Check(record.CastingCost == ushort.MaxValue && command.ActionAnimation != 0x34 && !Ff7NativeBattleActionResolver.TrySpendCastingCost(source, record, out Ff7BattleActionVitals remaining) && remaining == source, $"Scene {scene}, attack {attack.Id:X} must reject the entire casting cost before a contact.");
                        Check((scene, attack.Id) is (45 or 57, 0x271) or (193, 0x2E8) or (201, 0x373), $"Scene {scene} has an unexpected undefined attack {attack.Id:X}.");
                        if (firstBinding)
                        {
                            empty++;
                        }
                        continue;
                    }
                    if (record.AdditionalEffect is 0x11 or 0x12)
                    {
                        if (firstBinding)
                        {
                            ejections++;
                        }
                    }
                    Check(Ff7NativeBattleActionResolver.SupportsResidentAttack(record), $"Scene {scene}, attack {attack.Id:X} must support formula {record.DamageCalculation:X2} and effect {record.AdditionalEffect:X2}.");
                    formulas.Add(record.DamageCalculation);
                    if (record.AdditionalEffect == 0)
                    {
                        Check(record.AdditionalEffectModifier == 4, "The installed repeated attack count changed.");
                        record = record with { AdditionalEffect = byte.MaxValue };
                    }
                    long before = GC.GetAllocatedBytesForCurrentThread();
                    Ff7BattleDamageAction action = Ff7NativeBattleDamage.BindBattleOperands(Ff7BattleDamageAction.FromAttack(record), source.Hp, source.MaxHp, 5, 3719);
                    Ff7BattleActionReceipt result = Ff7NativeBattleActionResolver.Resolve(caster, source, player, target, action, record, random);
                    long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
                    Check(Ff7NativeBattleActionResolver.SupportsGuestContact(record), $"Scene {scene}, attack {attack.Id:X} rejects an otherwise supported contact on a guest.");
                    Ff7BattleActionVitals guest = target with { Mp = 0, MaxMp = 0 };
                    Ff7BattleActionReceipt projected = Ff7NativeBattleActionResolver.ResolveGuestContact(caster, source, player, guest, action, Ff7GuestBattleStatuses.ProjectIncoming(record), guestRandom);
                    Check(projected.Target.Hp <= guest.MaxHp && projected.Target.Mp == 0 && projected.Source.Hp <= source.MaxHp && projected.Source.Mp <= source.MaxMp, $"Scene {scene}, attack {attack.Id:X} exceeded the guest or source pools.");
                    totalBytes += bytes;
                    if (bytes > largestContact)
                    {
                        largestContact = bytes;
                        largestAttack = attack.Id;
                    }
                    Check(result.Target.Hp <= target.MaxHp && result.Target.Mp <= target.MaxMp && result.Source.Hp <= source.MaxHp && result.Source.Mp <= source.MaxMp, $"Scene {scene}, attack {attack.Id:X} exceeded a contact pool.");
                    resolvedLinks++;
                    if (record.AdditionalEffect is 0x11 or 0x12)
                    {
                        Check(result.RemovePartyTarget && result.WithdrawTarget == (record.AdditionalEffect == 0x12) && result.Target == target, $"Scene {scene}, attack {attack.Id:X} must remove a party member without KO damage.");
                    }
                    if (firstBinding)
                    {
                        contacts++;
                    }
                    if (record.StatusChange < 0xC0)
                    {
                        if (firstBinding)
                        {
                            statuses++;
                        }
                        masks.Add(record.StatusMask);
                        CheckStatusOperation(formation.FormationId, attack.Id, caster, source, player, target, action, record, favorable);
                    }
                }
            }
        }
        Check(records.SetEquals(linked), "Every installed scene attack must have at least one enemy binding.");
        Console.WriteLine($"Enemy contacts, {contacts} records, {resolvedLinks} bindings, {totalBytes} B total.");
        if (largestContact != 0)
        {
            Console.WriteLine($"Largest allocation of {largestContact} B at attack {largestAttack:X3}.");
        }
        Check(formulas.Count == 17 && statuses == 461 && masks.Count == 51, $"The installed attack calculation coverage changed. Found {formulas.Count} formulas and {statuses} status operations using {masks.Count} masks.");
        Check((records.Count, links, contacts, resolvedLinks, empty, ejections) is (2272, 9673, 2269, 9664, 3, 11) or (2277, 9720, 2274, 9711, 3, 11) or (2277, 9720, 2273, 9710, 4, 11), $"The selected scene bank changed. Found {records.Count} records, {links} bindings, {contacts} contacts, {resolvedLinks} resolved bindings, {empty} undefined formulas and {ejections} ejections.");
    }

    private static void CheckStatusOperation(int formation, int attack, Ff7BattleDamageActor caster, Ff7BattleActionVitals source, Ff7BattleDamageActor player, Ff7BattleActionVitals target, Ff7BattleDamageAction action, Ff7BattleAttack record, Ff7BattleRng favorable)
    {
        uint mask = (record.StatusMask & Ff7NativeBattleStatuses.Imprisoned) == 0 ? record.StatusMask : Ff7NativeBattleStatuses.Imprisoned;
        bool remove = (record.StatusChange >> 6) == 1;
        Ff7BattleDamageActor vulnerable = player with { Level = 20, Dexterity = 0, Luck = 0 };
        Check(mask != 0, $"Formation {formation}, attack {attack:X} declared an empty status operation.");
        // Test removals independently so an active protection cannot hide an unrelated cure.
        while (mask != 0)
        {
            uint selected = remove ? mask & (~mask + 1) : mask;
            Ff7BattleActionVitals victim = remove ? target with { Statuses = selected, Hp = selected == 1 ? 0u : target.Hp } : target;
            Ff7BattleActionReceipt applied = Ff7NativeBattleActionResolver.Resolve(caster, source, vulnerable, victim, action, record, favorable);
            uint changed = remove ? applied.RemovedStatuses : applied.AddedStatuses;
            bool shieldNullifies = remove && selected == Ff7NativeBattleStatuses.Shield && (record.Elements & 0x7E00) != 0;
            bool peerlessProtects = remove && selected == Ff7NativeBattleStatuses.Peerless && (record.SpecialFlags & 0x80) != 0;
            if (shieldNullifies || peerlessProtects)
            {
                Check(applied.Damage.Missed == shieldNullifies && applied.Target == victim, $"Formation {formation}, attack {attack:X} bypassed status protection {selected:X8}. Result {applied.Damage}, changed {changed:X8}.");
            }
            else
            {
                Check(!applied.Damage.Missed && (changed & selected) == selected, $"Formation {formation}, attack {attack:X} did not apply status operation {record.StatusChange:X2} on {selected:X8}. Result {applied.Damage}, changed {changed:X8}.");
                if ((record.StatusChange >> 6) == 2 && (selected & Ff7NativeBattleStatuses.Imprisoned) == 0)
                {
                    Ff7BattleActionReceipt reversed = Ff7NativeBattleActionResolver.Resolve(caster, source, vulnerable, target with { Statuses = selected }, action, record, favorable);
                    Check(!reversed.Damage.Missed && (reversed.RemovedStatuses & selected) == selected, $"Formation {formation}, attack {attack:X} did not toggle off {selected:X8}.");
                }
            }
            mask &= ~selected;
        }
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
