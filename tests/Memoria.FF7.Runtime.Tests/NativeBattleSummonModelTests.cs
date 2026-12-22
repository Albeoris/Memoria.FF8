using System.Buffers.Binary;
using System.Text.Json;
using Memoria.FF7.Events;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeBattleSummonModelTests
{
    public static void Run()
    {
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(directory))
        {
            Console.WriteLine("SKIP installed FFVII summon models: MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(directory);
        Ff7BattleSummonModelResources models = Ff7PcExecutableData.LoadSummonModels(installation);
        using LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.MagicArchive).Path);
        IReadOnlyList<byte> identities = [.. Enumerable.Range(0x38, 16).Select(id => (byte)id), 0x60, 0x61];
        string[] installedBanks = identities.SelectMany(models.Banks).ToArray();
        Check(installedBanks.Length == 30 && installedBanks.Distinct(StringComparer.Ordinal).Count() == 30, "The model catalog must preserve the native selectors, both alternates, and all thirteen Knights.");
        foreach (string bank in installedBanks)
        {
            Ff7BattleSummonModel model = Ff7BattleSummonModel.Load(archive, bank);
            Check(model.Model.Bones.Count != 0 && model.Parts.Any(part => part is not null) && model.Sequence is { Clips.Count: > 0 }, $"The native summon bank {bank} must bind its authored actor and clip order.");
            for (int clip = 0; clip < model.Model.BodyClips.Count; clip++)
            {
                Check(model.Frame(clip, 0).Rotations.Count > 0, $"The native summon bank {bank} has an empty body clip.");
            }
        }
        Ff7BattleSummonModel phoenix = Ff7BattleSummonModel.Load(archive, models.Banks(0x42).Single());
        Check(phoenix.Sequence is { LoopFrom: 2 } && phoenix.Sequence.Clips.SequenceEqual(new[] { 0, 1, 2 }), "Phoenix must loop only its native final body clip.");
        Check(Ff7BattleSummonModel.Load(archive, models.Banks(0x3E).Single()).Textures.Count == 12, "Leviathan must load every authored texture from the model header.");
        using Ff7Session original = Ff7Session.NewGame(installation);
        RunCast(installation, original, models, 0x39, coldRestore: true);
        RunCast(installation, original, models, 0x42, coldRestore: true);
        RunCast(installation, original, models, 0x3D, coldRestore: true);
        RunCast(installation, original, models, 0x47, coldRestore: true);
        Console.WriteLine("PASS installed FFVII summon actors, clip sequences, and shared presentation");
    }

    private static void RunCast(Ff7Installation installation, Ff7Session original, Ff7BattleSummonModelResources models, byte attack, bool coldRestore)
    {
        Ff7SessionSave source = original.Capture();
        Ff7CharacterState cloud = source.Progress.Characters.Single(character => character.Id == 0);
        byte[] record = cloud.NativeRecord.ToArray();
        record.AsSpan(64, 64).Fill(byte.MaxValue);
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(64), (uint)(0x4A + attack - 0x38));
        Ff7Progress progress = source.Progress with
        {
            Party = attack == 0x42 ? [0, 1, 255] : [0, 255, 255],
            FullCombatEnabled = true,
            Characters = source.Progress.Characters.Select(character => character.Id == 0 ? cloud with { NativeRecord = record } : character).ToArray()
        };
        using Ff7Session entry = Ff7Session.Restore(installation, source with { Progress = progress });
        ushort formation = attack == 0x42 ? (ushort)324 : (ushort)300;
        entry.Host.StartEncounter(new FieldHostRequest(1L << 40, entry.Host.Process.Actors[0].Entity, 7, 0, new FieldBattleCommand(formation)), 0);
        Ff7SessionSave captured = entry.Capture();
        Ff7BattleSnapshot snapshot = captured.Battle! with { Intro = null };
        Ff7BattleActorState caster = snapshot.Actors[0];
        snapshot.Actors[0] = caster with { AwaitingTurn = true, Gauge = ushort.MaxValue, Actor = caster.Actor with { MagicPoints = 999, MaxMagicPoints = 999 } };
        if (attack == 0x3D)
        {
            snapshot = snapshot with { Actors = snapshot.Actors.Select(actor => actor.Actor.Slot >= 4 ? actor with { StatusProtection = Ff7NativeBattleActionResolver.Death } : actor).ToArray() };
        }
        if (attack == 0x42)
        {
            Ff7BattleActorState ally = snapshot.Actors[1];
            snapshot.Actors[1] = ally with { Actor = ally.Actor with { HitPoints = 0, Statuses = Ff7NativeBattleActionResolver.Death } };
        }
        if (attack == 0x47)
        {
            for (int index = 1; index < snapshot.Actors.Length; index++)
            {
                Ff7BattleActorState enemy = snapshot.Actors[index];
                snapshot.Actors[index] = enemy with { Actor = enemy.Actor with { HitPoints = 150_000, MaxHitPoints = 150_000 } };
            }
        }
        using Ff7Session host = Ff7Session.Restore(installation, captured with { Battle = snapshot });
        Ff7BattleSession battle = host.Battle!;
        Ff7BattleCommandOption option = battle.Commands(0).Single(command => command.Command == Ff7BattleCommand.Summon && command.Argument == attack);
        ushort singleTarget = (ushort)(option.ValidTargets & -option.ValidTargets);
        Check(battle.Submit(0, Ff7BattleCommand.Summon, attack, singleTarget), $"Summon 0x{attack:X2} must enter the normal native queue.");
        List<string> shown = [];
        int? releasedAt = null;
        bool released = false;
        bool complete = false;
        Ff7Session? restored = null;
        try
        {
            for (int update = 0; update < 6400; update++)
            {
                battle.Advance(waitForCommand: true);
                if (restored is not null)
                {
                    restored.Battle!.Advance(waitForCommand: true);
                    Check(JsonSerializer.Serialize(restored.Battle.Capture()) == JsonSerializer.Serialize(battle.Capture()), "The native summon model sequence diverged after restoring its live cursor.");
                    restored.Dispose();
                    restored = null;
                }
                if (battle.Action is { Summon.NativeModel: { } state } action)
                {
                    if (action.Summon?.Model is { ModelBank: string bank } && (shown.Count == 0 || shown[^1] != bank))
                    {
                        shown.Add(bank);
                        if (attack == 0x3D)
                        {
                            Ff7BattleSnapshot live = battle.Capture();
                            Check(action.ResolvedSummonAttack == 0x61 && live.LastHit is { AttackId: 0x61 } lance && action.Command.TargetMask == 1 << lance.Target && live.ModelPrimaryTarget == lance.Target && live.Sounds?.PreparedImpacts is [var impact] && impact.Target == lance.Target, $"Odin's lance must replace the failed group attack with one target for the camera and reaction. Mask={action.Command.TargetMask:X}, impacts={live.Sounds?.PreparedImpacts.Length}.");
                        }
                        if (coldRestore)
                        {
                            restored = Ff7Session.Restore(installation, JsonSerializer.Deserialize<Ff7SessionSave>(JsonSerializer.Serialize(host.Capture()))!);
                            coldRestore = false;
                        }
                    }
                    released |= state.Returning;
                    if (attack == 0x47 && !state.Returning)
                    {
                        Check(action.PendingDamagePopups is { Length: 26 } && !battle.DamagePopups().Any(), "Thirteen resolved Knights contacts per enemy must wait for the summon release.");
                    }
                    if (state.Returning)
                    {
                        if (attack == 0x42 && releasedAt is null)
                        {
                            Ff7BattleAiActor ally = battle.Actors[1].Actor;
                            Check(ally.HitPoints == ally.MaxHitPoints && (ally.Statuses & Ff7NativeBattleActionResolver.Death) == 0, "Phoenix must revive the fallen ally.");
                            Check(battle.DisplayedHit is { AttackId: 0x42, Target: 4 } && battle.DamagePopups().Single().Hit.Target == 4, "Phoenix revival must preserve the single enemy's damage at the summon release.");
                        }
                        if (attack == 0x3D && releasedAt is null)
                        {
                            Check(battle.DisplayedHit is { AttackId: 0x61 } lance && battle.DamagePopups().Single().Hit.Target == lance.Target, "Odin's lance must release only the selected target's damage.");
                        }
                        releasedAt ??= action.Summon!.Age;
                    }
                }
                if (released && battle.Action is null)
                {
                    complete = true;
                    break;
                }
            }
        }
        finally
        {
            restored?.Dispose();
        }
        byte selected = attack == 0x3D ? (byte)0x61 : attack;
        Check(shown.SequenceEqual(models.Banks(selected)) && complete && !coldRestore, $"Summon 0x{selected:X2} must show each original bank, release the party, and complete its action. Banks={string.Join(", ", shown)}; released={releasedAt}; complete={complete}.");
        Check(attack != 0x42 || releasedAt == 231, "Phoenix must release at its original controller boundary after the common fade.");
        Check(attack != 0x47 || releasedAt == 1146, "Knights must release at the original final controller boundary after the common fade.");
        if (attack == 0x47)
        {
            Check(battle.Capture().ReleasedDamagePopups is { Length: 26 } popups && popups.GroupBy(popup => popup.Hit.Target).All(group => group.Select(popup => popup.Sequence).SequenceEqual(Enumerable.Range(0, 13))), "Release thirteen individually staggered Knights popups on each enemy.");
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
