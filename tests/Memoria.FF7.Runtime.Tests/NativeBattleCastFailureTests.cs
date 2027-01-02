using System.Buffers.Binary;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeBattleCastFailureTests
{
    public static void Run()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("SKIP installed enemy casting failures. MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        foreach (string language in Ff7Installation.AvailableLanguages(root))
        {
            CheckLanguage(Ff7Installation.Discover(root, language));
        }
    }

    private static void CheckLanguage(Ff7Installation installation)
    {
        using Ff7Session original = Ff7Session.NewGame(installation);
        IReadOnlyList<KernelSection> kernel = KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel).Path));
        IReadOnlyList<SceneFormation> scenes = SceneArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path));
        IReadOnlyList<short> modifiers = Ff7PcExecutableData.Load(installation).NativeMateriaStatModifiers;
        using LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleArchive).Path);
        using LgpArchive magic = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.MagicArchive).Path);
        Ff7BattleAnimationResources animations = new(archive, Ff7PcExecutableData.LoadBattlePlacement(installation), magic, Ff7PcExecutableData.LoadBattleJumpDeltas(installation), Ff7PcExecutableData.LoadBattleHitmarks(installation, magic), Ff7PcExecutableData.LoadBattleActorModelResources(installation));
        Ff7BattleSystemMessages messages = Ff7BattleSystemMessages.Load(installation);
        Ff7Progress progress = original.Progress with { Party = [0, 255, 255] };
        if (installation.Language == "en")
        {
            CheckParty();
            CheckPaidEnemySpell();
        }
        int tested = 0;
        foreach (int formationId in new[] { 181, 182, 183, 229, 230, 772, 775, 807 })
        {
            SceneFormation formation = scenes[formationId];
            Ff7BattleCameraScriptResources cameras = Ff7BattleCameraResources.LoadScripts(installation, Ff7NativeAtb.ResolveLayout(formation.Layout, formation.BattleFlags, false));
            Ff7BattleSession Open(Ff7BattleSnapshot? snapshot = null) => new(formation, progress, kernel, modifiers, 1, snapshot: snapshot, animations: animations, cameraScripts: cameras, systemMessages: messages, installation: installation, japaneseText: installation.Language == "ja");
            Ff7BattleSession originalBattle = Open();
            ushort id = formationId switch { 772 or 775 => 0x2E8, 807 => 0x373, _ => 0x271 };
            SceneBattleAttack attack = originalBattle.Data.Attacks.Single(row => row.Id == id);
            if (id == 0x373 && installation.Language != "fr")
            {
                Check(attack.Data.CastingCost == 0 && attack.Data.DamageCalculation != byte.MaxValue, "Only the installed French Reno record should have an undefined formula.");
                continue;
            }
            Check(attack.Data.CastingCost == ushort.MaxValue && attack.Data.DamageCalculation == byte.MaxValue, $"Expected an unavailable record for {id:X}.");
            foreach (SceneBattleEnemy prototype in originalBattle.Data.Enemies.Where(enemy => enemy.Attacks.Any(link => link.AttackId == id)))
            {
                int slot = prototype.FormationSlot + 4;
                Ff7BattleSnapshot entry = originalBattle.Capture() with { Intro = null, Random = new([1, 0, 0, 0, 0, 0, 0, 0]) };
                int actorIndex = Array.FindIndex(entry.Actors, actor => actor.Actor.Slot == slot);
                Ff7BattleActorState actor = entry.Actors[actorIndex];
                Ff7BattleQueuedCommand command = new(2, slot, 0xFF, 0, 0);
                if (id == 0x271)
                {
                    actor = actor with { Actor = actor.Actor with { HitPoints = actor.Actor.MaxHitPoints / 2 } };
                }
                else if (id == 0x373)
                {
                    entry.AiGlobalMemory![1] = 0x21;
                    actor = actor with { Actor = actor.Actor with { LastMagicAttackerMask = 1 } };
                    entry.Actors[actorIndex] = actor;
                    Ff7BattleAiContext context = new(slot, entry.Actors.Select(x => x.Actor).ToArray(), entry.AiMasks!.Value.Targetable, 0, Callback: 5, GlobalMemory: entry.AiGlobalMemory);
                    Ff7BattleAiResult counter = Ff7BattleAi.RunActorCallback(context, actor.AiMemory, originalBattle.Data, new(kernel[2].Data.Span, entry.Random), kernel[1].Data);
                    Check(counter.LocalMemory[4] == 1, "Reno did not retain the caster in its magic counter.");
                    actor = actor with { AiMemory = counter.LocalMemory };
                }
                else
                {
                    command = new(2, slot, 0x20, checked((ushort)attack.Slot), 1, id);
                }
                entry.Actors[actorIndex] = actor with { Gauge = ushort.MaxValue, AwaitingTurn = true };
                Ff7BattleSession battle = Open(entry with { Queue = Ff7BattleCommandQueue.Enqueue(Ff7BattleCommandQueueState.Create(), command) });
                bool selected = false;
                for (int tick = 0; tick < 180 && battle.Message is null; tick++)
                {
                    battle.Advance(waitForCommand: true);
                    if (!selected && battle.Action is { Applied: false } staged)
                    {
                        Check(staged.Command.AttackId == id, $"Formation {formationId} slot {slot} queued {staged.Command.AttackId:X} instead of {id:X}.");
                        selected = true;
                        battle = Open(RoundTrip(battle));
                    }
                    Check(battle.Action is not { Applied: true, Animation: >= 0 }, $"Enemy {id:X} started the rejected animation in formation {formationId}.");
                }
                Check(selected && !string.IsNullOrWhiteSpace(battle.Message), $"Formation {formationId} did not display the MP refusal for {id:X}.");
                string actorName = battle.Name(slot);
                if (originalBattle.Data.Enemies.Count(enemy => enemy.Placement.EnemyId == actor.Identity) > 1)
                {
                    actorName += $" {(char)('A' + actor.Actor.Variant)}";
                }
                Check(battle.Message == messages.FormatEnemyInsufficientMp(actorName) && (installation.Language == "ja" || battle.Message!.Contains(actorName, StringComparison.Ordinal)), $"Wrong localized refusal for {actorName}.");
                Ff7BattleSession resumed = Open(RoundTrip(battle));
                Check(resumed.Message == battle.Message && resumed.LastHit is null && resumed.Action is null && resumed.Actors[0].Actor.HitPoints == entry.Actors[0].Actor.HitPoints, "An unpaid action left a damage contact or lost its message after restore.");
                Check(resumed.Actors[actorIndex] is { AwaitingTurn: false, Gauge: 0 } owner && owner.Actor.MagicPoints == actor.Actor.MagicPoints, "An unpaid action must release the turn without spending MP.");
                tested++;
            }
        }
        Check(tested == (installation.Language == "fr" ? 10 : 9), $"Unexpected unavailable attack bindings in {installation.Language}. Found {tested}.");
        Console.WriteLine($"{installation.Language}: {tested} enemy casting failures.");

        void CheckPaidEnemySpell()
        {
            Ff7BattleSession Open(Ff7BattleSnapshot? snapshot = null) => new(scenes[180], progress, kernel, modifiers, 1, snapshot: snapshot, systemMessages: messages, installation: installation);
            Ff7BattleSession source = Open();
            SceneBattleAttack spell = source.Data.Attacks.Single(attack => attack.Id == 0x26E);
            Check(spell.Data.CastingCost == 45, "Unexpected cost for the enemy spell.");
            Run(45, 0, contact: true);
            Run(44, 44, contact: false, message: true);
            Run(44, 44, contact: false, status: Ff7NativeBattleStatuses.Silence);
            Run(44, 44, contact: false, status: Ff7NativeBattleStatuses.Frog);
            Run(0, 0, contact: true, priority: 3);
            Run(0, 0, contact: true, status: Ff7NativeBattleStatuses.Silence, conditions: 0x400);

            void Run(ushort mp, ushort remaining, bool contact, bool message = false, uint status = 0, uint conditions = 0, byte priority = 2)
            {
                Ff7BattleSnapshot entry = source.Capture() with { Intro = null };
                Ff7BattleActorState actor = entry.Actors[1];
                int slot = actor.Actor.Slot;
                entry.Actors[1] = actor with
                {
                    Actor = actor.Actor with { MagicPoints = mp, Statuses = status, Conditions = actor.Actor.Conditions | conditions },
                    Gauge = ushort.MaxValue,
                    AwaitingTurn = true
                };
                Ff7BattleQueuedCommand command = new(priority, slot, 0x20, checked((ushort)spell.Slot), 1, spell.Id);
                Ff7BattleSession battle = Open(entry with { Queue = Ff7BattleCommandQueue.Enqueue(Ff7BattleCommandQueueState.Create(), command) });
                bool selected = false;
                for (int tick = 0; tick < 180 && (!selected || battle.Action is not null); tick++)
                {
                    battle.Advance(waitForCommand: true);
                    selected |= battle.Action?.Command.AttackId == spell.Id;
                }
                Check(selected && battle.Action is null && (battle.LastHit?.AttackId == spell.Id) == contact && (battle.Capture().Messages is { Pending.Length: > 0 }) == message && battle.Actors[1].Actor.MagicPoints == remaining,
                    $"Incorrect paid attack at {mp} MP, status {status:X}, conditions {conditions:X}, priority {priority}. Selection {selected}, contact {battle.LastHit?.AttackId:X}, message {battle.Message}, MP {battle.Actors[1].Actor.MagicPoints}.");
            }
        }

        void CheckParty()
        {
            Ff7CharacterState cloud = progress.Characters[0];
            byte[] record = cloud.NativeRecord.ToArray();
            record[28] = 4;
            record.AsSpan(64, 64).Fill(byte.MaxValue);
            BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(64), 0x31);
            BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(68), 0x4A);
            BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(72), 0x12C);
            Ff7Progress equipped = progress with { Characters = progress.Characters.Select(character => character.Id == 0 ? cloud with { NativeRecord = record } : character).ToArray() };
            SceneFormation formation = scenes[300];
            Ff7BattleCameraScriptResources cameras = Ff7BattleCameraResources.LoadScripts(installation, Ff7NativeAtb.ResolveLayout(formation.Layout, formation.BattleFlags, false));
            Ff7BattleSession Open(Ff7BattleSnapshot? snapshot = null) => new(formation, equipped, kernel, modifiers, 1, snapshot: snapshot, animations: animations, cameraScripts: cameras, systemMessages: messages, installation: installation);
            Ff7BattleSnapshot entry = Open().Capture() with { Intro = null };
            entry.Actors[0] = entry.Actors[0] with { Gauge = ushort.MaxValue, AwaitingTurn = true };
            foreach ((Ff7BattleCommand command, ushort argument, int animation) in new (Ff7BattleCommand, ushort, int)[] { (Ff7BattleCommand.Magic, 0x1B, 0x38), (Ff7BattleCommand.EnemySkill, 0, 0x37), (Ff7BattleCommand.Summon, 0x38, 0x36) })
            {
                Ff7BattleSession battle = Open(entry);
                Ff7BattleCommandOption option = battle.Commands(0).Single(candidate => candidate.Command == command && candidate.Argument == argument);
                Check(option.Cost > 0 && battle.Submit(0, command, argument, 0x10), $"Unable to queue the paid {command}.");
                Ff7BattleSnapshot queued = RoundTrip(battle);
                Ff7BattleActorState caster = queued.Actors[0];
                ushort remaining = checked((ushort)(option.Cost - 1));
                queued.Actors[0] = caster with { Actor = caster.Actor with { MagicPoints = remaining } };
                battle = Open(queued);
                bool sawRefusal = false;
                bool sawMessage = false;
                for (int tick = 0; tick < 240 && (!sawMessage || battle.Action is not null); tick++)
                {
                    battle.Advance(waitForCommand: true);
                    if (battle.Action is { InsufficientMpMessagePending: true } refusal)
                    {
                        Check(refusal.Animation == animation && battle.Message is null, $"The {command} refusal must precede the MP message.");
                        if (!sawRefusal)
                        {
                            battle = Open(RoundTrip(battle));
                            sawRefusal = true;
                        }
                    }
                    else if (!sawMessage && battle.Message is not null)
                    {
                        Check(sawRefusal && battle.Action is { Animation: 0x3B } && battle.Message == messages.ReadPlainMessage(Ff7BattleSystemMessages.InsufficientMp), $"Missing {command} refusal message or follow-up.");
                        battle = Open(RoundTrip(battle));
                        sawMessage = true;
                    }
                }
                Check(sawMessage && battle.Action is null && battle.Actors[0] is { Gauge: 0, AwaitingTurn: false } && battle.Actors[0].Actor.MagicPoints == remaining, $"Unpaid {command} did not release its turn with MP intact.");
                Check(command == Ff7BattleCommand.Summon ? battle.Actors[0].SummonUses?[(byte)argument] == 0 : battle.Actors[0].SummonUses is null, $"Incorrect summon stock after the {command} refusal.");
                Check(battle.LastHit is null && battle.Actors[1].Actor.HitPoints == entry.Actors[1].Actor.HitPoints, $"Unpaid {command} made contact.");
            }
        }
    }

    private static Ff7BattleSnapshot RoundTrip(Ff7BattleSession battle)
    {
        return JsonSerializer.Deserialize<Ff7BattleSnapshot>(JsonSerializer.SerializeToUtf8Bytes(battle.Capture()))!;
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
