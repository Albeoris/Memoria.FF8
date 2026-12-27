using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeMateriaCommandBattleTests
{
    internal static void Run()
    {
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(directory))
        {
            Console.WriteLine("SKIP installed FFVII materia commands: MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }

        Ff7Installation installation = Ff7Installation.Discover(directory);
        IReadOnlyList<KernelSection> kernel = KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel).Path));
        IReadOnlyList<short> modifiers = Ff7PcExecutableData.Load(installation).NativeMateriaStatModifiers;
        SceneFormation formation = SceneArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path).FindFormation(300)!;
        Ff7BattleSystemMessages messages = Ff7BattleSystemMessages.Load(installation);
        using Ff7Session original = Ff7Session.NewGame(installation);
        using LgpArchive models = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleArchive).Path);
        using LgpArchive magic = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.MagicArchive).Path);
        Ff7BattleAnimationResources animations = new(models, Ff7PcExecutableData.LoadBattlePlacement(installation), magic, Ff7PcExecutableData.LoadBattleJumpDeltas(installation), Ff7PcExecutableData.LoadBattleHitmarks(installation), Ff7PcExecutableData.LoadBattleActorModelResources(installation));

        Ff7Progress morph = Equip(0x28);
        Ff7BattleSession transformed = Ready(morph, hp: 1);
        Check(transformed.Commands(0).Any(option => option.Command == Ff7BattleCommand.Morph) && transformed.Submit(0, Ff7BattleCommand.Morph, 0, 0x10), "Equipped Morph must admit its ordinary command and physical enemy target.");
        AdvanceUntil(transformed, battle => battle.Actors.Single(actor => actor.Actor.Slot == 4).Morphed);
        Check(transformed.Action?.Animation == 0x28 && transformed.LastHit is { Target: 4, Damage.Damage: > 0 }, "Morph must use its native action and a damaging KO contact.");
        Ff7BattleSnapshot saved = JsonSerializer.Deserialize<Ff7BattleSnapshot>(JsonSerializer.Serialize(transformed.Capture()))!;
        Ff7BattleSession restored = Session(morph, saved);
        Ff7BattleQueuedCommand finish = new(2, 0, (byte)Ff7BattleCommand.Attack, 0, 0x20);
        Ff7BattleSnapshot next = restored.Capture();
        int second = Array.FindIndex(next.Actors, actor => actor.Actor.Slot == 5);
        next.Actors[second] = next.Actors[second] with { Actor = next.Actors[second].Actor with { HitPoints = 1, Statuses = Ff7NativeBattleActionResolver.Sleep } };
        next = next with { Queue = Ff7BattleCommandQueue.Enqueue(next.Queue, finish) };
        restored = Session(morph, next);
        AdvanceUntil(restored, battle => battle.ResultReady);
        int startingPotions = morph.Inventory.SingleOrDefault(item => item.ItemId == 0)?.Quantity ?? 0;
        Check(restored.Actors.Single(actor => actor.Actor.Slot == 4).Morphed && !restored.ActorModelOutput(4).Visible, "A restored Morph must preserve occurrence ownership through the native disappearance.");
        Check(restored.Capture().Inventory.Single(item => item.ItemId == 0).Quantity == startingPotions + 1, "The native economy must award a transformed item once after cold restore.");

        Ff7Progress deathblow = Equip(0x29);
        Ff7BattleSession critical = Ready(deathblow, hp: 100);
        Check(critical.Submit(0, Ff7BattleCommand.Deathblow, 0, 0x10), "Equipped Deathblow must be selectable.");
        AdvanceUntil(critical, battle => battle.LastHit is { Source: 0, Target: 4 });
        Check(critical.Action?.Animation == 0x2A && critical.LastHit!.Damage is { Missed: false, Critical: true, Damage: > 0 }, "Deathblow must use its own weapon animation and force a critical on the authored hit.");

        Ff7Progress throwing = Equip(0x27) with { Inventory = [new(128, 1), new(129, 2)] };
        Ff7BattleSession thrown = Ready(throwing, hp: 100);
        Ff7BattleCommandOption weapon = thrown.Commands(0).Single(option => option.Command == Ff7BattleCommand.Throw);
        Check(weapon is { Argument: 129, Cost: 2 } && thrown.Submit(0, Ff7BattleCommand.Throw, 129, 0x10), "Throw must list the available stock of throw-enabled weapons and exclude protected ones.");
        AdvanceUntil(thrown, battle => battle.LastHit is { Source: 0, Target: 4 });
        Check(thrown.Action?.Animation == 0x21 && thrown.LastHit!.Damage is { Missed: false, Damage: > 0 } && thrown.Capture().Inventory.Single(item => item.ItemId == 129).Quantity == 1, "Throw must spend and hit with exactly the selected stocked weapon.");

        AdvanceUntil(thrown, battle => battle.PrimaryEffects?.Draws.OfType<Ff7BattlePrimaryResourceProjectileDraw>().Any(draw => draw.WeaponSelector is not null) == true);
        Check(thrown.PrimaryEffects!.Draws.OfType<Ff7BattlePrimaryResourceProjectileDraw>().Single().WeaponSelector == 1, "Throw must use the inventory weapon index, not its hitmark.");
        Ff7BattleSnapshot airborne = thrown.Capture();
        Ff7BattlePrimaryState flight = airborne.PrimaryEffects!;
        int slot = flight.Slots.OfType<Ff7BattlePrimaryResourceProjectile>().Single().TargetSlot;
        Check(slot == 4, "Throw must freeze the resolved recipient.");
        JsonNode oldJson = JsonSerializer.SerializeToNode(airborne)!;
        JsonNode oldFlight = oldJson["PrimaryEffects"]!;
        JsonObject oldWeapon = oldFlight["Slots"]!.AsArray().OfType<JsonObject>().Single(entry => entry.ContainsKey("WeaponSelector"));
        oldWeapon.Remove("TargetSlot");
        oldWeapon.Remove("Fragments");
        oldFlight["Draws"]!.AsArray().OfType<JsonObject>().Single(entry => entry.ContainsKey("WeaponSelector")).Remove("Basis");
        Ff7BattleSession earlier = Session(throwing, oldJson.Deserialize<Ff7BattleSnapshot>()!);
        AdvanceUntil(earlier, battle => battle.Action is null);
        Check(earlier.Capture().Inventory.Single(item => item.ItemId == 129).Quantity == 1, "An older flight without a target slot must finish without throwing a second weapon.");
        AdvanceUntil(thrown, battle => battle.PrimaryEffects?.ImpactTargets == 0x10);
        Check(thrown.PrimaryEffects!.PositionedSounds.Any(cue => cue.Sound == 18), "Thrown blade contact must play the weapon sound once at its frozen target.");

        Ff7Progress coin = Equip(0x27, 0xFFFFFF) with { Gil = 1200 };
        Ff7BattleSession paid = Ready(coin, hp: 100);
        Ff7BattleCommandOption amount = paid.Commands(0).Single(option => option.Command == Ff7BattleCommand.Coin);
        Check(amount is { MaximumCoinUnits: 120, ValidTargets: 0x30, AllTargets: true } && !paid.Submit(0, Ff7BattleCommand.Coin, 121, 0x30) && !paid.Submit(0, Ff7BattleCommand.Coin, 43, 0x10), "Coin must reject unaffordable or partial enemy-group submissions.");
        uint secondHp = paid.Actors.Single(actor => actor.Actor.Slot == 5).Actor.HitPoints;
        Check(paid.Submit(0, Ff7BattleCommand.Coin, 43, 0x30), "Coin must accept the requested affordable amount.");
        AdvanceUntil(paid, battle => battle.LastHit is { Source: 0, Target: 5 });
        Check(paid.Actors.Single(actor => actor.Actor.Slot == 4).Actor.HitPoints == 78 && paid.Actors.Single(actor => actor.Actor.Slot == 5).Actor.HitPoints == secondHp - 22, $"Coin must round up the selected payment divided over the resolved enemy group (target 4: {paid.Actors.Single(actor => actor.Actor.Slot == 4).Actor.HitPoints}; target 5: {secondHp} to {paid.Actors.Single(actor => actor.Actor.Slot == 5).Actor.HitPoints}; contact: {paid.LastHit}).");
        Check(BinaryPrimitives.ReadUInt32LittleEndian(paid.Capture().AiGlobalMemory!.AsSpan(0x38)) == 770, "Coin must debit exactly 430 gil from the encounter economy.");

        AdvanceUntil(paid, battle => battle.PrimaryEffects?.Draws.OfType<Ff7BattlePrimaryResourceProjectileDraw>().Any(draw => draw.WeaponSelector is null) == true);
        Check(paid.PrimaryEffects!.Draws.OfType<Ff7BattlePrimaryResourceProjectileDraw>().Count() == 2, "Coin must begin with one pair of projectiles.");
        Ff7BattleSession restoredPayment = Session(coin, JsonSerializer.Deserialize<Ff7BattleSnapshot>(JsonSerializer.Serialize(paid.Capture()))!);
        AdvanceUntil(paid, battle => battle.PrimaryEffects?.ImpactTargets == 0x30);
        AdvanceUntil(restoredPayment, battle => battle.PrimaryEffects?.ImpactTargets == 0x30);
        Check(paid.Tick == restoredPayment.Tick && BinaryPrimitives.ReadUInt32LittleEndian(restoredPayment.Capture().AiGlobalMemory!.AsSpan(0x38)) == 770, "Restoring the active Coin volley must preserve contact timing without repeating payment.");

        WeakReference[] retired = new WeakReference[16];
        for (int i = 0; i < retired.Length; i += 2)
        {
            (retired[i], retired[i + 1]) = CaptureFlight((i & 2) != 0);
        }
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Check(retired.All(reference => !reference.IsAlive), "The shared resources retained a projectile packet or battle session after release.");
        GC.KeepAlive(animations);

        [MethodImpl(MethodImplOptions.NoInlining)]
        (WeakReference Session, WeakReference Packet) CaptureFlight(bool useCoin)
        {
            Ff7BattleSession battle = Ready(useCoin ? coin : throwing, hp: 1000);
            bool submitted = useCoin ? battle.Submit(0, Ff7BattleCommand.Coin, 43, 0x30) : battle.Submit(0, Ff7BattleCommand.Throw, 129, 0x10);
            Check(submitted, "Could not start the projectile lifetime check.");
            AdvanceUntil(battle, current => current.PrimaryEffects?.Draws.OfType<Ff7BattlePrimaryResourceProjectileDraw>().Any() == true);
            WeakReference packet = new(battle.PrimaryEffects!.Draws.OfType<Ff7BattlePrimaryResourceProjectileDraw>().First());
            AdvanceUntil(battle, current => current.Action is null);
            return (new(battle), packet);
        }

        Ff7Progress mimic = Equip(0x2B, otherMateria: 0x31);
        Ff7BattleSession originalSpell = Ready(mimic, hp: 1000);
        Ff7BattleCommandOption fire = originalSpell.Commands(0).Single(option => option.Command == Ff7BattleCommand.Magic);
        Check(originalSpell.Submit(0, Ff7BattleCommand.Magic, fire.Argument, 0x10), "The recorded native spell must submit normally before Mime.");
        AdvanceUntil(originalSpell, battle => battle.Capture().MimeHistory is not null && battle.Action is null);
        Ff7BattleSnapshot history = JsonSerializer.Deserialize<Ff7BattleSnapshot>(JsonSerializer.Serialize(originalSpell.Capture()))!;
        history.Actors[0] = history.Actors[0] with { Gauge = ushort.MaxValue, AwaitingTurn = true };
        Ff7BattleSession mimed = Session(mimic, history);
        int mp = mimed.Actors[0].Actor.MagicPoints;
        long previousContact = mimed.LastHit!.Tick;
        Check(mimed.Submit(0, Ff7BattleCommand.Mime, 0, 1), "Mime must accept a native player invocation with its retained action history.");
        AdvanceUntil(mimed, battle => battle.LastHit is { Source: 0, Target: 4 } hit && hit.Tick > previousContact);
        Check(mimed.Action?.Command.MimeSource is { SourceSlot: 0, Command: 2 } && mimed.Actors[0].Actor.MagicPoints == mp, "Mime must replay the native spell without spending MP a second time.");

        Ff7Progress auto = Equip(0x18, 0xFFFFFF, otherMateria: 0x2B) with { Gil = 1200 };
        Ff7CharacterState[] caster = auto.Characters.ToArray();
        byte[] gear = caster[0].NativeRecord.ToArray();
        ReadOnlyMemory<byte> weapons = kernel[5].Data;
        gear[28] = (byte)Enumerable.Range(0, 32).First(index => (weapons.Span[index * 44 + 28], weapons.Span[index * 44 + 29]) is (6, 7) or (2, 3));
        BinaryPrimitives.WriteUInt32LittleEndian(gear.AsSpan(96), 0xFFFFFF27);
        caster[0] = caster[0] with { NativeRecord = gear };
        auto = auto with { Characters = caster };
        Ff7BattleSession payment = Ready(auto, hp: 1000);
        Check(payment.Submit(0, Ff7BattleCommand.Coin, 11, 0x30), "Coin must be submitted before setting up the Counter-linked Mime.");
        AdvanceUntil(payment, battle => battle.Capture().MimeHistory is { Length: 1 } && battle.Action is null);
        Ff7BattleSnapshot pending = payment.Capture();
        SceneBattleAttack machineGun = payment.Data.Attacks.Single(attack => attack.Id == 0x110);
        Ff7BattleQueuedCommand enemy = new(2, 4, 0x20, (ushort)machineGun.Slot, 1, machineGun.Id);
        pending.Actors[0] = pending.Actors[0] with { AwaitingTurn = true, Gauge = ushort.MaxValue };
        int attacker = Array.FindIndex(pending.Actors, actor => actor.Actor.Slot == 4);
        pending.Actors[attacker] = pending.Actors[attacker] with { Actor = pending.Actors[attacker].Actor with { Statuses = 0 }, Timers = default };
        pending = pending with { Queue = Ff7BattleCommandQueue.Enqueue(pending.Queue, enemy) };
        Ff7BattleSession copiedPayment = Session(auto, pending);
        AdvanceUntil(copiedPayment, battle => battle.Capture().Queue.Slots.Any(slot => slot?.Command is { CommandId: 0x0C, EquipmentReaction: Ff7EquipmentReactionTrigger.OnHit }));
        Ff7BattleSnapshot pendingMime = JsonSerializer.Deserialize<Ff7BattleSnapshot>(JsonSerializer.Serialize(copiedPayment.Capture()))!;
        Ff7BattleSession autoMime = Session(auto, pendingMime);
        AdvanceUntil(autoMime, battle => battle.Action is { Applied: true, Command: { Priority: 1, CommandId: 7, MimeSource: { Command: 7, Argument: 11 } } });
        Check(BinaryPrimitives.ReadUInt32LittleEndian(autoMime.Capture().AiGlobalMemory!.AsSpan(0x38)) == 1090 && autoMime.Actors[0].Gauge == ushort.MaxValue, "A restored Counter Mime must copy Coin without a second gil debit or ATB payment.");

        Ff7Progress megaMime = Equip(0x0C, otherMateria: 0x2B);
        Ff7BattleSnapshot slashReady = Ready(megaMime, hp: 1000).Capture();
        int other = Array.FindIndex(slashReady.Actors, actor => actor.Actor.Slot == 5);
        slashReady.Actors[other] = slashReady.Actors[other] with { Actor = slashReady.Actors[other].Actor with { HitPoints = 1000, MaxHitPoints = 1000, Statuses = Ff7NativeBattleActionResolver.Sleep } };
        Ff7BattleSession slashed = Session(megaMime, slashReady);
        Check(slashed.Submit(0, Ff7BattleCommand.SlashAll, 0, 0x30), "Mega All must provide Slash-All before Mimic can capture it.");
        AdvanceUntil(slashed, battle => battle.Capture().MimeHistory is { Length: 1 } && battle.Action is null);
        Ff7BattleSnapshot slashHistory = slashed.Capture();
        slashHistory.Actors[0] = slashHistory.Actors[0] with { Gauge = ushort.MaxValue, AwaitingTurn = true };
        uint[] previousHp = slashHistory.Actors.Where(actor => actor.Actor.Slot >= 4).Select(actor => actor.Actor.HitPoints).ToArray();
        Ff7BattleSession slashMime = Session(megaMime, slashHistory);
        Check(slashMime.Submit(0, Ff7BattleCommand.Mime, 0, 1), "Mime must accept Slash-All history.");
        AdvanceUntil(slashMime, battle => battle.Action is { Applied: true, Command: { CommandId: 0x18, TargetMask: 0x30, MimeSource: { Command: 0x18 } } });
        Check(slashMime.Actors.Where(actor => actor.Actor.Slot >= 4).Zip(previousHp).All(pair => pair.First.Actor.HitPoints < pair.Second), "Mimed Slash-All must retain both enemy contacts.");
        Check(slashMime.Actors[0].AllUses!.SequenceEqual(slashHistory.Actors[0].AllUses!), "Mimed Slash-All must not consume any group stock.");

        CheckRetargetedThrow();

        void CheckRetargetedThrow()
        {
            Ff7Progress equipped = Equip(0x27, otherMateria: 0x2B) with { Inventory = [new(129, 1)] };
            Ff7BattleSession ready = Ready(equipped, hp: 1000);
            Check(ready.Submit(0, Ff7BattleCommand.Throw, 129, 0x10), "Throw must initially accept the selected enemy.");
            Ff7BattleSnapshot queued = ready.Capture();
            int selected = Array.FindIndex(queued.Actors, actor => actor.Actor.Slot == 4);
            int replacement = Array.FindIndex(queued.Actors, actor => actor.Actor.Slot == 5);
            Ff7BattleActorState originalTarget = queued.Actors[selected];
            queued.Actors[selected] = originalTarget with { Actor = originalTarget.Actor with { Conditions = originalTarget.Actor.Conditions & ~8U } };
            queued.Actors[replacement] = queued.Actors[replacement] with { Actor = queued.Actors[replacement].Actor with { HitPoints = 1000, MaxHitPoints = 1000 } };
            Ff7BattleSession redirected = Session(equipped, queued);
            AdvanceUntil(redirected, battle => battle.Action is { Applied: false, Command: { CommandId: 8, TargetMask: 0x20 } });
            Ff7BattleSnapshot pendingHit = JsonSerializer.Deserialize<Ff7BattleSnapshot>(JsonSerializer.Serialize(redirected.Capture()))!;
            Ff7BattleSnapshot withoutSelection = pendingHit with { Action = pendingHit.Action! with { MimeTargets = 0 } };
            Ff7BattleSession previous = Session(equipped, JsonSerializer.Deserialize<Ff7BattleSnapshot>(JsonSerializer.Serialize(withoutSelection)));
            AdvanceUntil(previous, battle => battle.LastHit is { Source: 0, Target: 5 });
            Check(previous.Capture().MimeHistory is [{ TargetMask: 0x20 }], "A pending action without a recorded selection must retain its known target.");
            Ff7BattleSession resumed = Session(equipped, pendingHit);
            AdvanceUntil(resumed, battle => battle.PrimaryEffects?.ImpactTargets == 0x20);
            Check(resumed.LastHit is { Source: 0, Target: 5 } && resumed.Action?.MimeTargets == 0 && resumed.Capture().MimeHistory is [{ Command: 8, Argument: 129, TargetMask: 0x10 }], "Mime must remember the submitted mask even though Throw hit the replacement.");
            AdvanceUntil(resumed, battle => battle.Action is null);

            Ff7BattleSnapshot replay = resumed.Capture();
            replay.Actors[0] = replay.Actors[0] with { Gauge = ushort.MaxValue, AwaitingTurn = true };
            replay.Actors[selected] = replay.Actors[selected] with { Actor = replay.Actors[selected].Actor with { Conditions = originalTarget.Actor.Conditions } };
            Ff7BattleSession mime = Session(equipped, replay);
            Check(mime.Submit(0, Ff7BattleCommand.Mime, 0, 1), "Mime must admit Throw history after the last weapon has been spent.");
            AdvanceUntil(mime, battle => battle.PrimaryEffects?.ImpactTargets == 0x10);
            Check(mime.Action?.Command is { CommandId: 8, Argument: 129, TargetMask: 0x10, MimeSource.TargetMask: 0x10 } && mime.LastHit is { Source: 0, Target: 4 }, "The repeated weapon and numerical hit must both return to the original target when it becomes available.");
            Check(!mime.Capture().Inventory.Any(item => item.ItemId == 129 && item.Quantity > 0), "Repeating Throw must leave the single inventory debit intact.");

            Ff7BattleQueuedCommand automatic = new(2, 0, (byte)Ff7BattleCommand.Throw, 129, 0);
            Ff7BattleSession unselected = Session(equipped, queued with { Queue = Ff7BattleCommandQueue.Enqueue(Ff7BattleCommandQueueState.Create(), automatic) });
            AdvanceUntil(unselected, battle => battle.LastHit is { Source: 0, Target: 5 });
            Check(unselected.Capture().MimeHistory is [{ Command: 8, TargetMask: 0x20 }], "An automatic Throw with no original mask must retain its first resolved target.");

            Ff7BattleSession spell = Ready(mimic, hp: 1000);
            Check(spell.Submit(0, Ff7BattleCommand.Magic, fire.Argument, 0x10), "The original target must also accept a resident spell.");
            Ff7BattleSnapshot waiting = spell.Capture();
            waiting.Actors[selected] = waiting.Actors[selected] with { Actor = waiting.Actors[selected].Actor with { Conditions = originalTarget.Actor.Conditions & ~8U } };
            Ff7BattleSession deferred = Session(mimic, waiting);
            AdvanceUntil(deferred, battle => battle.LastHit is { Source: 0, Target: 5 });
            Check(deferred.Capture().MimeHistory is [{ Command: 2, TargetMask: 0x10 }], "Deferring target resolution until after cast payment must preserve the initial Mime selection.");
        }

        const int conformerWeapon = 100;
        Check(Ff7KernelTextResources.Load(installation).ItemNames[128 + conformerWeapon] == "Conformer" && kernel[5].Data.Span[44 * conformerWeapon + 2] == 0xA3, "The selected original weapon must own the A3 damage formula.");
        Ff7BattleHit low = ConformerHit(Ff7BattleCommand.Attack, 20);
        Ff7BattleHit high = ConformerHit(Ff7BattleCommand.Attack, 60);
        Ff7BattleHit morphAtLevel = ConformerHit(Ff7BattleCommand.Morph, 60);
        Check(!low.Damage.Missed && !high.Damage.Missed && high.Damage.Damage > low.Damage.Damage * 2, "Conformer must take physical Attack power from the selected enemy level.");
        Check(morphAtLevel.Damage == high.Damage, "Conformer's late enemy-level operand must replace Morph's normal power reduction.");

        Ff7BattleSession conformerGroup = ConformerBattle(Ff7BattleCommand.SlashAll, 20, 61);
        Check(conformerGroup.Submit(0, Ff7BattleCommand.SlashAll, 0, 0x30), "Conformer must admit the resident's fixed weapon group.");
        AdvanceUntil(conformerGroup, battle => battle.LastHit is { Source: 0, Target: 5 });
        uint[] damage = conformerGroup.Actors.Where(actor => actor.Actor.Slot >= 4).Select(actor => 1000 - actor.Actor.HitPoints).ToArray();
        Check(damage.Length == 2 && damage.Min() > 0 && damage.Max() - damage.Min() <= damage.Max() / 8, "Conformer must use the same truncated enemy-level average for both contacts in a group.");

        Ff7BattleHit ConformerHit(Ff7BattleCommand action, ushort targetLevel)
        {
            Ff7BattleSession encounter = ConformerBattle(action, targetLevel, 30);
            Check(encounter.Submit(0, action, 0, 0x10), $"Conformer must admit the native {action} command.");
            AdvanceUntil(encounter, battle => battle.LastHit is { Source: 0, Target: 4 });
            return encounter.LastHit!;
        }

        Ff7BattleSession ConformerBattle(Ff7BattleCommand command, ushort firstLevel, ushort secondLevel)
        {
            const int yuffie = 5;
            Ff7CharacterState[] characters = original.Progress.Characters.ToArray();
            Ff7CharacterState resident = characters[yuffie];
            byte[] gear = resident.NativeRecord.ToArray();
            gear[28] = conformerWeapon;
            gear[30] = byte.MaxValue;
            gear[32] |= 1;
            gear.AsSpan(64, 64).Fill(byte.MaxValue);
            BinaryPrimitives.WriteUInt32LittleEndian(gear.AsSpan(64), command == Ff7BattleCommand.SlashAll ? 0x0Cu : 0x28u);
            characters[yuffie] = resident with { Level = 1, NativeRecord = gear };
            Ff7Progress progress = original.Progress with { Party = [yuffie, 255, 255], Characters = characters };
            Ff7BattleSession initial = new(formation, progress, kernel, modifiers, 1, systemMessages: messages);
            Ff7BattleSnapshot snapshot = initial.Capture() with
            {
                Actors = initial.Actors.Select(actor => actor.Actor.Slot == 0
                    ? actor with { AwaitingTurn = true, Gauge = ushort.MaxValue }
                    : actor with { Actor = actor.Actor with { Level = actor.Actor.Slot == 4 ? firstLevel : secondLevel, HitPoints = 1000, MaxHitPoints = 1000, Defense = 0, Conditions = actor.Actor.Conditions & ~0x40u, Statuses = Ff7NativeBattleActionResolver.Sleep } }).ToArray()
            };
            return new(formation, progress, kernel, modifiers, 1, snapshot: snapshot, systemMessages: messages);
        }

        Ff7BattleSession Ready(Ff7Progress progress, uint hp)
        {
            Ff7BattleSnapshot snapshot = Session(progress).Capture();
            snapshot.Actors[0] = snapshot.Actors[0] with { Gauge = ushort.MaxValue, AwaitingTurn = true };
            int target = Array.FindIndex(snapshot.Actors, actor => actor.Actor.Slot == 4);
            snapshot.Actors[target] = snapshot.Actors[target] with { Actor = snapshot.Actors[target].Actor with { HitPoints = hp, MaxHitPoints = Math.Max(snapshot.Actors[target].Actor.MaxHitPoints, hp), Statuses = Ff7NativeBattleActionResolver.Sleep } };
            return Session(progress, snapshot);
        }

        Ff7BattleSession Session(Ff7Progress progress, Ff7BattleSnapshot? snapshot = null)
        {
            return new(formation, progress, kernel, modifiers, 1, snapshot: snapshot, animations: animations, systemMessages: messages);
        }

        Ff7Progress Equip(byte materia, uint ap = 0, byte? otherMateria = null)
        {
            Ff7CharacterState[] characters = original.Progress.Characters.ToArray();
            Ff7CharacterState actor = characters[0];
            byte[] record = actor.NativeRecord.ToArray();
            record.AsSpan(64, 64).Fill(byte.MaxValue);
            BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(64), materia | (ap << 8));
            if (otherMateria is byte linked)
            {
                record[28] = 1;
                BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(68), linked);
            }
            characters[0] = actor with { NativeRecord = record };
            return original.Progress with { Party = [0, 255, 255], Characters = characters };
        }
    }

    private static void AdvanceUntil(Ff7BattleSession battle, Func<Ff7BattleSession, bool> reached)
    {
        for (int tick = 0; tick < 1000 && !reached(battle); tick++)
        {
            battle.Advance(waitForCommand: true);
        }
        Check(reached(battle), "The original materia command did not complete.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
