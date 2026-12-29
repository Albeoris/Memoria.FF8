using System.Reflection;
using System.Text.Json;
using Memoria.FF7.Events;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeBattlePartyChangeTests
{
    internal static void Run()
    {
        VerifySelectors();
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("SKIP installed party formations: MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(root);
        using Ff7Session original = Ff7Session.NewGame(installation);
        Ff7SessionSave initial = original.Capture();
        using LgpArchive archive = installation.OpenArchive(Ff7ResourceRole.FieldArchive);
        PcFieldFile packed = PcFieldFile.ReadCompressed(archive.ReadEntry(archive.Find("lastmap").Single()));
        ReadOnlySpan<byte> scripts = packed.GetSection(PcFieldSectionKind.ScriptAndText).Span;
        VerifyField(installation, initial, scripts, [0]);
        VerifyField(installation, initial, scripts, [4, 5]);
        VerifyField(installation, initial, scripts, [6, 7, 8]);

        IReadOnlyList<KernelSection> kernel = KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel).Path));
        IReadOnlyList<short> materia = Ff7PcExecutableData.Load(installation).NativeMateriaStatModifiers;
        SceneArchive scenes = SceneArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path);
        Ff7BattleEnemyGroup[]? groups = null;
        foreach ((int id, int group, int route) in new[] { (928, 0, 3), (916, 1, 2), (932, 0, 5), (920, 1, 6), (936, 2, 4) })
        {
            SceneFormation formation = scenes.FindFormation(id)!;
            Ff7BattleGuestVitalsBinding guest = new(Guid.NewGuid(), new string('A', 64), 0, 0, 0, 0, 523, 900, 45, 8, 55, 36);
            Ff7BattleSession Read(Ff7Progress progress, Ff7BattleSnapshot? snapshot = null, FieldVariables? variables = null) =>
                new(formation, progress, kernel, materia, 1, snapshot: snapshot, openingGuests: snapshot is null ? [new(guest, BaseDexterity: 57)] : null, initialSaveBank1: variables?.CopyPersistent());

            if (group == 0)
            {
                groups = null;
            }
            Ff7Progress progress = original.Progress with { EnemyGroups = groups };
            Ff7BattleSession entry = Read(progress);
            Ff7BattleSnapshot start = entry.Capture();
            Check(start.PartyChange?.Group == group && entry.RewardsSuppressed && !entry.PartyChangePending, $"Formation {id} did not select its native HP group.");
            Check(!entry.AnswerPartyChange(true), "A party change was accepted before an enemy dropped out.");
            Ff7BattleSession restored = Read(progress, Cold(start));
            Check(entry.AdvanceTurn() == restored.AdvanceTurn(), $"Formation {id} did not resume its first turn.");
            int head = Array.FindIndex(start.Actors, actor => actor.Actor.Slot == 5);
            int body = Array.FindIndex(start.Actors, actor => actor.Actor.Slot == 4);
            Ff7BattleAiActor struck = start.Actors[head].Actor;
            uint remainingHp = start.Actors[body].Actor.HitPoints - (uint)(17 + group);
            start.Actors[head] = start.Actors[head] with { Actor = struck with { Statuses = struck.Statuses | 1, Conditions = struck.Conditions & ~0x18U, HitPoints = 0 } };
            start.Actors[body] = start.Actors[body] with { Actor = start.Actors[body].Actor with { HitPoints = remainingHp } };
            Ff7BattleSession live = Read(progress, start with { AiMasks = null });
            MethodInfo counter = typeof(Ff7BattleSession).GetMethod("PublishActorCounters", BindingFlags.NonPublic | BindingFlags.Instance)!;
            counter.Invoke(live, [new Ff7BattleQueuedCommand(2, 0, 1, 0, 0x20), live.Actors[head].Actor, true, true, false]);
            for (int tick = 0; tick < 1200 && !live.PartyChangePending; tick++)
            {
                live.Advance(waitForCommand: true);
            }
            Ff7BattleSnapshot offered = live.Capture();
            Check(live.PartyChangePending && offered.AiSaveBank1![0x1CD] == route, $"Formation {id} failed to offer the AI route {route} after the head fell. Observed {offered.AiSaveBank1![0x1CD]} at {live.Tick}.");
            Ff7BattleSession accept = Read(progress, Cold(offered));
            accept.Advance();
            Check(accept.Tick == offered.Tick && accept.AdvanceTurn().Boundary == Ff7BattleTurnAdvanceBoundary.PartyChange, "A pending question advanced initiative.");
            Check(live.AnswerPartyChange(false) && !live.AnswerPartyChange(true), "Declining must consume the question once.");
            live.Advance(waitForCommand: true);
            Check(!live.PartyChangePending && live.Outcome == Ff7BattleOutcome.Fighting, "A refusal must keep the existing battle and its enemy mask.");
            Check(accept.AnswerPartyChange(true) && !accept.AnswerPartyChange(false), "Confirm must consume a restored question once.");
            for (int tick = 0; tick < 200 && !accept.ResultReady; tick++)
            {
                accept.Advance();
            }
            Check(accept.ResultReady && accept.PartyChangeAccepted && accept.PreviewVictory() is { Gil: 0, Experience: 0, AbilityPoints: 0, Ff8AbilityPoints: 0, Items.Length: 0 }, "A party change cannot grant rewards.");
            FieldVariables bank = new();
            accept.PublishNativeSaveWrites(bank);
            Check(bank.ReadByte(FieldBank.Persistent1Byte, 0xCD) == route, "The original field must read the chosen route from its persistent bank.");
            Ff7Progress settled = Cold(accept.PublishEnemyGroup(accept.ProjectVictory(progress, 1).Progress));
            settled.Validate();
            Ff7BattleSession revisit = Read(settled, variables: bank);
            Check(revisit.Actors[body].Actor.HitPoints == remainingHp && revisit.Actors[head].Actor is { HitPoints: 0 } dead && (dead.Statuses & 1) != 0 && (dead.Conditions & 0x18) == 0, $"Formation {id} lost HP or revived an enemy on return.");
            Check(revisit.GuestVitals == guest && !revisit.PartyChangePending && progress.EnemyGroups == groups, "A group return must preserve its guest and leave the previous progress untouched.");
            Check(settled.EnemyGroups!.Length == group + 1, "Each native group must retain its own enemy HP bank.");
            foreach (Ff7BattleEnemyGroup previous in groups ?? [])
            {
                Check(settled.EnemyGroups.Single(item => item.Group == previous.Group).HitPoints.SequenceEqual(previous.HitPoints), "Another enemy group overwrote a saved HP value.");
            }
            groups = settled.EnemyGroups;
            revisit.Advance(waitForCommand: true);
            Check(!revisit.PartyChangePending, "Already-dead parts must not request another exchange.");
        }
    }

    private static void VerifySelectors()
    {
        Ff7Progress progress = new() { InitialKernelData = [1], Party = [0, 255, 255], Characters = [], AvailableCharacters = 0x1F7, LockedCharacters = 1, Inventory = [], Materia = [] };
        foreach (int parameter in Enumerable.Range(0, 9))
        {
            int required = parameter switch { 1 => 1, 2 or 8 => 2, _ => 3 };
            Ff7StoryPartySelection selection = Ff7StoryPartySelection.Read(parameter);
            int[] party = [0, required >= 2 ? 1 : 255, required == 3 ? 2 : 255];
            Check(selection.Accepts(progress, party), $"Selector {parameter} rejected a legal party.");
            Check(!selection.Accepts(progress, [1, 2, 4]) && !selection.Accepts(progress, [0, 1, 1]) && !selection.Accepts(progress, [0, 3, 4]), "A locked, duplicated or unavailable member escaped validation.");
            Check(!selection.Accepts(progress, required == 3 ? [0, 1, 255] : [0, 1, 2]), "The selector accepted the wrong number of members.");
        }
    }

    private static void VerifyField(Ff7Installation installation, Ff7SessionSave source, ReadOnlySpan<byte> scripts, int[] parameters)
    {
        using Ff7Session session = Ff7Session.Restore(installation, source with { Progress = source.Progress with { Party = [0, 1, 2], AvailableCharacters = 0x1F7, LockedCharacters = 0 } });
        FieldVariables variables = session.Machine.Variables;
        variables.WriteByte(FieldBank.Persistent1Byte, 0xCC, (byte)parameters.Length);
        // Execute each installed selector branch and its own QPTY and availability updates without the intervening fade.
        List<byte> code = [0];
        (int Start, int MenuEnd, int Read, int End)[] entries = [(0x1F3E, 0x1F68, 0x1F7E, 0x2023), (0x2024, 0x203A, 0x2050, 0x213D), (0x213E, 0x2142, 0x2158, 0x2245)];
        foreach (var segment in entries.Take(parameters.Length))
        {
            code.AddRange(scripts[segment.Start..segment.MenuEnd].ToArray());
            code.AddRange(scripts[segment.Read..segment.End].ToArray());
        }
        code.AddRange([0x24, 0xFF, 0x7F, 0]);
        FieldMachine machine = new(new FieldProgram(code.ToArray(), [new ushort[32]]), variables, host: new ScriptHost(session.Host, 1));
        machine.Initialize();
        int[][] selections = [[0, 1, 2], [4, 5, 6], [7, 8, 255]];
        for (int group = 0; group < parameters.Length; group++)
        {
            for (int tick = 0; tick < 32 && session.Host.Process.Menu is not { Mode: 7, Completed: false }; tick++)
            {
                machine.AdvanceTick();
            }
            Ff7Menu menu = session.Host.Process.Menu ?? throw new InvalidOperationException("The installed selector failed to open.");
            Check(menu.Parameter == parameters[group], $"Unexpected MENU7 parameter {menu.Parameter} for party {group}.");
            if (group > 0)
            {
                Check(!session.CompleteStoryPartyMenu(menu.RequestId, selections[group - 1]), "An earlier group was selectable twice.");
            }
            Check(!session.CompleteStoryPartyMenu(menu.RequestId + 1, selections[group]) && session.CompleteStoryPartyMenu(menu.RequestId, selections[group]), "The installed menu lost ownership.");
        }
        for (int tick = 0; tick < 12; tick++)
        {
            machine.AdvanceTick();
        }
        for (int group = 0; group < parameters.Length; group++)
        {
            int[] stored = Enumerable.Range(0, 3).Select(slot => (int)variables.ReadByte(FieldBank.Persistent4Byte, (byte)(0x60 + group * 3 + slot))).ToArray();
            Check(stored.SequenceEqual(selections[group]), $"QPTY lost group {group}: {string.Join(',', stored)}.");
            FieldMachine project = new(new FieldProgram([0, 0xCA, 254, 254, 254, 0x0A, 0xFF, 0xF0, (byte)(0x60 + group * 3), (byte)(0x61 + group * 3), (byte)(0x62 + group * 3), 0], [new ushort[32]]), variables, host: new ScriptHost(session.Host, group + 2));
            project.Initialize();
            project.AdvanceTick();
            Check(session.Progress.Party.SequenceEqual(selections[group]), "PRTY did not restore the selected story identities for battle.");
        }
    }

    private sealed class ScriptHost(Ff7FieldHost host, int script) : IFieldHost
    {
        public FieldHostReply Execute(FieldHostRequest request) => host.Execute(request with { Id = ((long)script << 32) + request.Id });
    }

    private static T Cold<T>(T value) => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value))!;

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
