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
    [Trait("Category", "GameplayRegression")]
    public void Rigid_motion_cannot_evict_primary_frames_or_reuse_different_child_bones()
    {
        const int mib = 1024 * 1024;
        // A 2 GiB host permits 32 MiB total, including the original 16 MiB for primary poses.
        NativeBattleBodyPacketCycles cache = new(NativeBattleSlots.Count, 2048L * mib);
        NativeBattleActionMatrix child = Matrix with { Y = 40 };
        NativeBattleBodyPacketCycles.Frame first = new([Matrix, child], new NativeBattleModelPrimitiveBatch.Builder().Freeze(), [], 8 * mib);
        NativeBattleBodyPacketCycles.Frame shifted = first with { Matrices = [Matrix with { Z = 27 }, child with { Z = 27 }], Bytes = 16 * mib };
        NativeBattleBodyPacketCycles.Frame other = first with { Matrices = [Matrix with { Z = 50 }, child with { Z = 50 }] };
        cache.Find(Actor, Source, Camera, Pose, first.Matrices, 1, out _);
        cache.Remember(Actor, 1, first);
        cache.Remember(Actor, 1, shifted);
        Assert.Null(cache.Find(Actor, Source, Camera, Pose, other.Matrices, 2, out bool mayRetain));
        Assert.False(mayRetain);
        cache.Remember(Actor, 1, other);
        Assert.Same(first, cache.Find(Actor, Source, Camera, Pose, first.Matrices, 3, out _));
        Assert.Same(shifted, cache.Find(Actor, Source, Camera, Pose, shifted.Matrices, 4, out _));
        Assert.Null(cache.Find(Actor, Source, Camera, Pose, [shifted.Matrices[0], child], 5, out _));
        Assert.Null(cache.Find(Actor, Source, Camera, Pose, [shifted.Matrices[0], shifted.Matrices[1] with { Scale = 37 }], 6, out _));
        Assert.Null(cache.Find(Actor, Source, Camera, Pose, other.Matrices, 7, out _));
        cache.Remember(Actor, 2, other);
        Assert.Same(other, cache.Find(Actor, Source, Camera, Pose with { PoseFrame114 = 2 }, other.Matrices, 8, out _));
        cache.RetireUndrawnActors(9);
        cache.Find(Actor, Source, Camera, Pose, first.Matrices, 10, out _);
        cache.Remember(Actor, 1, first);
        cache.Remember(Actor, 1, shifted);
        Assert.Same(shifted, cache.Find(Actor, Source, Camera, Pose, shifted.Matrices, 11, out _));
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
