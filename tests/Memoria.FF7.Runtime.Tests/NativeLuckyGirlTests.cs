using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;

internal static class NativeLuckyGirlTests
{
    public static void Run()
    {
        Ff7BattlePrimaryContext context = new((_, _, _) => default, _ => default, _ => 0, () => throw new InvalidOperationException("Lucky Girl consumed RNG."), JointPoint: (_, _) => new(1900, -350, -2000))
        {
            TargetMaskCenter = _ => new(100, 0, 300)
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleLuckyGirl(new(), 0, 7, 17);
        int draws = 0;
        for (int tick = 0; tick <= 61; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasOwner(17) == (tick < 61) && state.ImpactTargets == (tick == 55 ? 7 : 0), $"Lucky Girl ownership or contact changed at {tick}.");
            Check(state.PositionedSounds.Count == (tick is 14 or 30 ? 1 : 0), "Lucky Girl sound timing changed.");
            draws += state.Draws.Count;
            if (tick == 14)
            {
                Check(state.PositionedSounds.Single() is { Sound: 269, Point.Y: -1150 } && state.Draws[1] is Ff7BattlePrimaryLuckyGirlDraw { Resource: 1, Scale: 409, Offset: { X: 230, Y: -270, Z: -651 } }, "Lucky Girl first heart transform changed.");
            }
            if (tick == 19)
            {
                Check(state.Draws.Count == 6 && state.Draws[1] is Ff7BattlePrimaryLuckyGirlDraw { Scale: 2454, Brightness: 105, Offset: { X: -71, Y: -495, Z: -906 } } && state.Draws[5] is Ff7BattlePrimaryLuckyGirlDraw { Scale: 484, Offset: { X: 176, Y: -295, Z: -600 } }, "Lucky Girl trail order or truncation changed.");
            }
            if (tick == 30)
            {
                Check(state.PositionedSounds.Single() is { Sound: 284, Point.X: 100 } && state.Draws.Count == 9 && state.Draws[6] is Ff7BattlePrimaryLuckyGirlDraw { Resource: 2, Scale: 0 }, "Lucky Girl party hearts started outside their native frame.");
            }
            if (tick == 42)
            {
                Check(state.Draws[1] is Ff7BattlePrimaryLuckyGirlDraw { Scale: -3975, Brightness: 2 }, "Lucky Girl must preserve the signed final heart scale.");
            }
        }
        Check(draws == 185, "Lucky Girl layer count changed.");
        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR")))
        {
            CheckInstalled();
        }
    }

    private static void CheckInstalled()
    {
        int draws = 0;
        int contacts = 0;
        int previous = -1;
        NativeCaitSlotsTests.CheckPresentations(0x6C, battle =>
        {
            if (battle.PrimaryEffects is not { } state || state.Tick == previous)
            {
                return;
            }
            previous = state.Tick;
            draws += state.Draws.OfType<Ff7BattlePrimaryLuckyGirlDraw>().Count();
            contacts += state.TargetReactions.Count;
            foreach (Ff7BattlePrimaryPositionedSound sound in state.PositionedSounds.Where(s => s.Sound is 269 or 284))
            {
                byte pan = Ff7NativeBattleSound.ProjectPointPan(battle.RenderCameraOutput, sound.Point!.Position);
                Check(battle.Capture().SoundRequests.Any(request => request.Sound == sound.Sound && request.Pan == pan), "Lucky Girl pan does not match the projected anchor.");
            }
        });
        Check(draws == 185 && contacts == 3, $"Lucky Girl drew {draws} sprites with {contacts} contacts.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
