using System.Buffers.Binary;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class InstalledBattleCatalogTests
{
    public static void Run() => Run(false);
    public static void RunTechniques() => Run(true);

    private static void Run(bool techniques)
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
        IReadOnlyList<byte> reel = Ff7PcExecutableData.LoadBeatRushReel(installation);
        Ff7BattleSession Create(Ff7BattleSnapshot? snapshot = null) => new(formation, progress, kernel, executable.NativeMateriaStatModifiers, 1, snapshot: snapshot, animations: animations, limits: limits, beatRushSymbols: reel, cameraScripts: cameras, systemMessages: messages, commandResources: commands, installation: installation);
        Ff7BattleSnapshot entry = Create().Capture() with { Intro = null };
        List<string> errors = [];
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
        }
        if (errors.Count != 0)
        {
            throw new InvalidOperationException(string.Join(Environment.NewLine, errors));
        }

        void CheckTechniques()
        {
            byte[] weapons = [0, 32, 16, 62, 48, 87, 64, 96, 73];
            int completed = 0;
            List<string> unavailable = [];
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
                    BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(34), 0xFFF);
                    Ff7CharacterState caster = character with { NativeRecord = data };
                    progress = original.Progress with
                    {
                        Party = [character.Id, character.Id == 0 ? 1 : 0, 255],
                        Characters = original.Progress.Characters.Select(member => member.Id == character.Id ? caster : member).ToArray()
                    };
                    foreach (byte attack in Ff7NativeBattleLimits.ReadLearnedIds(caster, kernel))
                    {
                        if (limits[attack - 0x80].AdditionalEffect is 3 or 15 || limits[attack - 0x80].AdditionalEffect == 0x13 && attack != 0x95)
                        {
                            unavailable.Add(attack.ToString("X2"));
                            continue;
                        }
                        entry = Create().Capture() with { Intro = null };
                        CheckBank(Ff7BattleCommand.Limit, attack, 1);
                        completed++;
                    }
                }
            }
            Console.WriteLine($"Checked {completed} Limit actions. Separate processes: {string.Join(", ", unavailable)}.");
            foreach ((uint materia, Ff7BattleCommand command) in new (uint, Ff7BattleCommand)[] { (14, Ff7BattleCommand.SlashAll), (15, Ff7BattleCommand.DoubleCut), (0xFFFFFF0E, Ff7BattleCommand.Flash), (0xFFFFFF0F, Ff7BattleCommand.FourCut) })
            {
                byte[] data = cloud.NativeRecord.ToArray();
                data.AsSpan(64, 64).Fill(byte.MaxValue);
                BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(64), materia);
                progress = original.Progress with { Party = [0, 1, 255], Characters = original.Progress.Characters.Select(member => member.Id == 0 ? cloud with { NativeRecord = data } : member).ToArray() };
                entry = Create().Capture() with { Intro = null };
                CheckBank(command, 0, 1);
            }
        }

        void CheckBank(Ff7BattleCommand command, int start, int count)
        {
            int before = errors.Count;
            int effects = 0;
            for (ushort id = (ushort)start; id < start + count; id++)
            {
                try
                {
                    if (Execute(command, id))
                    {
                        effects++;
                    }
                }
                catch (Exception error)
                {
                    errors.Add($"{command} {id:X2}: {error.Message}");
                }
            }
            if (count > 1)
            {
                Console.WriteLine($"{command} completed {count - (errors.Count - before)}/{count}, active presentation reported by {effects}.");
            }
        }

        bool Execute(Ff7BattleCommand command, ushort id)
        {
            bool revive = command == Ff7BattleCommand.Item && id == 7 || command == Ff7BattleCommand.Magic && id is 7 or 8;
            Ff7BattleActorState[] actors = entry.Actors.ToArray();
            Ff7BattleActorState source = actors[0];
            actors[0] = source with { AwaitingTurn = true, Gauge = ushort.MaxValue, Actor = source.Actor with { HitPoints = 4000, MaxHitPoints = 9999, MagicPoints = 999, MaxMagicPoints = 999 } };
            if (revive)
            {
                actors[1] = actors[1] with { Actor = actors[1].Actor with { HitPoints = 0, Statuses = 1 } };
            }
            for (int i = 2; i < actors.Length; i++)
            {
                actors[i] = actors[i] with { Actor = actors[i].Actor with { HitPoints = 200000, MaxHitPoints = 200000 }, StatusProtection = command == Ff7BattleCommand.Limit ? Ff7NativeBattleActionResolver.Death : 0 };
            }
            Ff7BattleSession battle = Create(entry with { Actors = actors });
            Ff7BattleCommandOption option = battle.Commands(0).Single(candidate => candidate.Command == command && candidate.Argument == id);
            ushort targets = (ushort)(option.ValidTargets & (option.DefaultsToEnemies ? 0x3F0 : 7));
            if (option.SelectSingle)
            {
                targets = (ushort)(targets & -targets);
            }
            if (!battle.Submit(0, command, id, targets))
            {
                throw new InvalidOperationException("Command was offered but could not be submitted.");
            }

            bool started = false;
            bool effect = false;
            for (int tick = 0; tick < 6400; tick++)
            {
                battle.Advance(waitForCommand: true, confirmLimit: tick == 55);
                if (battle.Action is { Applied: true } action)
                {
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
                        int observed = action.RemainingWeaponHits?.Length + 1 ?? action.PendingDamagePopups?.Length ?? 1;
                        if (expected > 0 && observed != expected)
                        {
                            throw new InvalidOperationException($"Expected {expected} hits, observed {observed}.");
                        }
                        battle = Create(battle.Capture());
                    }
                    started = true;
                    effect |= action.EffectRunning;
                }
                if (battle.Action is not null || !started)
                {
                    continue;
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
                else if (command is Ff7BattleCommand.Magic or Ff7BattleCommand.Summon && battle.Actors[0].Actor.MagicPoints != 999 - option.Cost)
                {
                    throw new InvalidOperationException("MP cost mismatch.");
                }
                if (revive && (battle.Actors[1].Actor.HitPoints == 0 || (battle.Actors[1].Actor.Statuses & 1) != 0))
                {
                    throw new InvalidOperationException("KO was not cleared.");
                }
                return effect;
            }
            throw new InvalidOperationException($"Command did not finish. Last pose was {battle.Action?.Pose}.");
        }
    }
}
