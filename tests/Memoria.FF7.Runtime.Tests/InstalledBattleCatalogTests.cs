using System.Buffers.Binary;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static partial class InstalledBattleCatalogTests
{
    public static void Run() => Run(false);
    public static void RunTechniques() => Run(true);

    public static void CheckLimit(byte attackId, Action<Ff7BattleSession> observe, Action<Ff7BattleActorState[]>? prepare = null)
    {
        Run(true, attackId, observe, prepare);
    }

    private static void Run(bool techniques, byte? limit = null, Action<Ff7BattleSession>? observe = null, Action<Ff7BattleActorState[]>? prepare = null, TifaTest? tifa = null)
    {
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(directory))
        {
            Console.WriteLine("SKIP installed FFVII battle catalog because MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }

        Ff7Installation installation = Ff7Installation.Discover(directory);
        using Ff7Session original = Ff7Session.NewGame(installation);
        Ff7PcExecutableData executable = Ff7PcExecutableData.Load(installation);
        IReadOnlyList<KernelSection> kernel = KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel).Path));
        SceneFormation formation = SceneArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path)).Single(scene => scene.FormationId == 300);
        using LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleArchive).Path);
        using LgpArchive magic = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.MagicArchive).Path);
        Ff7BattleAnimationResources animations = new(archive, Ff7PcExecutableData.LoadBattlePlacement(installation), magic, Ff7PcExecutableData.LoadBattleJumpDeltas(installation), Ff7PcExecutableData.LoadBattleHitmarks(installation, magic), Ff7PcExecutableData.LoadBattleActorModelResources(installation));
        Ff7BattleCameraScriptResources cameras = Ff7BattleCameraResources.LoadScripts(installation, Ff7NativeAtb.ResolveLayout(formation.Layout, formation.BattleFlags, false));
        Ff7BattleSystemMessages messages = Ff7BattleSystemMessages.Load(installation);
        Ff7BattleCommandResources commands = Ff7BattleCommandResources.Load(installation);
        Ff7CharacterState cloud = original.Progress.Characters.Single(character => character.Id == 0);
        byte[] record = cloud.NativeRecord.ToArray();
        record.AsSpan(64, 64).Fill(byte.MaxValue);
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(64), 0x49);
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(68), 0x5A);
        record[28] = 4;
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(72), 0xFFFFFF2C);
        Ff7Progress progress = original.Progress with
        {
            Party = [0, 1, 255],
            BattleEscapes = 37,
            Characters = original.Progress.Characters.Select(character => character.Id == 0 ? cloud with { NativeRecord = record } : character).ToArray(),
            Inventory = Enumerable.Range(0, 70).Select(id => new Ff7InventorySlot(id, 2)).ToArray()
        };
        IReadOnlyList<Ff7BattleAttack> limits = Ff7PcExecutableData.LoadBattleLimits(installation);
        IReadOnlyList<byte> reel = Ff7PcExecutableData.LoadTifaReels(installation);
        Ff7BattleSession Create(Ff7BattleSnapshot? snapshot = null) => new(formation, progress, kernel, executable.NativeMateriaStatModifiers, 1, snapshot: snapshot, animations: animations, limits: limits, beatRushSymbols: reel, cameraScripts: cameras, systemMessages: messages, commandResources: commands, installation: installation);
        Ff7BattleSession Restore(Ff7BattleSession battle) => Create(JsonSerializer.Deserialize<Ff7BattleSnapshot>(JsonSerializer.SerializeToUtf8Bytes(battle.Capture()))!);
        Ff7BattleSnapshot entry = Create().Capture() with { Intro = null };
        List<string> errors = [];
        List<(Ff7BattleCommand Command, ushort Id, int Ticks, long Bytes, long Peak)> samples = [];
        if (techniques)
        {
            CheckTechniques();
        }
        else
        {
            CheckBank(Ff7BattleCommand.Magic, 0, 54);
            CheckBank(Ff7BattleCommand.Summon, 0x38, 16);
            CheckBank(Ff7BattleCommand.Item, 0, 70);
            CheckBank(Ff7BattleCommand.EnemySkill, 0, 24);
            Execute(Ff7BattleCommand.EnemySkill, 5, reviveAlly: true);
            formation = formation with { BattleFlags = (ushort)(formation.BattleFlags ^ 4) };
            entry = Create().Capture() with { Intro = null };
            Execute(Ff7BattleCommand.Item, 0x10);
        }
        if (errors.Count != 0)
        {
            throw new InvalidOperationException(string.Join(Environment.NewLine, errors));
        }
        foreach (var group in samples.GroupBy(sample => sample.Command))
        {
            long total = group.Sum(sample => sample.Bytes);
            int ticks = group.Sum(sample => sample.Ticks);
            var peak = group.MaxBy(sample => sample.Peak);
            Console.WriteLine($"Allocation {group.Key}, {group.Count()} actions, {ticks} ticks, {total / ticks} B/tick, largest tick {peak.Peak} B at {peak.Id:X2}.");
        }

        void CheckTechniques()
        {
            byte[] weapons = [0, 32, 16, 62, 48, 87, 64, 96, 73];
            int completed = 0;
            foreach (Ff7CharacterState character in original.Progress.Characters.Where(character => character.Id < weapons.Length))
            {
                for (byte level = 1; level <= 4; level++)
                {
                    byte[] data = character.NativeRecord.ToArray();
                    data[28] = weapons[character.Id];
                    data[30] = byte.MaxValue;
                    data.AsSpan(64, 64).Fill(byte.MaxValue);
                    data[14] = level;
                    data[15] = byte.MaxValue;
                    BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(34), character.Id == 2 ? tifa?.LearnedMask ?? 0xFFF : (ushort)0xFFF);
                    Ff7CharacterState caster = character with { NativeRecord = data };
                    progress = original.Progress with
                    {
                        Party = [character.Id, character.Id == 0 ? 1 : 0, 255],
                        Characters = original.Progress.Characters.Select(member => member.Id == character.Id ? caster : member).ToArray()
                    };
                    foreach (byte attack in Ff7NativeBattleLimits.ReadLearnedIds(caster, kernel))
                    {
                        if (attack is 0x96 or 0x98 or 0x9A || limit.HasValue && attack != limit.Value)
                        {
                            continue;
                        }
                        entry = Create().Capture() with { Intro = null };
                        CheckBank(Ff7BattleCommand.Limit, attack, 1);
                        if (limit.HasValue)
                        {
                            return;
                        }
                        completed++;
                    }
                }
            }
            if (limit.HasValue)
            {
                throw new InvalidOperationException($"FFVII Limit {limit:X2} was not selectable.");
            }
            Console.WriteLine($"Checked {completed} Limit selections including both reel processes and four transformations.");
            if (completed != 52)
            {
                throw new InvalidOperationException("The installed Limit roster changed.");
            }
            foreach (Ff7CharacterState character in original.Progress.Characters.Where(character => character.Id < weapons.Length))
            {
                foreach ((uint materia, Ff7BattleCommand command) in new (uint, Ff7BattleCommand)[] { (14, Ff7BattleCommand.SlashAll), (15, Ff7BattleCommand.DoubleCut), (0xFFFFFF0E, Ff7BattleCommand.Flash), (0xFFFFFF0F, Ff7BattleCommand.FourCut) })
                {
                    byte[] data = character.NativeRecord.ToArray();
                    data[28] = weapons[character.Id];
                    data[30] = byte.MaxValue;
                    data.AsSpan(64, 64).Fill(byte.MaxValue);
                    BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(64), materia);
                    progress = original.Progress with { Party = [character.Id, character.Id == 0 ? 1 : 0, 255], Characters = original.Progress.Characters.Select(member => member.Id == character.Id ? character with { NativeRecord = data } : member).ToArray() };
                    entry = Create().Capture() with { Intro = null };
                    CheckBank(command, 0, 1);
                }
            }
        }

        void CheckBank(Ff7BattleCommand command, int start, int count)
        {
            int before = errors.Count;
            for (ushort id = (ushort)start; id < start + count; id++)
            {
                try
                {
                    Execute(command, id);
                }
                catch (Exception error)
                {
                    errors.Add($"{command} {id:X2} for {entry.Actors[0].Identity}: {error.Message}");
                }
            }
            if (count > 1)
            {
                Console.WriteLine($"{command} completed {count - (errors.Count - before)}/{count}.");
            }
        }

        void Execute(Ff7BattleCommand command, ushort id, bool reviveAlly = false)
        {
            bool revive = reviveAlly || command == Ff7BattleCommand.Item && id == 7 || command == Ff7BattleCommand.Magic && id is 7 or 8;
            bool petrified = command == Ff7BattleCommand.Item && id == 9 || command == Ff7BattleCommand.Magic && id == 5;
            Ff7BattleActorState[] actors = entry.Actors.ToArray();
            Ff7BattleActorState source = actors[0];
            actors[0] = source with { AwaitingTurn = true, Gauge = ushort.MaxValue, Actor = source.Actor with { HitPoints = 4000, MaxHitPoints = 9999, MagicPoints = 999, MaxMagicPoints = 999 } };
            if (revive)
            {
                actors[1] = actors[1] with { Actor = actors[1].Actor with { HitPoints = 0, Statuses = 1 } };
            }
            if (petrified)
            {
                actors[1] = actors[1] with { Actor = actors[1].Actor with { Statuses = 0x4000 } };
            }
            for (int i = 2; i < actors.Length; i++)
            {
                actors[i] = actors[i] with { Actor = actors[i].Actor with { HitPoints = 200000, MaxHitPoints = 200000 }, StatusProtection = command == Ff7BattleCommand.Limit ? Ff7NativeBattleActionResolver.Death : 0 };
            }
            prepare?.Invoke(actors);
            Ff7BattleSession battle = Create(entry with { Actors = actors });
            Ff7BattleCommandOption option = battle.Commands(0).Single(candidate => candidate.Command == command && candidate.Argument == id);
            (ushort elements, uint statuses) = battle.ReadCommandResistanceProfile(0, option);
            bool accurateHint = (command, id) switch
            {
                (Ff7BattleCommand.Item, 31) => elements == 1,
                (Ff7BattleCommand.Item, 61) => statuses == 0x18CC,
                (Ff7BattleCommand.Flash, _) => (statuses & Ff7NativeBattleActionResolver.Death) != 0,
                (Ff7BattleCommand.Limit, 0x81) => statuses == Ff7NativeBattleStatuses.Paralysis,
                (Ff7BattleCommand.EnemySkill, 0) => statuses == 0x804,
                _ => true
            };
            if (!accurateHint)
            {
                throw new InvalidOperationException($"Resistance preview does not match the attack. Elements={elements:X}, statuses={statuses:X8}.");
            }
            ushort targets = (ushort)(option.ValidTargets & (option.DefaultsToEnemies ? 0x3F0 : 7));
            if (petrified || revive)
            {
                targets &= 2;
            }
            if (option.SelectSingle)
            {
                targets = (ushort)(targets & -targets);
            }
            if (!battle.Submit(0, command, id, targets))
            {
                throw new InvalidOperationException("Command was offered but could not be submitted.");
            }

            bool started = false;
            bool denied = false;
            bool reels = command == Ff7BattleCommand.Limit && id is >= 0x95 and <= 0x9B;
            int strikes = 0;
            int previousAnimation = -1;
            bool restoredPrimary = false;
            bool restoredPartialReel = false;
            long allocated = 0;
            long peak = 0;
            for (int tick = 0; tick < 6400; tick++)
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                bool confirm = battle.BeatRushSelecting && (tifa?.Confirm(battle, reel) ?? true) || battle.CaitSlotsSelecting;
                battle.Advance(waitForCommand: true, confirmLimit: confirm);
                long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
                allocated += bytes;
                peak = Math.Max(peak, bytes);
                observe?.Invoke(battle);
                if (limit.HasValue && !restoredPrimary && battle.PrimaryEffects is { HasCallbacks: true, Draws.Count: > 0 })
                {
                    battle = Restore(battle);
                    restoredPrimary = true;
                }
                denied |= battle.EscapeBlocked;
                if (reels && !restoredPartialReel && battle.BeatRushSelecting && battle.TifaReels.Count(row => row.Stopped) == 1)
                {
                    restoredPartialReel = true;
                    battle = Restore(battle);
                    battle.CancelBeatRush();
                    if (!battle.BeatRushSelecting)
                    {
                        throw new InvalidOperationException("A partially stopped Limit must remain active after restoration.");
                    }
                }
                if (battle.Action is { Applied: true } action)
                {
                    if (action.Animation != previousAnimation)
                    {
                        if (reels && action.Command.Argument != (tifa is null ? 0x95 + strikes : tifa.Hits[strikes]))
                        {
                            throw new InvalidOperationException($"Unexpected follow-up technique {action.Command.Argument:X}.");
                        }
                        if (tifa is not null)
                        {
                            restoredPrimary = false;
                        }
                        strikes++;
                        previousAnimation = action.Animation;
                    }
                    if (!started)
                    {
                        int expected = command switch
                        {
                            Ff7BattleCommand.DoubleCut or Ff7BattleCommand.SlashAll => 2,
                            Ff7BattleCommand.FourCut => 4,
                            Ff7BattleCommand.Limit when limits[id - 0x80].AdditionalEffect == 0 => limits[id - 0x80].AdditionalEffectModifier,
                            Ff7BattleCommand.Item when id == 40 => 4,
                            _ => 0
                        };
                        int observed = action.RemainingStrikes?.Length + 1 ?? action.PendingDamagePopups?.Length ?? 1;
                        if (expected > 0 && observed != expected)
                        {
                            throw new InvalidOperationException($"Expected {expected} hits, observed {observed}.");
                        }
                        battle = Restore(battle);
                    }
                    started = true;
                }
                if (battle.Action is not null || !started)
                {
                    continue;
                }
                if (reels && strikes != (tifa?.Hits.Length ?? Math.Min(7, id - 0x95 + 2)) || command == Ff7BattleCommand.DoubleCut && strikes != 2 || command == Ff7BattleCommand.FourCut && strikes != 4)
                {
                    throw new InvalidOperationException($"Unexpected number of consecutive strike animations {strikes}.");
                }
                if (command == Ff7BattleCommand.Item)
                {
                    if (battle.Capture().Inventory.Single(item => item.ItemId == id).Quantity != 1)
                    {
                        throw new InvalidOperationException("The selected item was not spent exactly once.");
                    }
                }
                else if (command == Ff7BattleCommand.Limit && battle.Actors[0].LimitGauge != 0)
                {
                    throw new InvalidOperationException("The selected Limit retained its gauge.");
                }
                else if ((command is Ff7BattleCommand.Magic or Ff7BattleCommand.Summon || command == Ff7BattleCommand.EnemySkill && id != 2) && battle.Actors[0].Actor.MagicPoints != 999 - option.Cost)
                {
                    throw new InvalidOperationException("MP cost mismatch.");
                }
                if (revive && (battle.Actors[1].Actor.HitPoints == 0 || (battle.Actors[1].Actor.Statuses & 1) != 0))
                {
                    throw new InvalidOperationException("KO was not cleared.");
                }
                if (petrified && (battle.Actors[1].Actor.Statuses & 0x4000) != 0)
                {
                    throw new InvalidOperationException("The selected remedy did not remove Petrify.");
                }
                if (command == Ff7BattleCommand.EnemySkill && !battle.DrainSoundRequests().Any(request => request.Sound == 496))
                {
                    throw new InvalidOperationException("Missing skill casting sound.");
                }
                Ff7BattleActorState caster = battle.Actors[0];
                bool correct = (command, id) switch
                {
                    (Ff7BattleCommand.Item, 0x10) => Ff7NativeBattleEscape.IsAllowed(formation) ? battle.Outcome == Ff7BattleOutcome.Escaped && !denied : battle.Outcome == Ff7BattleOutcome.Fighting && denied,
                    (Ff7BattleCommand.Item, 0x11) => (caster.Actor.Statuses & 0x100) != 0,
                    (Ff7BattleCommand.Item, 0x12) => caster is { AttackModifier: 30, MagicModifier: 30, DefensiveModifier: 30 },
                    (Ff7BattleCommand.Item, 0x13) => (caster.Actor.Statuses & 0x20000000) != 0,
                    (Ff7BattleCommand.Item, 0x38 or 0x39) => battle.LastHit?.Damage.Damage == 9999,
                    (Ff7BattleCommand.EnemySkill, 3) => caster.Actor.HitPoints == 8000,
                    (Ff7BattleCommand.EnemySkill, 4) => (caster.Actor.Statuses & 0x30100) == 0x30100,
                    (Ff7BattleCommand.EnemySkill, 5) => revive || caster.Actor.HitPoints == 9999,
                    (Ff7BattleCommand.EnemySkill, 6) => caster.DefensiveModifier == 50,
                    (Ff7BattleCommand.EnemySkill, 7) => (caster.Actor.Statuses & 0x10000000) != 0,
                    (Ff7BattleCommand.EnemySkill, 16) => battle.LastHit?.Damage.Damage == 5999,
                    (Ff7BattleCommand.EnemySkill, 18) => battle.LastHit?.Damage.Damage == 37,
                    (Ff7BattleCommand.Limit, _) when limits[id - 0x80].AdditionalEffect == 0x14 => battle.Actors[1].LimitGauge == byte.MaxValue,
                    _ => true
                };
                if (!correct)
                {
                    throw new InvalidOperationException($"Unexpected result. HP={caster.Actor.HitPoints}, status={caster.Actor.Statuses:X8}, damage={battle.LastHit?.Damage.Damage}, result={battle.Outcome}.");
                }
                samples.Add((command, id, tick + 1, allocated, peak));
                return;
            }
            throw new InvalidOperationException($"Command did not finish. Last pose was {battle.Action?.Pose}.");
        }
    }
}
