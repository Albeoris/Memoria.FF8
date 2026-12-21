using Memoria.FF7.Runtime;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using System.Text.Json;

internal static class EnemyExtensionTests
{
    public static void Run()
    {
        Ff7EnemyExtensionDocument scan = Ff7EnemyExtensionDocument.Parse("""{"schemaVersion":1,"documentId":"scan","enemies":[{"enemyId":22,"scanDescription":"An iron sentinel watches the reactor's heart."}]}""");
        Ff7EnemyExtensionDocument growth = Ff7EnemyExtensionDocument.Parse("""{"schemaVersion":1,"documentId":"growth","enemies":[{"enemyId":22,"growth":{"hp":[1000000,1000000,0,0]},"drawTiers":[{"minimumDelta":0,"slots":[{"magicId":7,"resistance":0}]}]}]}""");
        Ff7EnemyExtensionCatalog catalog = new([scan, growth]);
        Ff7EnemyExtensionDocument rewards = Ff7EnemyExtensionDocument.Parse("""{"schemaVersion":1,"documentId":"rewards","enemies":[{"enemyId":22,"ff8AbilityPoints":8},{"enemyId":23,"ff8AbilityPoints":0}]}""");
        Ff7EnemyExtensionCatalog combined = new([scan, growth, rewards]);
        foreach (Ff7EnemyExtensionCatalog reduced in new[] { combined.GuestRewardsOnly(), combined.MonsterActionsOnly() })
        {
            Check(reduced.Find(22) is { Ff8AbilityPoints: 8, Growth: null, DrawTiers: null, ScanDescription: null } && reduced.Find(23)?.Ff8AbilityPoints == 0, "Both guest modes must retain authored GF AP, including zero, independently of scaling, Scan and Draw.");
        }
        Ff7EnemyExtensionDocument level = Ff7EnemyExtensionDocument.Parse("""{"schemaVersion":1,"documentId":"level","enemies":[{"enemyId":22,"scaleLevel":false}]}""");
        Check(new Ff7EnemyExtensionCatalog([scan, growth, level]).Find(22)!.ScaleLevel == false, "Explicit level policy must compose independently of growth and Draw.");
        Throws(() => new Ff7EnemyExtensionCatalog([level, level with { DocumentId = "other-level" }]), "Competing level policies must reject.");
        Check(catalog.Count == 1 && catalog.Find(22)?.ScanDescription == scan.Enemies[0].ScanDescription, "Disjoint ID-bound properties must compose.");
        growth.Enemies[0].Growth!["hp"][1] = 999;
        Ff7EnemyExtensionDelta first = catalog.Find(22)!;
        first.Growth!["hp"][1] = 10;
        first.DrawTiers![0].Slots[0] = new(1, 99);
        Check(catalog.Find(22)!.Growth!["hp"][1] == 1000000 && catalog.Find(22)!.DrawTiers![0].Slots[0].MagicId == 7, "Published catalog must not retain mutable input or leak output arrays.");
        Throws(() => new Ff7EnemyExtensionCatalog([scan, scan with { DocumentId = "other" }]), "Overlapping Scan properties must reject rather than silently overwrite.");
        Throws(() => Ff7EnemyExtensionDocument.Parse("""{"schemaVersion":1,"documentId":"a","documentId":"b","enemies":[]}"""), "Duplicate JSON properties must reject.");
        Throws(() => Ff7EnemyExtensionDocument.Parse("""{"schemaVersion":1,"documentId":"a","enemies":[{"enemyId":1,"level":99}]}"""), "A native replacement field must not masquerade as a delta.");
        Ff7EnemyExtensionDocument draw = Ff7EnemyExtensionDocument.Parse("""{"schemaVersion":1,"documentId":"draw","enemies":[{"enemyId":1,"drawTiers":[{"minimumDelta":0,"slots":[{"magicId":1,"resistance":12},{"magicId":56,"resistance":0},{"magicId":64,"resistance":0},{"magicId":79,"resistance":0}]}]}]}""");
        Ff7EnemyDrawSlot[] selections = new Ff7EnemyExtensionCatalog([draw]).Find(1)!.DrawTiers![0].Slots;
        Check(selections.Select(slot => slot.IsGuardianForce).SequenceEqual([false, false, true, true]) && selections[0].Resistance == 12, "The original selection byte distinguishes legacy spell slots from authored Guardian Forces.");
        foreach (int invalid in new[] { 0, 57, 58, 59, 60, 61, 62, 63, 80, 255 })
        {
            Throws(() => Ff7EnemyExtensionDocument.Parse($$"""{"schemaVersion":1,"documentId":"invalid-draw","enemies":[{"enemyId":1,"drawTiers":[{"minimumDelta":0,"slots":[{"magicId":{{invalid}},"resistance":0}]}]}]}"""), $"Draw selection {invalid} must be rejected.");
        }
        int[] row = [1000000, 1000000, 0, 0];
        Check(Ff7EnemyExtensionCatalog.Scale(77, 5, 20, row, 255) == 77 && Ff7EnemyExtensionCatalog.Scale(77, 20, 20, row, 255) == 77, "Baseline and lower party levels must be exact.");
        Check(Ff7EnemyExtensionCatalog.Scale(77, 100, 20, row, 255) == 154 && Ff7EnemyExtensionCatalog.Scale(0, 100, 20, row, 255) == 0, "Growth must retain its anchor and intentional zero.");
        Check(Ff7EnemyExtensionCatalog.Scale(77, 300, 20, row, 999) == 346, "Extended levels must continue growth with the original level-100 anchor.");
        Check(Ff7EnemyExtensionCatalog.Scale(200, 100, 20, row, 255) == 255, "Native storage projection must clamp without wrapping.");
        Check(Ff7EnemyExtensionCatalog.Scale(3, 98, 97, row, 255) == 4 && Ff7EnemyExtensionCatalog.Scale(3, 98, 97, [1000000, 0, 9000000, 0], 255) == 6, "Fractional growth intervals must evaluate one exact rational expression before flooring.");
        Check(Ff7EnemyExtensionCatalog.ScaleUnsigned(uint.MaxValue, 100, 20, null, int.MaxValue) == uint.MaxValue && Ff7EnemyExtensionCatalog.ScaleUnsigned(uint.MaxValue, 20, 20, row, int.MaxValue) == uint.MaxValue, "Absent rows and baseline anchors must retain unsigned source values without narrowing.");
        Check(Ff7EnemyExtensionCatalog.ScaleUnsigned(3_000_000_000, 100, 20, row, int.MaxValue) == 3_000_000_000 && Ff7EnemyExtensionCatalog.ScaleUnsigned(3_000_000_000, 100, 20, row, uint.MaxValue) == uint.MaxValue, "A projection ceiling must never lower its native anchor or wrap unsigned rewards.");
        Check(!new Ff7EnemyIntegrationContext().Effective && new Ff7EnemyIntegrationContext(EnteredFromFf8: true).Effective, "Automatic must use explicit entry provenance.");
        Check(!new Ff7EnemyIntegrationContext(Ff7EnemyIntegrationPreference.Disabled, true).Effective && new Ff7EnemyIntegrationContext(Ff7EnemyIntegrationPreference.Enabled).Effective, "Explicit preferences must override provenance.");
        InstalledInitialization();
        Console.WriteLine("FFVII enemy extension composition, arithmetic, stock identity and context checks passed.");
    }

    private static void InstalledInitialization()
    {
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(directory))
        {
            Console.WriteLine("SKIP installed enemy extension initialization: MEMORIA_FF7_GAME_DIR unset.");
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(directory);
        using Ff7Session original = Ff7Session.NewGame(installation);
        Ff7SessionSave savedWorld = original.Capture();
        WorldSwitch travel = new(new() { ActiveGame = SessionGame.Ff8, Ff8Payload = [1], Ff8PayloadFormat = "test" });
        Throws(() => travel.ToFf7(new(true), [1], "test", () => savedWorld, _ => throw new InvalidDataException("Rejected destination.")), "A failed preparation must reject the transition.");
        Check(travel.State.ActiveGame == SessionGame.Ff8 && travel.State.EnemyIntegration is null, "Rejected travel must not publish provenance.");
        travel.ToFf7(new(true), [1], "test", () => savedWorld, _ => { });
        Check(travel.State.EnemyIntegration?.Effective == true, "Successful FFVIII entry must resolve Automatic.");
        CombinedSessionSave resumed = JsonSerializer.Deserialize<CombinedSessionSave>(JsonSerializer.Serialize(travel.State))!;
        Check(resumed.EnemyIntegration?.Effective == true, "Direct resume must retain the segment activation context.");
        WorldSwitch disabledTravel = new(resumed with { EnemyIntegration = resumed.EnemyIntegration! with { Preference = Ff7EnemyIntegrationPreference.Disabled } });
        disabledTravel.ToFf8(new(true), savedWorld, (_, _) => { });
        disabledTravel.ToFf7(new(true), [1], "test", () => savedWorld, _ => { });
        Check(disabledTravel.State.EnemyIntegration is { Preference: Ff7EnemyIntegrationPreference.Disabled, Effective: false }, "An explicit disable must persist across round-trip travel.");
        IReadOnlyList<KernelSection> kernel = KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel).Path));
        Ff7PcExecutableData executable = Ff7PcExecutableData.Load(installation);
        var formations = SceneArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path));
        Ff7EnemyExtensionDocument bundled = Ff7EnemyExtensionDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "enemy-extensions.json")));
        Ff7EnemyExtensionCatalog guestRewards = new Ff7EnemyExtensionCatalog([bundled]).GuestRewardsOnly();
        foreach ((int id, uint materia, uint guardian) in new (int, uint, uint)[] { (300, 4, 2), (303, 4, 5), (324, 10, 50), (885, 1000, 0), (890, 2400, 15) })
        {
            Ff7BattleRng random = new(kernel[2].Data.Span, Ff7BattleRng.BeginBattle());
            Ff7BattleReward reward = Ff7DebugVictory.ResolveRewards(formations[id], random, ff8AbilityPoints: enemy => guestRewards.Find(enemy.EnemyId)!.Ff8AbilityPoints!.Value);
            Check(reward.AbilityPoints == materia && reward.Ff8AbilityPoints == guardian, $"Formation {id} must retain its own materia and GF AP totals.");
        }
        SceneFormation native = formations[300];
        uint originalExperience = native.EnemyRewards[0].Experience;
        SceneFormation formation = native with { EnemyRewards = native.EnemyRewards.Select(r => r with { Experience = 17, Gil = 23, AbilityPoints = 3, Items = [new(0, 63)] }).ToArray() };
        Ff7EnemyExtensionDelta[] deltas = formation.EnemyRewards.Where(e => e.EnemyId >= 0).Select(r => new Ff7EnemyExtensionDelta
        {
            EnemyId = r.EnemyId,
            ScanDescription = "A watchman in the city's iron veins.",
            Growth = new() { ["hp"] = [1000000, 1000000, 0, 0] },
            RewardGrowth = new() { ["exp"] = [1000000, 1000000, 0, 0], ["ap"] = [1000000, 1000000, 0, 0] },
            Ff8AbilityPoints = 7,
            DrawTiers = [new(0, [new(1, 0)]), new(1, [new(2, 0)])],
            ItemReplacements = [new(1, "drop", 0, 1), new(10, "drop", 0, 2)]
        }).ToArray();
        Ff7EnemyExtensionCatalog catalog = new([new(1, "test", deltas)]);
        Ff7BattleSession disabled = new(formation, original.Progress, kernel, executable.NativeMateriaStatModifiers, 1);
        int baseLevel = disabled.Data.Enemies[0].Level;
        Ff7BattleSession baseline = new(formation, original.Progress, kernel, executable.NativeMateriaStatModifiers, 1, enemyExtensions: catalog, enemyExtensionPartyLevels: [baseLevel]);
        Check(baseline.Data.Enemies[0].MaxHitPoints == disabled.Data.Enemies[0].MaxHitPoints && baseline.Data.Enemies[0].Rewards.Experience == 17 && baseline.Data.Enemies[0].Rewards.Items[0].ItemId == 0, "An enabled baseline encounter must retain native stats, rewards and item results.");
        Ff7BattleSession high = new(formation, original.Progress, kernel, executable.NativeMateriaStatModifiers, 1, enemyExtensions: catalog, enemyExtensionPartyLevels: [20, 80]);
        Check(high.EnemyExtension(4)!.Level == Math.Max((int)baseLevel, 50), "Party reference must be the floor mean of the supplied actual party, not maximum.");
        Check(high.Data.Enemies[0].MaxHitPoints > disabled.Data.Enemies[0].MaxHitPoints && high.Data.Enemies[0].Rewards.Items[0].ItemId == 2 && high.Data.Enemies[0].Rewards.Items[0].Rate == 63, "Projection must grow HP and select highest delta against the original item without modifying probability.");
        Check(formation.EnemyRewards[0].Items[0].ItemId == 0 && native.EnemyRewards[0].Experience == originalExperience, "Applying extension must not mutate source definitions.");
        Ff7BattleSnapshot snapshot = JsonSerializer.Deserialize<Ff7BattleSnapshot>(JsonSerializer.Serialize(high.Capture()))!;
        Ff7BattleSession restored = new(formation, original.Progress, kernel, executable.NativeMateriaStatModifiers, 1, snapshot: snapshot, enemyExtensions: Ff7EnemyExtensionCatalog.Empty, enemyExtensionPartyLevels: [1]);
        Check(JsonSerializer.Serialize(restored.Capture()) == JsonSerializer.Serialize(high.Capture()) && restored.Data.Enemies[0].MaxHitPoints == high.Data.Enemies[0].MaxHitPoints && restored.Data.Enemies[0].Rewards.Items[0].ItemId == 2, "Restoration must preserve resolved generation and RNG without consulting the changed catalog or party.");
        Check(baseline.EnemyExtension(4) is { AbilityPoints: 3, Ff8AbilityPoints: 7 } && restored.EnemyExtension(4) is { AbilityPoints: > 3, Ff8AbilityPoints: 7 }, "Level growth must scale only the authored materia AP channel and preserve the original GF AP award across restore.");
        Ff7BattleSnapshot terminal = snapshot with
        {
            Outcome = Ff7BattleOutcome.Victory,
            TerminalFrames = 45,
            WithdrawnMask = 1 << 4,
            Actors = snapshot.Actors.Select(actor => actor.Actor.Slot < 4 ? actor : actor with { Actor = actor.Actor with { HitPoints = 0, Statuses = actor.Actor.Statuses | Ff7NativeBattleActionResolver.Death } }).ToArray()
        };
        Ff7BattleSession victory = new(formation, original.Progress, kernel, executable.NativeMateriaStatModifiers, 1, snapshot: terminal);
        Ff7BattleReward preview = victory.PreviewVictory();
        Ff7VictoryProjection result = victory.ProjectVictory(original.Progress, 0);
        Check(preview.Ff8AbilityPoints == 7 && result.Reward.Ff8AbilityPoints == 7 && result.Reward.AbilityPoints == restored.EnemyExtension(5)!.AbilityPoints, "The restored opening battle must preview and settle both AP channels for the remaining guard after the first withdraws.");
        Ff7Progress saved = JsonSerializer.Deserialize<Ff7Progress>(JsonSerializer.Serialize(result.Progress))!;
        Ff7VictoryProjection replay = victory.ProjectVictory(saved, 0);
        Check(replay.Reward.Ff8AbilityPoints == 7 && ReferenceEquals(saved, replay.Progress), "Reloading the victory receipt must preserve GF AP without repeating settlement.");
        Ff7BattleSession extended = new(formation, original.Progress, kernel, executable.NativeMateriaStatModifiers, 1, enemyExtensions: catalog, enemyExtensionPartyLevels: [200, 220], enemyLevelRules: new(300, 150, 150));
        Check(extended.Data.Enemies[0].Level == 300 && extended.Actors.First(actor => actor.Actor.Slot == 4).Actor.Level == 300 && extended.Capture().MaximumCharacterLevel == 150, "The enemy cap, party bonus and character cap must reach the allocated battle.");
        Ff7BattleSnapshot extendedSnapshot = JsonSerializer.Deserialize<Ff7BattleSnapshot>(JsonSerializer.Serialize(extended.Capture()))!;
        Ff7BattleSession restoredExtended = new(formation, original.Progress, kernel, executable.NativeMateriaStatModifiers, 1, snapshot: extendedSnapshot, enemyLevelRules: new(1, 1, 0));
        Check(restoredExtended.Data.Enemies[0].Level == 300 && restoredExtended.Capture().MaximumCharacterLevel == 150, "The effective level and character cap must survive an encounter snapshot.");
        Ff7BattleSession limited = new(formation, original.Progress, kernel, executable.NativeMateriaStatModifiers, 1, enemyExtensions: catalog, enemyExtensionPartyLevels: [100], enemyLevelRules: new(1, 100, 0));
        Check(limited.Data.Enemies[0].Level == 1 && limited.Data.Enemies[0].MaxHitPoints == disabled.Data.Enemies[0].MaxHitPoints && limited.EnemyExtension(4)!.DrawSlots[0].MagicId == 1, "A low cap must apply below the native level, preserving anchored stats and the baseline Draw tier.");
        Ff7EnemyLevelRules campaignRules = new(1, 88, 10) { CapFixedEnemyLevels = true };
        Ff7BattleSession cappedNative = new(formation, original.Progress, kernel, executable.NativeMateriaStatModifiers, 1, enemyLevelRules: campaignRules);
        Check(cappedNative.EnemyExtension(4) is null && cappedNative.Data.Enemies[0].Level == 1 && cappedNative.Actors.First(actor => actor.Actor.Slot == 4).Actor.Level == 1 && cappedNative.Capture().MaximumCharacterLevel == 88, "Campaign level rules must reach native enemy allocation and character growth with enemy extensions disabled.");
        Ff7BattleSnapshot cappedSnapshot = JsonSerializer.Deserialize<Ff7BattleSnapshot>(JsonSerializer.Serialize(cappedNative.Capture()))!;
        Ff7BattleSession restoredNativeCap = new(formation, original.Progress, kernel, executable.NativeMateriaStatModifiers, 1, snapshot: cappedSnapshot);
        cappedNative.Advance();
        restoredNativeCap.Advance();
        Check(restoredNativeCap.Data.Enemies[0].Level == 1 && JsonSerializer.Serialize(cappedNative.Capture()) == JsonSerializer.Serialize(restoredNativeCap.Capture()), "A fixed cap and its next battle callback must survive independent snapshot restoration.");
        Ff7EnemyExtensionCatalog fixedCatalog = new([new(1, "fixed", deltas.Select(delta => delta with { ScaleLevel = false }).ToArray())]);
        Ff7BattleSession cappedFixedExtension = new(formation, original.Progress, kernel, executable.NativeMateriaStatModifiers, 1, enemyExtensions: fixedCatalog, enemyLevelRules: campaignRules);
        Check(cappedFixedExtension.EnemyExtension(4) is { Level: 1 } && cappedFixedExtension.Data.Enemies[0].MaxHitPoints == disabled.Data.Enemies[0].MaxHitPoints, "A fixed extension level must respect the campaign cap while retaining native HP and baseline behavior.");
        int activeRecord = Ff7NativeCharacterIdentity.RecordId(original.Progress.Party.First(id => id != 255));
        Ff7Progress extendedProgress = original.Progress with { Characters = original.Progress.Characters.Select(character => character.Id == activeRecord
            ? character with { Level = 300, NativeRecord = character.NativeRecord.Select((value, offset) => offset == 1 ? (byte)99 : value).ToArray() }
            : character).ToArray() };
        Ff7Progress restoredProgress = JsonSerializer.Deserialize<Ff7Progress>(JsonSerializer.Serialize(extendedProgress))!;
        restoredProgress.Validate();
        Ff7BattleSession modDisabled = new(formation, restoredProgress, kernel, executable.NativeMateriaStatModifiers, 1);
        Check(modDisabled.Actors.First(actor => actor.Actor.Slot < 3).Actor.Level == 300 && modDisabled.Capture().MaximumCharacterLevel is null, "Disabling autoleveling must keep characters' previously gained levels.");
        Ff7BattleSession cappedParty = new(formation, restoredProgress, kernel, executable.NativeMateriaStatModifiers, 1, enemyExtensions: catalog, enemyExtensionPartyLevels: [300], enemyLevelRules: new(300, 150, 30));
        Check(cappedParty.Actors.First(actor => actor.Actor.Slot < 3).Actor.Level == 150 && cappedParty.Data.Enemies[0].Level == 180 && restoredProgress.Characters.Single(character => character.Id == activeRecord).Level == 300, "The character cap must affect battle formulas and enemy scaling while retaining the earned level in the save.");
        try
        {
            Ff7NativeSaveCodec.ExportField(restoredProgress, new byte[1280], 0, 0, 0, 0, 0);
            throw new InvalidOperationException("The original save cannot encode a character above level 99.");
        }
        catch (NotSupportedException)
        {
        }
        Ff7BattleSnapshot old = disabled.Capture() with { EnemyExtensions = null, MaximumCharacterLevel = null };
        Ff7BattleSession oldRestored = new(formation, original.Progress, kernel, executable.NativeMateriaStatModifiers, 1, snapshot: old, enemyExtensions: catalog, enemyExtensionPartyLevels: [100]);
        Check(oldRestored.EnemyExtension(4) is null && oldRestored.Data.Enemies[0].MaxHitPoints == disabled.Data.Enemies[0].MaxHitPoints, "Old snapshots must not gain newly enabled scaling during restore.");
        SceneFormation unsignedFormation = formation with { EnemyRewards = formation.EnemyRewards.Select(reward =>
        {
            byte[] raw = reward.Raw.ToArray();
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(164, 4), uint.MaxValue);
            return reward with { Experience = uint.MaxValue, Gil = uint.MaxValue, Raw = raw };
        }).ToArray() };
        Ff7EnemyExtensionCatalog scanOnly = new([new(1, "unsigned-scan", deltas.Select(d => new Ff7EnemyExtensionDelta { EnemyId = d.EnemyId, ScanDescription = "An iron watchman." }).ToArray())]);
        Ff7BattleSession unsignedScan = new(unsignedFormation, original.Progress, kernel, executable.NativeMateriaStatModifiers, 1, enemyExtensions: scanOnly, enemyExtensionPartyLevels: [100]);
        Check(unsignedScan.Data.Enemies[0].MaxHitPoints == uint.MaxValue && unsignedScan.Data.Enemies[0].Rewards.Experience == uint.MaxValue && unsignedScan.Data.Enemies[0].Rewards.Gil == uint.MaxValue, "A Scan-only delta must preserve unsigned native HP and reward amounts.");
        Ff7BattleSession unsignedBaseline = new(unsignedFormation, original.Progress, kernel, executable.NativeMateriaStatModifiers, 1, enemyExtensions: catalog, enemyExtensionPartyLevels: [baseLevel]);
        Check(unsignedBaseline.Data.Enemies[0].MaxHitPoints == uint.MaxValue && unsignedBaseline.Data.Enemies[0].Rewards.Experience == uint.MaxValue, "Declared growth must leave its unsigned baseline intact before its positive delta.");
        Console.WriteLine("Installed FFVII enemy initialization, delta item/reward anchors and JSON continuation passed.");
    }

    private static void Check(bool valid, string message)
    {
        if (!valid)
        {
            throw new InvalidOperationException(message);
        }
    }

    private static void Throws(Action action, string message)
    {
        try
        {
            action();
        }
        catch (Exception exception) when (exception is InvalidDataException or System.Text.Json.JsonException)
        {
            return;
        }
        throw new InvalidOperationException(message);
    }
}
