namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeBattleBodyPacketCyclesTests
{
    private static readonly BattlePartyActorModel Actor = new(new("party-0"));
    private static readonly NativeBattleActionMatrix Matrix = new([4096, 0, 0, 0, 4096, 0, 0, 0, 4096], 1, 2, 3, 4096);
    private static readonly NativeBattleCameraProjection Camera = new(Matrix, 192, 160, 108);
    private static readonly NativeBattleBodyPacketCycles.BodySource Source = new([], [], null, null, -1, 128, uint.MaxValue, null, null, "party-0");
    private static readonly NativeBattleSequenceState Pose = new() { Pose = 1, PoseLimit115 = 3, PoseFrame114 = 1 };

    [Fact]
    public void Revisited_frame_requires_actual_matrices_and_keeps_its_published_scratch()
    {
        NativeBattleBodyPacketCycles cache = new();
        NativeBattleBodyPacketCycles.Frame first = new([Matrix], new NativeBattleModelPrimitiveBatch.Builder().Freeze(), [[new(99, 123)]], 1024);
        Assert.Null(cache.Find(Actor, Source, Camera, Pose, [Matrix], 1, out bool mayRetain));
        Assert.False(mayRetain);
        Assert.Null(cache.Find(Actor, Source, Camera, Pose, [Matrix], 2, out mayRetain));
        Assert.True(mayRetain);
        cache.Remember(Actor, 1, first);
        Assert.Null(cache.Find(Actor, Source, Camera, Pose with { PoseFrame114 = 2 }, [Matrix], 3, out _));
        Assert.Null(cache.Find(Actor, Source, Camera, Pose, [Matrix with { X = 8 }], 4, out _));
        NativeBattleActionMatrix equivalent = Matrix with { Rotation = [.. Matrix.Rotation] };
        NativeBattleBodyPacketCycles.Frame revisited = Assert.IsType<NativeBattleBodyPacketCycles.Frame>(cache.Find(Actor, Source, Camera with { View = equivalent }, Pose with { PoseFlags109 = 4 }, [equivalent], 5, out _));
        Assert.Same(first, revisited);
        Assert.Equal(new NativeBattleProjectedVertex(99, 123), revisited.Scratch[0][0]);
    }

    [Fact]
    public void Visible_area_and_actor_retirement_release_the_current_pose_cycle()
    {
        NativeBattleBodyPacketCycles cache = new();
        NativeBattleBodyPacketCycles.Frame first = new([Matrix], new NativeBattleModelPrimitiveBatch.Builder().Freeze(), [], 1024);
        cache.Find(Actor, Source, Camera, Pose, [Matrix], 1, out _);
        cache.Remember(Actor, 1, first);
        using (BattleSceneVisibleArea.Begin(new(0, 0, 120, 100)))
        {
            Assert.Null(cache.Find(Actor, Source, Camera, Pose, [Matrix], 2, out _));
        }
        Assert.Null(cache.Find(Actor, Source, Camera, Pose, [Matrix], 3, out _));
        cache.Remember(Actor, 1, first);
        cache.RetireUndrawnActors(4);
        Assert.Null(cache.Find(Actor, Source, Camera, Pose, [Matrix], 5, out _));
    }
}
