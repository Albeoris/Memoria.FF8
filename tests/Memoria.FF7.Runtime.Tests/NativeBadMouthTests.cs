using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

internal static class NativeBadMouthTests
{
    public static void Run()
    {
        VerifyTimeline(1);
        VerifyTimeline(3);
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (!string.IsNullOrWhiteSpace(root))
        {
            Ff7Installation installation = Ff7Installation.Discover(root);
            Ff7BattleExplosionMesh fragments = Ff7PcExecutableData.LoadBattleBadMouth(installation);
            Check(fragments.Vertices[0] == new Vector3(-351, -252, 37) && fragments.Faces[0].A.Red == 43 && fragments.Faces.Length == 116, "Bad Mouth selected a different fragment mesh.");
            NativeSceneEffectTests.CheckInstalled(installation, 0x0A, 289, 50, Age, [(724, 0x2BC)], sourcePan: true);
            NativeSceneEffectTests.CheckInstalled(installation, 0x0A, 289, 50, Age, [(885, 0x38A)], sourcePan: true, checkResult: battle => battle.Actors[0].Actor is { HitPoints: 9999, Statuses: 0 }, messages: Ff7BattleSystemMessages.Load(installation));
        }
    }

    private static int? Age(Ff7BattlePrimaryState state) => state.Slots.OfType<Ff7BattlePrimaryBadMouthController>().FirstOrDefault()?.Age - 1;

    private static void VerifyTimeline(ushort targets)
    {
        int random = 0;
        int samples = 0;
        Vector3 Joint(int actor, int joint) => (actor, joint) switch
        {
            (4, 8) => new(-1100, -680, 1100),
            (0, 0) => new(425, -825, -721),
            (1, 0) => new(-320, -960, -1350),
            _ => throw new InvalidOperationException()
        };
        Vector3 Point(int slot, int bone, Vector3 offset)
        {
            Check(bone == 22 && offset == Vector3.Zero, "Bad Mouth changed its primary target selector.");
            samples++;
            return Joint(slot, 0);
        }
        Ff7BattlePrimaryContext context = new(Point, _ => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), () => ++random * 97 & 32767)
        {
            JointPoint = Joint,
            JointSelector = (slot, index) => slot == 0 && index == 0 ? 22 : throw new InvalidOperationException()
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleBadMouth(new(), 4, targets, 0, context.NextCrt, owner: 7);
        Check(random == 384 && state.BadMouth!.Parts[0].Velocity == new Ff7BattleParticlePoint(-17, -99, 32), $"Bad Mouth changed the initial velocity {state.BadMouth!.Parts[0]}.");
        int count = BitOperations.PopCount(targets);
        int end = count == 1 ? 79 : 83;
        int bursts = 0;
        int models = 0;
        int fragments = 0;
        for (int tick = 0; tick <= end; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasOwner(7) == (tick < end), $"Bad Mouth changed its owner lifetime on pass {tick}.");
            int mask = tick == 50 ? 1 : tick == 54 && count == 2 ? 2 : 0;
            Check(state.ImpactTargets == mask, $"Bad Mouth changed its contact order on pass {tick}.");
            Ff7BattlePrimaryBadMouthDraw[] batch = state.Draws.Cast<Ff7BattlePrimaryBadMouthDraw>().ToArray();
            models += batch.Count(draw => draw.Resource < 6);
            fragments += batch.Count(draw => draw.Resource == 8);
            foreach (Ff7BattleTimedBillboard billboard in state.SecondaryCallbacks)
            {
                Check(billboard.Bank == Ff7BattleBillboardBank.BadMouth && billboard.IsValid && billboard.Age == 0, "Bad Mouth changed the secondary bank.");
                Check(billboard.Resource == 6 ? billboard.Duration == 8 && billboard.Velocity?.Y == -20 : billboard.Resource == 7 && billboard.Duration == 6 && billboard.Velocity is null, "Bad Mouth changed secondary timing or movement.");
                bursts++;
            }
            if (tick == 0)
            {
                Check(state.SecondaryCallbacks[0] is Ff7BattleTimedBillboard { Position: { X: -1123, Y: -606, Z: 1271 } }, "Bad Mouth changed its source scatter.");
            }
            if (tick == 29)
            {
                Ff7BattlePrimaryBadMouthDraw first = batch.Single(draw => draw.Resource == 0 && draw.Age == 29);
                Check(first.Basis.Right == new Ff7BattleBraverPoint(1860, 0, 4493), $"Bad Mouth changed its orbital spin {first.Basis}.");
            }
            if (tick == 52)
            {
                Check(batch.Single(draw => draw.Resource == 8).Position == new Ff7BattleBraverPoint(420, -620, -720), "Bad Mouth changed its shatter center.");
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            if (tick == 71)
            {
                Ff7BattlePrimaryBadMouthDraw shard = batch.Single(draw => draw.Resource == 8);
                Check(shard.Parts[0].Offset == new Ff7BattleParticlePoint(-323, -408, 608) && shard.Parts[115].Offset == new Ff7BattleParticlePoint(-665, -448, 912), $"Bad Mouth changed its bounce {shard.Parts[0]} or {shard.Parts[115]}.");
            }
        }
        Check(state.BadMouth is null && random == 384 + 57 * count && samples == 14 * count && bursts == 19 * count && fragments == 20 && (count != 1 || models == 259), $"Bad Mouth consumed {random} draws with {samples} samples, {fragments} fragment draws, {models} models and {bursts} sprites.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
