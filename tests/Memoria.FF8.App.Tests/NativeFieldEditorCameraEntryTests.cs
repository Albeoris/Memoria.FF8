using Memoria.FF8.Events;
using Memoria.FF8.Platform.FieldEditing;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class NativeFieldEditorCameraEntryTests
{
    [Theory]
    [InlineData(904)]
    [InlineData(909)]
    [InlineData(910)]
    public void BlankAuthoringPreviewBindsCameraThroughNativeCentroidArrival(int fieldId)
    {
        string installation = TestResources.GameDirectory;
        LaunchOptions options = new() { GameDirectory = installation, InitialState = new() { FieldId = fieldId } };
        GameSession session = FieldEditorStartup.CreateSession(options, null, out SceneEventState? startup, isAuthoringPreview: true);
        Assert.Equal(FieldTransition.FromMapJumpOrigin(fieldId, 0), session.State.FieldArrival);

        using GameWorld world = new(session, installation) { EditorInitialScene = startup, EditorInitialParty = FieldEditorStartup.FieldParty(options, null) };
        world.EnsureField();
        world.SetRenderSize(320, 240);
        world.Events.Step();
        world.CommitFieldPresentation();

        Assert.Equal(1, world.Events.Scene.NativeFieldLoadVersion);
        Assert.Equal([0, 255, 255], world.Events.Scene.FieldPartyNativeActorIds);
        Assert.NotNull(world.Events.Scene.NativePlayerPosition);
        Assert.Equal(320 * 240 * 4, world.Render(TimeSpan.Zero, rareCardMarkers: false).Length);
    }

    [Theory]
    [InlineData(904, false, false)]
    [InlineData(904, true, true)]
    [InlineData(907, true, false)]
    public void ExplicitProfilesPlayAndFixedViewportsKeepTheirDefaultEntry(int fieldId, bool authoring, bool hasProfile)
    {
        LaunchOptions options = new() { GameDirectory = TestResources.GameDirectory, InitialState = new() { FieldId = fieldId } };
        FieldEditorTestState? profile = hasProfile ? new(Story: 1) : null;

        GameSession session = FieldEditorStartup.CreateSession(options, profile, out _, isAuthoringPreview: authoring);

        Assert.Null(session.State.FieldArrival);
    }
}
