using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;

internal static class NativeSlotActorTests
{
    public static void Run()
    {
        Ff7BattlePrimaryState spent = Trace(new(), false, false);
        Trace(Restore(spent), false, true);
        Trace(new(), true, false);
        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR")))
        {
            CheckInstalled(false);
            CheckInstalled(true);
        }
    }

    private static Ff7BattlePrimaryState Trace(Ff7BattlePrimaryState initial, bool mog, bool repeat)
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((_, _, _) => new(1900, -350, -2000), _ => new(0, 2048, 0), _ => 120, random.NextCrt, BoneCount: _ => 22, JointPoint: (_, _) => new(1900, -350, -2000))
        {
            TargetMaskCenter = _ => new(100, 0, 300)
        };
        ushort targets = mog ? (ushort)7 : (ushort)0x30;
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleSlotActor(initial, 0, targets, mog, 17);
        Ff7BattleSecondaryState secondary = new();
        List<(int Tick, int Sound)> sounds = [];
        int particles = 0;
        int flashes = 0;
        int fades = 0;
        for (int tick = 0; tick <= 86; tick++)
        {
            secondary = Ff7BattleSecondaryEffects.Advance(secondary, context.ActorPoint, context.ActorRotation, random.NextCrt);
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            foreach (Ff7BattleSecondaryCallback callback in state.SecondaryCallbacks)
            {
                secondary = Ff7BattleSecondaryEffects.ScheduleCallback(secondary, callback);
                secondary = JsonSerializer.Deserialize<Ff7BattleSecondaryState>(JsonSerializer.Serialize(secondary))!;
            }
            if (tick == 59)
            {
                state = Restore(state);
            }
            Check(state.HasOwner(17) == (tick < (mog ? 86 : 76)), $"Slot actor lifetime changed at {tick}.");
            Check(state.ImpactTargets == (tick == (mog ? 77 : 60) ? targets : 0), $"Slot actor contact changed at {tick}.");
            foreach (Ff7BattlePrimaryPositionedSound sound in state.PositionedSounds)
            {
                sounds.Add((tick, sound.Sound));
            }
            if (secondary.ReviveModels.SingleOrDefault() is { } fade)
            {
                Check(tick == (mog ? 51 : 71) + fades && fade.Actor == (mog ? Ff7BattleEffectActor.Mog : Ff7BattleEffectActor.ToySoldiers) && fade.FadeOut == fades && fade.ScriptAge == (mog ? 44 : 66) + fades, "Slot actor exit did not continue its script.");
                fades++;
            }
            particles += state.Draws.OfType<Ff7BattlePrimaryCureDraw>().Count();
            flashes += state.Draws.OfType<Ff7BattlePrimarySlotActorDraw>().Count(draw => draw.Flash >= 0);
            if (mog && tick == 36)
            {
                Check(state.Draws.Single() is Ff7BattlePrimarySlotActorDraw { Mog: true, Yaw: 6144, Position: { X: 100, Y: 0, Z: 1200 } }, "Mog did not turn after the third jump.");
            }
            if (mog && tick == 48)
            {
                Check(state.Draws[1] is Ff7BattlePrimaryCureDraw { Kind: Ff7BattleCureKind.Elixir, Particle: { X: 2117, Y: -266, Z: -2250, Scale: 7382, AtlasY: 64 } }, "Mog spark origin, palette or random order changed.");
            }
            if (!mog && tick == 6)
            {
                Check(state.Draws.Single() is Ff7BattlePrimarySlotActorDraw { Mog: false, Yaw: 1615, Position: { X: 1697, Y: 0, Z: -1741 } }, "Soldiers did not face the target center.");
            }
            if (!mog && !repeat && tick == 59)
            {
                Check(state.Draws[0] is Ff7BattlePrimarySlotActorDraw { Position: { X: 1346, Y: 0, Z: -1286 } } && state.Draws[1] is Ff7BattlePrimarySlotActorDraw { Flash: 6, Position: { X: 1704, Y: -200, Z: -446 } }, "The first flash did not follow the soldiers.");
            }
            if (!mog && tick == 60)
            {
                Check(state.Hitmarks.Count == 2 && state.Hitmarks[0].Target == 4 && state.Hitmarks[1].Target == 5 && state.Hitmarks[0].Style == 0x129 && state.Hitmarks[1].Style == 0x129, "Soldier hitmark order or flip changed.");
            }
        }
        (int Tick, int Sound)[] expected = mog ? [(21, 611), (29, 611), (37, 611), (44, 611), (48, 8), (50, 611)] : [(28, 204), (33, 204), (38, 204), (58, 454)];
        Check(sounds.SequenceEqual(expected), "Slot actor sounds changed.");
        Check(fades == 15 && flashes == (mog || repeat ? 0 : 12) && particles == (mog ? 1620 : 0), $"Slot actor emitted {flashes} flashes, {particles} particles and {fades} fades.");
        Check(random.Capture().CrtSeed == (mog ? 0x68B69D5D : repeat ? 0xC823F683 : 0x953CDBE5), "Slot actor changed the subsequent CRT stream.");
        return state;
    }

    private static Ff7BattlePrimaryState Restore(Ff7BattlePrimaryState state) => JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.Serialize(state))!;

    private static void CheckInstalled(bool mog)
    {
        int contacts = 0;
        int frames = 0;
        int previous = -1;
        NativeCaitSlotsTests.CheckPresentations(mog ? (byte)0x6D : (byte)0x6B, battle =>
        {
            if (battle.PrimaryEffects is not { } state || state.Tick == previous)
            {
                return;
            }
            previous = state.Tick;
            contacts += state.TargetReactions.Count;
            frames += state.Draws.OfType<Ff7BattlePrimarySlotActorDraw>().Count(draw => draw.Mog == mog && draw.Flash < 0);
            foreach (Ff7BattlePrimaryPositionedSound sound in state.PositionedSounds.Where(s => s.Sound is 611 or 8 or 204 or 454))
            {
                byte pan = Ff7NativeBattleSound.ProjectPointPan(battle.RenderCameraOutput, sound.Point!.Position);
                Check(battle.Capture().SoundRequests.Any(request => request.Sound == sound.Sound && request.Pan == pan), "Slot actor sound used a different anchor.");
            }
        });
        Check(frames == (mog ? 43 : 65) && contacts == (mog ? 3 : 2), $"Slot actor presented {frames} frames and {contacts} contacts.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
