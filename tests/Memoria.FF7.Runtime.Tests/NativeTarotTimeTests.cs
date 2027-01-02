using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeTarotTimeTests
{
    public static void Run()
    {
        VerifyTimeline(0x36, 84, 110, 119);
        VerifyTimeline(0x37, 87, 115, 126);
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (!string.IsNullOrWhiteSpace(root))
        {
            Ff7Installation installation = Ff7Installation.Discover(root);
            NativeSceneEffectTests.CheckInstalled(installation, 0x36, null, 110, Age, [(877, 0x1F9), (882, 0x1F9), (904, 0x1F9)], checkResult: battle => (battle.Actors[0].Actor.Statuses & Ff7NativeBattleStatuses.Silence) != 0, restoreWhen: battle => battle.PrimaryEffects is { } primary && Age(primary) == 101);
            NativeSceneEffectTests.CheckInstalled(installation, 0x37, null, 115, Age, [(877, 0x1FA), (882, 0x1FA), (904, 0x1FA)], checkResult: battle => (battle.Actors[0].Actor.Statuses & Ff7NativeBattleStatuses.Stop) != 0, restoreWhen: battle => battle.PrimaryEffects is { } primary && Age(primary) == 109);
        }
    }

    private static int? Age(Ff7BattlePrimaryState state)
    {
        if (state.Slots.OfType<Ff7BattlePrimaryCardOutcome>().SingleOrDefault() is { } outcome)
        {
            return outcome.Age - 1;
        }
        if (state.Slots.OfType<Ff7BattlePrimarySilenceMesh>().SingleOrDefault() is { Card: true } sun)
        {
            return 89 + sun.Age;
        }
        return 89 + state.Slots.OfType<Ff7BattlePrimaryStopPart>().SingleOrDefault(part => part.Card && part.Model == Ff7BattleTimeMagicModel.StopFace)?.Age;
    }

    private static void VerifyTimeline(byte selector, ushort sound, int impact, int release)
    {
        Vector3 target = new(111, -520, 667);
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => new(0, 700, 0), _ => 312, () => throw new InvalidOperationException())
        {
            JointPoint = (actor, _) => actor == 4 ? target : new(-1100, -680, 1100),
            TargetMaskCenter = mask => mask == 0x10 ? new(425, 0, -721) : throw new InvalidOperationException(),
            ActorRoot = _ => Vector3.Zero,
            ScriptCamera = () => new(new(150, -1100, -6500), new(0, -620, 0)),
            PointPan = _ => 64
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleCard(new(), 0, 0x10, selector);
        int draws = 0;
        for (int tick = 0; tick <= release; tick++)
        {
            if (tick == 90)
            {
                target = new(425, -825, -721);
            }
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasCallbacks == (tick < release) && state.ImpactTargets == (tick == impact ? 0x10 : 0), $"Card {selector:X} changed contact or release at {tick}.");
            if (tick < 90)
            {
                continue;
            }
            if (tick == 90)
            {
                Check(state.PositionedSounds is [{ Sound: var id, Point: { X: 425, Y: 0, Z: -721 } }] && id == sound && state.Hitmarks.Count == 0, "Card changed the transition sound or hitmark.");
            }
            if (tick == 109)
            {
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            int flights = state.Draws.Count(draw => draw is Ff7BattlePrimaryCardModelDraw { Phase: Ff7BattleCardPhase.Flight });
            Check(flights == (tick <= 92 ? 1 : 0), "Card changed the overlap between flight and outcome.");
            draws += state.Draws.Count - flights;
            if (selector == 0x36)
            {
                Check(state.Draws.All(draw => draw is Ff7BattlePrimaryCardModelDraw || draw is Ff7BattlePrimaryStatusMeshDraw { Family: Ff7BattlePrimaryFamily.Silence, Card: true } model && model.Model == (tick < 102 ? 0 : 1)), "Sun changed its card-specific model.");
                if (tick == 110)
                {
                    Check(state.Draws is [Ff7BattlePrimaryStatusMeshDraw { Position: { X: 186, Y: -825, Z: -850 }, Basis.Right: { X: 4182, Y: 0, Z: -7713 }, Weight: 128 }], "Sun changed its contact transform.");
                }
            }
            else
            {
                Check(state.Draws.All(draw => draw is Ff7BattlePrimaryCardModelDraw or Ff7BattlePrimaryTimeMagicDraw { Card: true }), "World changed its card-specific models.");
                if (tick == 110)
                {
                    Check(state.Draws.Count == 13 && state.Draws[2] is Ff7BattlePrimaryTimeMagicDraw { Model: Ff7BattleTimeMagicModel.StopHand, Position: { X: -205, Y: -825, Z: -1062 }, Basis.Right: { X: 583, Y: -2958, Z: -1076 } }, "World changed the hand or its afterimages.");
                }
            }
        }
        Check(draws == (selector == 0x36 ? 29 : 208), $"Card {selector:X} changed its final packet count to {draws}.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
