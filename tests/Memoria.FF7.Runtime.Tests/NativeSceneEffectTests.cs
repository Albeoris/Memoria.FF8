using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeSceneEffectTests
{
    public static void CheckInstalled(Ff7Installation installation, byte selector, ushort sound, int impactAge, Func<Ff7BattlePrimaryState, int?> getAge, (int FormationId, ushort AttackId)[] attacks, ushort[]? released = null, Func<Ff7BattleSession, bool>? checkResult = null, int maxTicks = 1200)
    {
        using Ff7Session original = Ff7Session.NewGame(installation);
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
            Ff7BattleSession Open(Ff7BattleSnapshot? snapshot) => new(formation, original.Progress, kernel, executable.NativeMateriaStatModifiers, 1, snapshot: snapshot, animations: animations, cameraScripts: cameras);
            CheckSceneAttack(attackId, Open, selector, sound, impactAge, getAge, released ?? [], checkResult, maxTicks);
        }
    }

    private static void CheckSceneAttack(ushort attackId, Func<Ff7BattleSnapshot?, Ff7BattleSession> open, byte selector, ushort sound, int impactAge, Func<Ff7BattlePrimaryState, int?> getAge, ushort[] released, Func<Ff7BattleSession, bool>? checkResult, int maxTicks)
    {
        Ff7BattleSession initial = open(null);
        SceneBattleAttack attack = initial.Data.Attacks.Single(row => row.Id == attackId);
        Check(attack.Data.AttackEffect == selector, "The original scene selector changed.");
        Ff7BattleSnapshot start = initial.Capture() with { Intro = null };
        start.Actors[0] = start.Actors[0] with { Actor = start.Actors[0].Actor with { HitPoints = 9999, MaxHitPoints = 9999 } };
        Ff7BattleCommandQueueState queue = Ff7BattleCommandQueue.Enqueue(start.Queue, new(2, 4, 0x20, (ushort)attack.Slot, 1, attack.Id));
        Ff7BattleSession battle = open(start with { Queue = queue });
        Ff7BattleSession? restored = null;
        bool comparedNextPass = false;
        int entries = 0;
        int contacts = 0;
        List<ushort> releases = [];
        int previous = -1;
        for (int tick = 0; tick < maxTicks; tick++)
        {
            SceneCameraPlacement camera = battle.CameraOutput;
            battle.Advance(waitForCommand: true);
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
                    Check(cue.Pan == Ff7NativeBattleSound.ProjectPointPan(camera, battle.VisualPlacement(0).Position with { Y = 0 }), $"Scene attack {attackId:X} must pan from its target.");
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
                if (restored is not null && !comparedNextPass)
                {
                    Check(JsonSerializer.Serialize(primary) == JsonSerializer.Serialize(restored.PrimaryEffects), $"Scene attack {attackId:X} changed the first primary callback after restoration.");
                    comparedNextPass = true;
                }
                if (age == impactAge / 2)
                {
                    restored = open(JsonSerializer.Deserialize<Ff7BattleSnapshot>(JsonSerializer.SerializeToUtf8Bytes(battle.Capture()))!);
                }
                if (primary.ImpactTargets != 0)
                {
                    Check(age == impactAge && primary.ImpactTargets == 1, $"Scene attack {attackId:X} hit {primary.ImpactTargets:X} at {age}.");
                    contacts++;
                }
            }
            if (battle.Action is null && previous >= 0)
            {
                break;
            }
        }
        Check(restored is not null && comparedNextPass && battle.Action is null && contacts == 1 && entries == 1 && releases.SequenceEqual(released), $"Scene attack {attackId:X} did not complete. Last callback age {previous}, contacts {contacts}, sounds {entries}, releases {releases.Count}.");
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
