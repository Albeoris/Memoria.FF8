using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;
using Memoria.FF7.Resources;

internal static class NativeTornadoTests
{
    public static void Run()
    {
        VerifyTimeline(false);
        NativeSharedEffectTests.CheckMagic(0x31, (ushort?)null, 78, 34, Age, CheckFrame, step: 90, finish: CheckDamage, perTargetSound: true);
    }

    public static void CheckTornadeWave()
    {
        VerifyTimeline(true);
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("SKIP installed Tornade Wave. MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(root);
        NativeSceneEffectTests.CheckInstalled(installation, 0x67, null, 34, Age, [(764, 0x2FA), (804, 0x301), (805, 0x301), (806, 0x301), (964, 0x301), (967, 0x301)]);
    }

    private static void VerifyTimeline(bool wave)
    {
        int random = 0;
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), () => ++random * 97 & 32767)
        {
            JointPoint = (target, joint) => joint == 0 ? new(target == 4 ? 425 : 860, -825, -721) : throw new InvalidOperationException()
        };
        Ff7BattlePrimaryState state = wave
            ? Ff7BattlePrimaryEffects.ScheduleTornadeWave(new(), 0x50, owner: 6)
            : Ff7BattlePrimaryEffects.ScheduleTornado(new(), 0x50, owner: 6);
        for (int tick = 0; tick <= 139; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            int age = tick % 90;
            int launches = Math.Clamp(age - 3, 0, 30);
            int draws = 2 * (launches + (launches + 4) / 5);
            Check(random == tick / 90 * 72 + draws, $"Tornado changed the CRT order at pass {tick}.");
            Check(state.HasOwner(6) == (tick < 139) && state.ImpactTargets == (tick == 34 ? 0x10 : tick == 124 ? 0x40 : 0), $"Tornado changed its impact or lifetime at pass {tick}.");
            Check(state.StageTransparency == Math.Min((tick + 1) * 256, 1024) && (state.StageRed | state.StageGreen | state.StageBlue) == 0, "Tornado lost its black stage fade.");
            if (age == 0)
            {
                Ff7BattlePrimaryPositionedSound sound = state.PositionedSounds.Single();
                Check(sound.Sound == 78 && sound.Point == new Ff7BattleBraverPoint(tick == 0 ? (short)425 : (short)860, 0, -721), "Tornado lost the target's ground sound.");
            }
            else
            {
                Check(state.PositionedSounds.Count == 0, "Tornado repeated the sound.");
            }
            if (age is < 4 or > 49)
            {
                Check(state.Draws.Count == 0, "Tornado emitted outside its envelope.");
                continue;
            }

            Ff7BattlePrimaryTornadoDraw[] packets = state.Draws.Cast<Ff7BattlePrimaryTornadoDraw>().ToArray();
            Check(packets.All(packet => packet.Wave == wave), "Tornado changed its model or texture bank.");
            Check((wave ? state.TornadoYaw : state.TornadeWaveYaw) == 0, "Tornado changed the other effect's retained yaw.");
            if (age is >= 6 and <= 49)
            {
                Check(packets[0].Part == Ff7BattleTornadoPart.Particle && packets[0].Streams.Length == launches && packets[1].Part == Ff7BattleTornadoPart.Ribbon && packets[1].Streams.Length == (launches + 4) / 5, "Tornado lost the stream allocation order.");
            }
            if (age < 49)
            {
                Check(packets[^2].Part == Ff7BattleTornadoPart.Upper && packets[^1].Part == Ff7BattleTornadoPart.Lower && packets[^2].Basis == packets[^1].Basis, "Tornado lost one of its two model draws.");
            }
            if (tick == 6)
            {
                Ff7BattleTornadoStream first = packets[0].Streams[0];
                Check(first is { Radius: 4404, Height: -27, Angle: 662 } && first[6] == new Ff7BattleTornadoPoint(2988, -24, -4420), $"Tornado lost its first moving sprite at {first[6]}.");
                Check(packets[1].Streams[0] is { Radius: 4210, Height: -27, Angle: 480 }, "Tornado failed to initialize ribbon seeds before the sprite pool.");
            }
            if (tick == 19)
            {
                Check(packets[^1].Weight == 255 && packets[^1].Basis?.Right == new Ff7BattleBraverPoint(-5272, 0, -1048), "Tornado lost its full-scale turn.");
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            if (tick == 48)
            {
                Check(packets[^1].Weight == 10 && packets[^1].Basis?.Right == new Ff7BattleBraverPoint(-6600, 0, -6600), "Tornado lost its expanded final rotation.");
            }
            if (age == 49)
            {
                Check(packets.Length == 2 && packets[0].Fade == 274 && packets[1].Fade == 274 && (wave ? state.TornadeWaveYaw : state.TornadoYaw) == (tick / 90 + 1) * 5760, "Tornado skipped its final callback or reset the next yaw.");
            }
            if (tick == 49)
            {
                Check(packets[0].Streams[0] is { Radius: 1230, Height: -4102, Angle: 22253 } && packets[1].Streams[0] is { Radius: 1250, Height: -4159, Angle: 22305 }, "Tornado changed its post-contact spiral.");
            }
        }
    }

    private static int? Age(Ff7BattlePrimaryState state) => state.Slots.OfType<Ff7BattlePrimaryTornadoController>().SingleOrDefault()?.Age - 1;

    private static void CheckFrame(Ff7BattleSession battle, Ff7BattlePrimaryState state, int age)
    {
        if (age == 34)
        {
            Check(state.Draws.OfType<Ff7BattlePrimaryTornadoDraw>().Count() == 4 && state.StageTransparency == 1024, "Tornado lost a layer or stage tint on contact.");
        }
    }

    private static void CheckDamage(Ff7BattleSession battle, Ff7BattleSnapshot initial, ushort targets)
    {
        int index = Array.FindIndex(initial.Actors, actor => (targets & 1 << actor.Actor.Slot) != 0);
        Check(battle.LastHit is { Damage: { Missed: false, Damage: > 0 } } hit && initial.Actors[index].Actor.HitPoints - battle.Actors[index].Actor.HitPoints == hit.Damage.Damage, "Tornado lost its HP hit.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
