using System.Buffers.Binary;
using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeSharedEffectTests
{
    public static void CheckInstalled(ushort skill, ushort? item, ushort? sound, int impactAge, Func<Ff7BattlePrimaryState, int?> age, Action<Ff7BattleSession, Ff7BattlePrimaryState, int> verify, int step = 0, Action<Ff7BattleSession, Ff7BattleSnapshot, ushort>? finish = null, Action<Ff7BattleSnapshot>? prepare = null, ushort? preferredTargets = null, ushort? expectedTargets = null, bool restoresMp = false, bool verifyPointSounds = false, Func<Ff7BattlePrimaryState, ushort>? contactMask = null, byte? fixedPan = null, ushort? cachedSecond = null)
    {
        CheckRoutes(Ff7BattleCommand.EnemySkill, skill, item is ushort id ? [id] : [], sound, impactAge, age, verify, step, finish, fixedPan, null, null, prepare: prepare, preferredTargets: preferredTargets, verifyPointSounds: sound is null || verifyPointSounds, expectedTargets: expectedTargets, restoresMp: restoresMp, contactMask: contactMask, cachedSecond: cachedSecond);
    }

    public static void CheckMagic(ushort magic, ushort? item, ushort? sound, int impactAge, Func<Ff7BattlePrimaryState, int?> age, Action<Ff7BattleSession, Ff7BattlePrimaryState, int> verify, int step = 0, Action<Ff7BattleSession, Ff7BattleSnapshot, ushort>? finish = null, byte? fixedPan = null, Action<Ff7BattleSnapshot, Ff7BattleCommand, ushort, ushort>? setup = null, ushort? contactSound = null, bool perTargetSound = false, Action<Ff7BattleSnapshot>? prepare = null, bool verifyPointSounds = false, bool requiresContact = true, ushort? cachedSecond = null)
    {
        CheckMagic(magic, item is ushort id ? [id] : [], sound, impactAge, age, verify, step, finish, fixedPan, setup, contactSound, perTargetSound, prepare, verifyPointSounds: verifyPointSounds, requiresContact: requiresContact, cachedSecond: cachedSecond);
    }

    public static void CheckMagic(ushort magic, ushort[] items, ushort? sound, int impactAge, Func<Ff7BattlePrimaryState, int?> age, Action<Ff7BattleSession, Ff7BattlePrimaryState, int> verify, int step = 0, Action<Ff7BattleSession, Ff7BattleSnapshot, ushort>? finish = null, byte? fixedPan = null, Action<Ff7BattleSnapshot, Ff7BattleCommand, ushort, ushort>? setup = null, ushort? contactSound = null, bool perTargetSound = false, Action<Ff7BattleSnapshot>? prepare = null, bool verifyPointSounds = false, bool requiresContact = true, ushort? cachedSecond = null)
    {
        CheckRoutes(Ff7BattleCommand.Magic, magic, items, sound, impactAge, age, verify, step, finish, fixedPan, setup, contactSound, perTargetSound, prepare, verifyPointSounds: verifyPointSounds, requiresContact: requiresContact, cachedSecond: cachedSecond);
    }

    public static void CheckItem(ushort item, ushort? sound, int impactAge, Func<Ff7BattlePrimaryState, int?> age, Action<Ff7BattleSession, Ff7BattlePrimaryState, int> verify, Action<Ff7BattleSession, Ff7BattleSnapshot, ushort>? finish = null, byte? fixedPan = null, Action<Ff7BattleSnapshot, Ff7BattleCommand, ushort, ushort>? setup = null, bool positioned = false, bool sourcePan = false, ushort? contactSound = null, bool restoresMp = false, bool requiresContact = true)
    {
        CheckRoutes(Ff7BattleCommand.Item, item, [item], sound, impactAge, age, verify, 0, finish, fixedPan, setup, contactSound, positioned && sound.HasValue, sourcePan: sourcePan, restoresMp: restoresMp, requiresContact: requiresContact, verifyPointSounds: sound is null);
    }

    public static void CheckAll(ushort magic, ushort sound, int impactAge, Func<Ff7BattlePrimaryState, int?> age, Action<Ff7BattleSession, Ff7BattlePrimaryState, int> verify, Action<Ff7BattleSession, Ff7BattleSnapshot, ushort>? finish = null, byte? fixedPan = null)
    {
        CheckRoutes(Ff7BattleCommand.Magic, magic, [], sound, impactAge, age, verify, 0, finish, fixedPan, null, null, linkedAll: true);
    }

    private static void CheckRoutes(Ff7BattleCommand bank, ushort skill, ushort[] items, ushort? sound, int impactAge, Func<Ff7BattlePrimaryState, int?> age, Action<Ff7BattleSession, Ff7BattlePrimaryState, int> verify, int step, Action<Ff7BattleSession, Ff7BattleSnapshot, ushort>? finish, byte? fixedPan, Action<Ff7BattleSnapshot, Ff7BattleCommand, ushort, ushort>? setup, ushort? contactSound, bool perTargetSound = false, Action<Ff7BattleSnapshot>? prepare = null, bool sourcePan = false, bool restoresMp = false, bool verifyPointSounds = false, ushort? preferredTargets = null, bool requiresContact = true, bool linkedAll = false, ushort? expectedTargets = null, Func<Ff7BattlePrimaryState, ushort>? contactMask = null, ushort? cachedSecond = null)
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine($"SKIP installed FFVII {bank} {skill:X2} because MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }

        Ff7Installation installation = Ff7Installation.Discover(root);
        using Ff7Session original = Ff7Session.NewGame(installation);
        Ff7PcExecutableData executable = Ff7PcExecutableData.Load(installation);
        IReadOnlyList<KernelSection> kernel = KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel).Path));
        SceneFormation formation = SceneArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path).FindFormation(300)!;
        using LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleArchive).Path);
        using LgpArchive magic = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.MagicArchive).Path);
        Ff7BattleAnimationResources animations = new(archive, Ff7PcExecutableData.LoadBattlePlacement(installation), magic, Ff7PcExecutableData.LoadBattleJumpDeltas(installation), Ff7PcExecutableData.LoadBattleHitmarks(installation, magic), Ff7PcExecutableData.LoadBattleActorModelResources(installation));
        Ff7BattleCameraScriptResources cameras = Ff7BattleCameraResources.LoadScripts(installation, Ff7NativeAtb.ResolveLayout(formation.Layout, formation.BattleFlags, false));
        Ff7BattleSystemMessages messages = Ff7BattleSystemMessages.Load(installation);
        Ff7BattleCommandResources commands = Ff7BattleCommandResources.Load(installation);
        Ff7CharacterState caster = original.Progress.Characters.Single(character => character.Id == 0);
        byte[] record = caster.NativeRecord.ToArray();
        record.AsSpan(64, 64).Fill(byte.MaxValue);
        if (linkedAll)
        {
            record[28] = 3;
            BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(68), 0x17);
        }
        if (bank != Ff7BattleCommand.Item)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(64), bank == Ff7BattleCommand.Magic ? 0x49u : 0x2Cu | (1u << (8 + skill)));
        }
        Ff7Progress progress = original.Progress with
        {
            Party = [0, 1, 2],
            Characters = original.Progress.Characters.Select(character => character.Id == 0 ? caster with { NativeRecord = record } : character).ToArray(),
            Inventory = items.Select(id => new Ff7InventorySlot(id, 2)).ToArray()
        };
        Ff7BattleSession Open(Ff7BattleSnapshot? saved = null) => new(formation, progress, kernel, executable.NativeMateriaStatModifiers, 1, snapshot: saved, animations: animations, cameraScripts: cameras, systemMessages: messages, commandResources: commands, installation: installation);

        if (bank != Ff7BattleCommand.Item)
        {
            Execute(bank, skill);
        }
        foreach (ushort itemId in items)
        {
            Execute(Ff7BattleCommand.Item, itemId);
        }

        void Execute(Ff7BattleCommand command, ushort argument)
        {
            string name = linkedAll ? $"All + {command} {argument:X2}" : $"{command} {argument:X2}";
            Ff7BattleSnapshot initial = Open().Capture() with { Intro = null };
            Ff7BattleActorState source = initial.Actors[0];
            initial.Actors[0] = source with { AwaitingTurn = true, Gauge = ushort.MaxValue, Actor = source.Actor with { MagicPoints = 999, MaxMagicPoints = 999 } };
            for (int index = 0; index < initial.Actors.Length; index++)
            {
                Ff7BattleActorState actor = initial.Actors[index];
                if (actor.Actor.Slot >= 4)
                {
                    initial.Actors[index] = actor with { Actor = actor.Actor with { HitPoints = 200000, MaxHitPoints = 200000 }, StatusProtection = 0 };
                }
            }
            prepare?.Invoke(initial);
            Ff7BattleSession battle = Open(initial);
            Ff7BattleCommandOption option = battle.Commands(0).Single(candidate => candidate.Command == command && candidate.Argument == argument);
            ushort targets = (ushort)(option.ValidTargets & (option.DefaultsToEnemies ? 0x3F0 : 7));
            if (preferredTargets is ushort selected)
            {
                Check(selected != 0 && (selected & targets) == selected, $"Invalid selected targets {selected:X} for {name} with mask {targets:X}.");
                targets = selected;
            }
            else if (linkedAll)
            {
                Check(option.GroupUses == 1 && BitOperations.PopCount(targets) > 1, $"{name} requires a linked All charge and multiple valid targets.");
            }
            else if (option.SelectSingle)
            {
                targets = (ushort)(targets & -targets);
            }
            if (setup is not null)
            {
                setup(initial, command, argument, targets);
                battle = Open(initial);
            }
            Check(battle.Submit(0, command, argument, targets, group: linkedAll), $"Could not submit {name}.");

            int entries = 0;
            int previousTick = -1;
            int nextContact = impactAge;
            int ticks = 0;
            long allocated = 0;
            long peak = 0;
            ushort remaining = requiresContact ? expectedTargets ?? targets : (ushort)0;
            Ff7BattleSession? restored = null;
            bool comparedNextPass = false;
            Span<byte> projectedPan = stackalloc byte[Ff7NativeAtb.SlotCount];
            while (ticks < 2400)
            {
                // The next presentation pass copies the current camera into its render slot before dispatch.
                SceneCameraPlacement camera = battle.CameraOutput;
                if (verifyPointSounds)
                {
                    ReadProjectedPan(battle, projectedPan);
                }
                byte actorPan = sourcePan ? Ff7NativeBattleSound.ActorPan(battle.ActorProjectedScreenX(0)) : (byte)64;
                long before = GC.GetAllocatedBytesForCurrentThread();
                battle.Advance(waitForCommand: true);
                long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
                allocated += bytes;
                peak = Math.Max(peak, bytes);
                ticks++;
                Ff7BattleSoundReceipt[] requests = battle.DrainSoundRequests();
                if (restored is not null)
                {
                    restored.Advance(waitForCommand: true);
                    Check(requests.SequenceEqual(restored.DrainSoundRequests()), $"{name} changed its sound requests after restoration.");
                }
                int entryIndex = 0;
                if (cachedSecond is ushort second)
                {
                    Ff7BattleSoundReceipt[] pair = requests.Where(value => value.ReleaseQueueBank is null && (value.Sound == sound || value.Sound == second)).ToArray();
                    if (pair.Length > 0)
                    {
                        Check(pair.Length == 2 && pair[0].Sound == sound && pair[1].Sound == second && pair[0].PlayCached && pair[1].PlayCached && pair[0].Pan == pair[1].Pan, $"{name} changed its cached sound pair.");
                    }
                }
                foreach (Ff7BattleSoundReceipt request in requests)
                {
                    if (command == Ff7BattleCommand.Magic && request.Sound == 496)
                    {
                        throw new InvalidOperationException($"{name} played the Enemy Skill preparation sound.");
                    }
                    if (request.Sound != sound || request.ReleaseQueueBank is not null)
                    {
                        continue;
                    }
                    ushort audibleTargets = targets;
                    if (!requiresContact && battle.Action?.PendingDamagePopups is { } ordered)
                    {
                        audibleTargets = 0;
                        foreach (Ff7BattleHit hit in ordered)
                        {
                            audibleTargets |= (ushort)(1 << hit.Target);
                        }
                    }
                    Vector3 origin = perTargetSound ? battle.PrimaryEffects!.PositionedSounds.Where(value => value.Sound == sound).ElementAt(entryIndex++).Point!.Position : TargetCenter(battle, audibleTargets);
                    byte expected = sourcePan ? actorPan : fixedPan ?? Ff7NativeBattleSound.ProjectPointPan(camera, origin);
                    Check(request.Pan == expected, $"{name} entry sound {sound} used pan {request.Pan} instead of {expected}.");
                    entries++;
                }
                if (battle.PrimaryEffects is { } primary && primary.Tick != previousTick)
                {
                    previousTick = primary.Tick;
                    if (restored is not null && !comparedNextPass)
                    {
                        Check(JsonSerializer.Serialize(primary) == JsonSerializer.Serialize(restored.PrimaryEffects), $"{name} changed the first primary callback after restoration.");
                        comparedNextPass = true;
                    }
                    int? current = age(primary);
                    if (current is int frame)
                    {
                        verify(battle, primary, frame);
                        if (verifyPointSounds)
                        {
                            foreach (Ff7BattlePrimaryPositionedSound cue in primary.PositionedSounds)
                            {
                                byte pan = cue.Actor >= 0
                                    ? projectedPan[cue.Actor]
                                    : Ff7NativeBattleSound.ProjectPointPan(camera, cue.Point!.Position);
                                Check(requests.Count(value => value.Sound == cue.Sound && value.Pan == pan && value.ReleaseQueueBank is null) == 1, $"{name} missed sound {cue.Sound} at age {frame}.");
                            }
                        }
                        if (restored is null && frame >= impactAge / 2)
                        {
                            restored = Open(JsonSerializer.Deserialize<Ff7BattleSnapshot>(JsonSerializer.SerializeToUtf8Bytes(battle.Capture()))!);
                        }
                    }
                    if (contactMask is not null)
                    {
                        ushort expected = contactMask(primary);
                        Check((expected & remaining) == expected && primary.ImpactTargets == expected, $"{name} contacted {primary.ImpactTargets:X} at {current}, expected {expected:X} within pending mask {remaining:X}.");
                        remaining &= (ushort)~expected;
                    }
                    else if (primary.ImpactTargets != 0)
                    {
                        ushort expected = step == 0 ? remaining : (ushort)(remaining & -remaining);
                        Check(current == nextContact && primary.ImpactTargets == expected, $"{name} contacted {primary.ImpactTargets:X} at {current}, expected {expected:X} at {nextContact}.");
                        if (contactSound is ushort impact)
                        {
                            Ff7BattlePrimaryPositionedSound cue = primary.PositionedSounds.Single(value => value.Sound == impact);
                            byte pan = sourcePan ? actorPan : Ff7NativeBattleSound.ProjectPointPan(camera, cue.Point!.Position);
                            Check(requests.Count(value => value.Sound == impact && value.Pan == pan) == 1, $"{name} did not play its positioned sound at contact.");
                        }
                        remaining &= (ushort)~expected;
                        nextContact += step;
                    }
                }
                if (comparedNextPass && battle.Action is null)
                {
                    break;
                }
            }
            int expectedEntries = perTargetSound ? BitOperations.PopCount(targets) : sound.HasValue ? 1 : 0;
            Check(entries == expectedEntries && remaining == 0 && comparedNextPass && battle.Action is null, $"{name} did not finish cleanly after {ticks} ticks, entry sounds {entries}, pending mask {remaining:X}.");
            Ff7BattleSnapshot result = battle.Capture();
            Check(JsonSerializer.Serialize(result) == JsonSerializer.Serialize(restored!.Capture()), $"{name} diverged after JSON restoration.");
            int mpChange = result.Actors[0].Actor.MagicPoints - initial.Actors[0].Actor.MagicPoints;
            if (linkedAll)
            {
                Check(result.Actors[0].AllUses?.GetValueOrDefault((byte)argument) == 0, $"{name} did not debit its linked All charge.");
            }
            Check(restoresMp ? mpChange > 0 : mpChange == (command == Ff7BattleCommand.Item ? 0 : -option.Cost), $"{name} spent incorrect MP.");
            foreach (ushort inventoryItem in items)
            {
                Check(result.Inventory.Single(slot => slot.ItemId == inventoryItem).Quantity == (command == Ff7BattleCommand.Item && argument == inventoryItem ? 1 : 2), $"{name} spent incorrect inventory.");
            }
            finish?.Invoke(battle, initial, expectedTargets ?? targets);
            Console.WriteLine($"{name} advanced {ticks} ticks at {allocated / ticks} B/tick, largest tick {peak} B.");
        }
    }

    public static Vector3 TargetCenter(Ff7BattleSession battle, ushort targets)
    {
        Vector3[] roots = battle.Actors.Where(actor => (targets & 1 << actor.Actor.Slot) != 0).Select(actor => battle.VisualPlacement(actor.Actor.Slot).Position).ToArray();
        int x = ((short)roots.Min(root => root.X) + (short)roots.Max(root => root.X)) / 2;
        int z = ((short)roots.Min(root => root.Z) + (short)roots.Max(root => root.Z)) / 2;
        return new(x, 0, z);
    }

    internal static void ReadProjectedPan(Ff7BattleSession battle, Span<byte> projectedPan)
    {
        // Positioned sounds run before this pass publishes its actor projections.
        foreach (Ff7BattleActorState state in battle.Actors)
        {
            int slot = state.Actor.Slot;
            projectedPan[slot] = Ff7NativeBattleSound.ActorPan(battle.ActorProjectedScreenX(slot));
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
