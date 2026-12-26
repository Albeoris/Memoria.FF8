using System.Buffers.Binary;
using System.Numerics;
using Memoria.FF8.Rendering;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed class Ff9FieldMeshVisibilityTests
{
    [Fact]
    [Trait("Category", "GameplayRegression")]
    public void FieldMasksSelectTheRootChildEvenWhenAnotherMeshIsNestedInsideIt()
    {
        FieldActor actor = new();
        actor.HiddenMeshes.Add(0);
        Assert.False(Ff9ModelVisibility.FieldVisible("mesh0", actor));
        Assert.False(Ff9ModelVisibility.FieldVisible("mesh0/mesh1", actor));
        Assert.False(Ff9ModelVisibility.FieldVisible("mesh0/field_model", actor));
        Assert.True(Ff9ModelVisibility.FieldVisible("mesh1/mesh0", actor));
        Assert.True(Ff9ModelVisibility.FieldVisible("field_model/mesh0", actor));
        Assert.False(Ff9ModelVisibility.FieldVisible("battle_model/mesh1", actor));
    }

    [Theory]
    [Trait("Category", "GameplayRegression")]
    [InlineData(true, "short_hair", "long_hair")]
    [InlineData(false, "long_hair", "short_hair")]
    public void HairSelectionAndFieldVisibilityAreIndependent(bool shortHair, string selected, string other)
    {
        FieldActor actor = new() { ShortHair = shortHair };
        Assert.True(Ff9ModelVisibility.FieldVisible(selected, actor));
        Assert.False(Ff9ModelVisibility.FieldVisible(other, actor));
        actor.HiddenMeshes.Add(1);
        Assert.False(Ff9ModelVisibility.FieldVisible(selected + "/ribbon", actor));
        Assert.False(Ff9ModelVisibility.FieldVisible(other, actor));
        Assert.True(Ff9ModelVisibility.FieldVisible("mesh1", actor));
        actor.HiddenMeshes.Clear();
        Assert.True(Ff9ModelVisibility.FieldVisible(selected + "/ribbon", actor));
    }

    [Theory]
    [InlineData(66, 0, 14)]
    [InlineData(157, 1200, 2)]
    public void FieldScriptHidesOnlyTheRequestedMeshBranch(int map, ushort scenario, int actorId)
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX scene resources.");
        using Ff9Resources resources = new(path);
        Ff9Session session = Ff9Session.NewGame(resources, retainEffectGraphics: false);
        BinaryPrimitives.WriteUInt16LittleEndian(session.Machine.Globals, scenario);
        session.ChangeField(map);
        session.Tick();
        session.Tick();

        FieldActor actor = session.State.Actors[actorId];
        Assert.Equal(0, Assert.Single(actor.HiddenMeshes));
        actor.ShadowDisabled = true;
        Ff9FieldRenderer renderer = new(resources);
        TriangleCounter counter = new();

        // Both models have two branches with renderers on children of mesh0 and mesh1.
        // Redraw the same frame so the rest of the scene contributes the same triangles.
        int scripted = Draw();
        actor.HiddenMeshes.Clear();
        int complete = Draw();
        Assert.True(complete > scripted, "Showing mesh0 should restore its child renderers.");

        actor.HiddenMeshes.Add(0);
        actor.HiddenMeshes.Add(1);
        int hidden = Draw();
        Assert.True(scripted > hidden, "The script should leave mesh1 visible.");
        actor.Flags &= ~1;
        Assert.Equal(hidden, Draw());

        int Draw()
        {
            renderer.Draw(counter, session);
            return counter.Count;
        }
    }

    [Fact]
    public void WorldPlayerObeysWholeActorVisibilityButIgnoresFieldMeshMasks()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX scene resources.");
        using Ff9Resources resources = new(path);
        Ff9Session session = Ff9Session.NewGame(resources, retainEffectGraphics: false);

        Ff9FieldRendererTests.EnterWorldOnFoot(session);

        FieldActor player = session.State.Actors[session.Machine.ControlId];
        player.ShadowDisabled = true;
        Ff9WorldRenderer renderer = new(resources);
        TriangleCounter counter = new();
        player.HiddenMeshes.Clear();
        int visible = Draw();
        player.HiddenMeshes.UnionWith(Enumerable.Range(0, 16));
        int masked = Draw();
        player.Flags &= ~1;
        int hidden = Draw();
        Assert.True(hidden < visible, "Hiding the player should remove the model's triangles.");
        Assert.Equal(visible, masked);

        int Draw()
        {
            renderer.Draw(counter, session);
            return counter.Count;
        }
    }

    private sealed class TriangleCounter : ITriangleRenderer
    {
        public int Count { get; private set; }

        public void Begin(int width, int height, Vector4 clearColor, float clearDepth = 1)
        {
            Count = 0;
        }

        public void Draw(in TriangleVertex a, in TriangleVertex b, in TriangleVertex c, in TriangleMaterial material)
        {
            Count++;
        }

        public void End()
        {
        }
    }
}
