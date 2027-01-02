using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeSceneEffectTests
{
    public static void CheckInstalled(Ff7Installation installation, byte selector, ushort? sound, int impactAge, Func<Ff7BattlePrimaryState, int?> getAge, (int FormationId, ushort AttackId)[] attacks, ushort[]? released = null, Func<Ff7BattleSession, bool>? checkResult = null, int maxTicks = 1200, bool sourcePan = false, ushort? sourceContactSound = null, int sourceSlot = 4, Action<Ff7BattleSession>? observe = null, byte? fixedPan = null, Func<Ff7BattleSession, bool>? restoreWhen = null, ushort expectedTargets = 1, Action<Ff7BattleSnapshot>? prepare = null, Action<Ff7Progress>? configureParty = null, Ff7BattleSystemMessages? messages = null, uint? elapsedSeconds = null)
    {
        using Ff7Session original = Ff7Session.NewGame(installation);
        configureParty?.Invoke(original.Progress);
        Ff7Progress progress = elapsedSeconds.HasValue ? original.Progress with { Clock = new(elapsedSeconds.Value) } : original.Progress;
        IReadOnlyList<KernelSection> kernel = KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel).Path));
        SceneArchive scenes = SceneArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path);
        Ff7PcExecutableData executable = Ff7PcExecutableData.Load(installation);
        using LgpArchive models = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleArchive).Path);
        using LgpArchive magic = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.MagicArchive).Path);
        Ff7BattleAnimationResources animations = new(models, Ff7PcExecutableData.LoadBattlePlacement(installation), magic, Ff7PcExecutableData.LoadBattleJumpDeltas(installation), Ff7PcExecutableData.LoadBattleHitmarks(installation, magic), Ff7PcExecutableData.LoadBattleActorModelResources(installation));
        foreach ((int formationId, ushort attackId) in attacks)
        {
            SceneFormation formation = scenes.FindFormation(formationId)!;
            Ff7BattleCameraScriptResources cameras = Ff7BattleCameraResources.LoadScripts(installation, Ff7NativeAtb.ResolveLayout(formation.Layout, formation.BattleFlags, false));
            Ff7BattleSession Open(Ff7BattleSnapshot? snapshot) => new(formation, progress, kernel, executable.NativeMateriaStatModifiers, 1, snapshot: snapshot, animations: animations, cameraScripts: cameras, installation: installation, systemMessages: messages);
            CheckSceneAttack(attackId, Open, selector, sound, impactAge, getAge, released ?? [], checkResult, maxTicks, sourcePan, sourceContactSound, sourceSlot, observe, fixedPan, restoreWhen, expectedTargets, prepare);
        }
    }

    private static void CheckSceneAttack(ushort attackId, Func<Ff7BattleSnapshot?, Ff7BattleSession> open, byte selector, ushort? sound, int impactAge, Func<Ff7BattlePrimaryState, int?> getAge, ushort[] released, Func<Ff7BattleSession, bool>? checkResult, int maxTicks, bool sourcePan, ushort? sourceContactSound, int sourceSlot, Action<Ff7BattleSession>? observe, byte? fixedPan, Func<Ff7BattleSession, bool>? restoreWhen, ushort expectedTargets, Action<Ff7BattleSnapshot>? prepare)
    {
        Ff7BattleSession initial = open(null);
        SceneBattleAttack attack = initial.Data.Attacks.Single(row => row.Id == attackId);
        Check(attack.Data.AttackEffect == selector, "The original scene selector changed.");
        Ff7BattleSnapshot start = initial.Capture() with { Intro = null };
        start.Actors[0] = start.Actors[0] with { Actor = start.Actors[0].Actor with { HitPoints = 9999, MaxHitPoints = 9999 } };
        prepare?.Invoke(start);
        Ff7BattleCommandQueueState queue = Ff7BattleCommandQueue.Enqueue(start.Queue, new(2, sourceSlot, 0x20, (ushort)attack.Slot, 1, attack.Id));
        Ff7BattleSession battle = open(start with { Queue = queue });
        Ff7BattleSession? restored = null;
        bool comparedNextPass = false;
        int entries = 0;
        int contacts = 0;
        List<ushort> releases = [];
        int previous = -1;
        Span<byte> projectedPan = stackalloc byte[Ff7NativeAtb.SlotCount];
        for (int tick = 0; tick < maxTicks; tick++)
        {
            SceneCameraPlacement camera = battle.CameraOutput;
            if (!sound.HasValue)
            {
                NativeSharedEffectTests.ReadProjectedPan(battle, projectedPan);
            }
            byte actorPan = sourcePan && battle.Action is { } source ? Ff7NativeBattleSound.ActorPan(battle.ActorProjectedScreenX(source.Command.ActorSlot)) : (byte)64;
            battle.Advance(waitForCommand: true);
            observe?.Invoke(battle);
            restored?.Advance(waitForCommand: true);
            Ff7BattleSoundReceipt[] requests = battle.DrainSoundRequests();
            if (restored is not null)
            {
                Check(requests.SequenceEqual(restored.DrainSoundRequests()), $"Scene attack {attackId:X} changed sound requests after restoration.");
            }
            foreach (Ff7BattleSoundReceipt cue in requests)
            {
                if (cue.Sound == sound && cue.ReleaseQueueBank is null)
                {
                    byte expected = fixedPan ?? (sourcePan ? actorPan : Ff7NativeBattleSound.ProjectPointPan(camera, battle.VisualPlacement(0).Position with { Y = 0 }));
                    Check(cue.Pan == expected, $"Scene attack {attackId:X} used pan {cue.Pan} instead of {expected}.");
                    entries++;
                }
                if (cue.ReleaseQueueBank == 15)
                {
                    releases.Add(cue.Sound);
                }
            }
            if (battle.PrimaryEffects is { } primary && getAge(primary) is int age && previous != age)
            {
                previous = age;
                if (!sound.HasValue)
                {
                    foreach (Ff7BattlePrimaryPositionedSound effect in primary.PositionedSounds)
                    {
                        byte pan = effect.Actor >= 0
                            ? projectedPan[effect.Actor]
                            : effect.Point is { } point ? Ff7NativeBattleSound.ProjectPointPan(camera, point.Position) : effect.FallbackPan;
                        Check(requests.Any(value => value.Sound == effect.Sound && value.Pan == pan && value.ReleaseQueueBank is null), $"Scene attack {attackId:X} missed sound {effect.Sound} at age {age}.");
                    }
                }
                if (restored is not null && !comparedNextPass)
                {
                    Check(JsonSerializer.Serialize(primary) == JsonSerializer.Serialize(restored.PrimaryEffects), $"Scene attack {attackId:X} changed the first primary callback after restoration.");
                    comparedNextPass = true;
                }
                if (primary.ImpactTargets != 0)
                {
                    Check(age == impactAge && primary.ImpactTargets == expectedTargets, $"Scene attack {attackId:X} hit {primary.ImpactTargets:X} at {age}.");
                    if (sourceContactSound is ushort impact)
                    {
                        Check(requests.Count(value => value.Sound == impact && value.Pan == actorPan && value.ReleaseQueueBank is null) == 1, $"Scene attack {attackId:X} missed the source sound at contact.");
                    }
                    contacts++;
                }
            }
            if (restored is null && (restoreWhen?.Invoke(battle) ?? previous == impactAge / 2))
            {
                restored = open(JsonSerializer.Deserialize<Ff7BattleSnapshot>(JsonSerializer.SerializeToUtf8Bytes(battle.Capture()))!);
            }
            if (battle.Action is null && previous >= 0)
            {
                break;
            }
        }
        int expectedContacts = impactAge == -1 ? 0 : 1;
        Check(restored is not null && comparedNextPass && battle.Action is null && previous >= 0 && contacts == expectedContacts && entries == (sound.HasValue ? 1 : 0) && releases.SequenceEqual(released), $"Scene attack {attackId:X} did not complete. Last callback age {previous}, contacts {contacts}, sounds {entries}, releases {releases.Count}.");
        bool resolved = checkResult is null ? battle.Actors[0].Actor.HitPoints < 9999 : checkResult(battle);
        Check(resolved, $"Scene attack {attackId:X} had an unexpected result. {battle.LastHit}, status {battle.Actors[0].Actor.Statuses:X}.");
        Check(JsonSerializer.Serialize(battle.Capture()) == JsonSerializer.Serialize(restored!.Capture()), $"Scene attack {attackId:X} restoration changed the final state.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
