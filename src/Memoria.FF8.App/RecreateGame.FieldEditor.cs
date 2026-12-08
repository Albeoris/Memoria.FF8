using System.Runtime.InteropServices;
using Memoria.FF8.Assets;
using Memoria.FF8.Platform.FieldEditing;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8;

internal sealed partial class RecreateGame
{
    private readonly FieldEditorBridge? fieldEditor;
    private RenderTarget2D? editorSurface;
    private Color[] editorColors = [];
    private byte[] editorPixels = [];
    private bool editorWasPaused;
    private bool editorFrameDirty = true;
    private GameWorld? editorReadyFieldWorld;
    private int? editorReadyFieldId;
    private FieldEditorLayoutPreview? editorLayout;
    private string? editorLayoutReason;
    private TimeSpan editorNativePreviewWait;

    private bool CanOpenEditorLayout => editorLayoutReason is null && !EditorReadyForInitialPreview && fieldEditor is { IsAuthoringPreview: true, TestState: null } && options.StatePath is null && options.FieldEditorTargetField is not null;
    private bool EditorCanInspect => editorLayout is not null ? editorLayout.Renderer is not null : session.State.Scene == SceneKind.Field && ActiveBattle is null && world?.Field is not null && world.ActiveTripleTriad is null && world.HasCurrentFieldAllocation && world.CanPresentCurrentField && !fieldFaulted && !fieldRenderFaulted && !playerLoadSurfacePending && texturePresentedField == session.State.FieldId && ReferenceEquals(texturePresentedWorldOwner, world) && !FieldPresentationReadiness.HasPendingInitialization(world.Events.Scene.NativeFieldInitialization);
    private bool EditorReadyForInitialPreview => EditorCanInspect && (editorLayout is not null || ReferenceEquals(editorReadyFieldWorld, world) && editorReadyFieldId == session.State.FieldId);

    private bool UpdateFieldEditor(TimeSpan elapsed)
    {
        FieldEditorBridge bridge = fieldEditor!;
        TryOpenFieldEditorLayout(bridge, elapsed);
        string? text = bridge.BeginInputFrame(DispatchFieldEditor);
        if (bridge.ShouldExit)
        {
            Exit();
            SuppressDraw();
            return true;
        }
        if (editorWasPaused != bridge.Paused)
        {
            editorWasPaused = bridge.Paused;
            editorFrameDirty = true;
            presentationTiming.DiscardPendingTime();
            keyboard.SuppressHeldUiInput();
            SynchronizeUiMoviePause();
            SynchronizeFieldAudioPause();
        }
        if (text is not null)
        {
            foreach (char character in text)
            {
                OnTextInput(null, new TextInputEventArgs(character, Keys.None));
            }
        }
        if (editorLayout is { } layout)
        {
            editorFrameDirty |= layout.AdvanceActorPreviews(elapsed);
            return true;
        }
        if (!bridge.Paused || !EditorCanInspect && !fieldFaulted && !fieldRenderFaulted && session.State.Scene == SceneKind.Field)
        {
            return false;
        }
        if (EditorCanInspect && world is { } preview && session.State.DebugView?.Actors.Values.Any(actor => actor.Playing) == true)
        {
            preview.AdvanceDebug(elapsed);
            editorFrameDirty = true;
        }
        presentationTiming.DiscardPendingTime();
        return true;
    }

    private void TryOpenFieldEditorLayout(FieldEditorBridge bridge, TimeSpan elapsed)
    {
        if (!CanOpenEditorLayout || options.FieldEditorTargetField is not int selectedField || resourceHost is null)
        {
            return;
        }
        editorNativePreviewWait += elapsed;
        string? reason = FieldEditorLayoutPreview.ReadReason(selectedField, session.State.FieldId, session.State.Scene, editorNativePreviewWait, fieldFaulted || fieldRenderFaulted ? error : null);
        if (reason is null)
        {
            return;
        }
        editorLayoutReason = reason;
        try
        {
            bridge.ReportLoadStage(FieldEditorLoadStage.OpeningLayout);
            using GameAssets assets = new(options.GameDirectory, resources: resourceHost.Resources, modelOverrides: resourceHost);
            string? modelUnavailable = null;
            FieldAssets resource = world?.Field is { } current && current.Id == selectedField ? current : assets.LoadFieldLayout(selectedField, out modelUnavailable);
            if (modelUnavailable is not null && modelUnavailable != reason)
            {
                editorLayoutReason = $"{reason}\n{modelUnavailable}";
            }
            FieldEditorLayoutPreview layout = new(resource);
            FieldEditorViewport size = bridge.Viewport;
            bridge.Publish(size.Width, size.Height, layout.Render(size.Width, size.Height));
            editorLayout = layout;
            editorFrameDirty = false;
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or ArgumentException or NotSupportedException)
        {
            error = exception.Message;
            CaptureErrorIncident(exception, "field editor layout");
        }
    }

    private void DrawFieldEditorFrame(GameTime gameTime)
    {
        FieldEditorViewport size = fieldEditor!.Viewport;
        if (editorLayout is { } layout)
        {
            if (editorFrameDirty || layout.Renderer?.OutputWidth != size.Width || layout.Renderer?.OutputHeight != size.Height)
            {
                fieldEditor.Publish(size.Width, size.Height, layout.Render(size.Width, size.Height));
                editorFrameDirty = false;
            }
            return;
        }
        if (world?.Field is not null && !FieldPresentationReadiness.HasPendingInitialization(world.Events.Scene.NativeFieldInitialization))
        {
            fieldEditor!.ReportLoadStage(FieldEditorLoadStage.RenderingFrame);
        }
        if (editorSurface is null || editorSurface.Width != size.Width || editorSurface.Height != size.Height)
        {
            editorSurface?.Dispose();
            editorSurface = new(GraphicsDevice, size.Width, size.Height, false, SurfaceFormat.Color, DepthFormat.Depth24, 0, RenderTargetUsage.PreserveContents);
            editorColors = new Color[size.Width * size.Height];
            editorPixels = new byte[editorColors.Length * 4];
        }
        else if (fieldEditor.Paused && EditorCanInspect && !editorFrameDirty)
        {
            return;
        }
        RenderTargetBinding[] previous = GraphicsDevice.GetRenderTargets();
        Viewport previousViewport = GraphicsDevice.Viewport;
        try
        {
            GraphicsDevice.SetRenderTarget(editorSurface);
            DrawCompleteFrame(gameTime);
        }
        finally
        {
            GraphicsDevice.SetRenderTargets(previous);
            GraphicsDevice.Viewport = previousViewport;
        }
        editorSurface.GetData(editorColors);
        MemoryMarshal.AsBytes(editorColors.AsSpan()).CopyTo(editorPixels);
        fieldEditor.Publish(size.Width, size.Height, editorPixels);
        if (EditorCanInspect && world!.Events.FieldFade?.Physical.Mode != 2 && world.Events.FieldFade?.Draw.Mode is not NativeFadeDrawMode.Black)
        {
            editorReadyFieldWorld = world;
            editorReadyFieldId = session.State.FieldId;
        }
        editorFrameDirty = false;
    }

    private object? DispatchFieldEditor(FieldEditorRequest request)
    {
        switch (request.Command)
        {
            case "status":
                return editorLayout is { } layout
                    ? new FieldEditorPlayStatus(SceneKind.Field.ToString(), layout.FieldId, layout.FieldName, 0, fieldEditor!.Paused, EditorCanInspect, null, GraphicsHostReadiness.Backend) { ReadyForInitialPreview = EditorReadyForInitialPreview, SourceLayoutReason = editorLayoutReason }
                    : new FieldEditorPlayStatus(session.State.Scene.ToString(), world?.Field?.Id, world?.Field?.Name, events?.Frame ?? 0, fieldEditor!.Paused, EditorCanInspect, error, GraphicsHostReadiness.Backend) { ReadyForInitialPreview = EditorReadyForInitialPreview };
            case "inspect":
                return EditorCanInspect ? editorLayout?.Inspect() ?? world!.InspectEditorField() : null;
            case "pick":
                return PickEditorField(FieldEditorWire.Decode<FieldEditorPixel>(request.Argument));
            case "project":
                return ProjectEditorField(FieldEditorWire.Decode<FieldEditorPoint>(request.Argument));
            case "project-batch":
                return ProjectEditorBatch(FieldEditorWire.Decode<FieldEditorPoint[]>(request.Argument) ?? throw new ArgumentException("World points are required for projection."));
            case "restart":
                RestartEditorField(FieldEditorWire.Decode<FieldEditorTestState>(request.Argument));
                break;
            case "preview":
                EnsureEditorCanPreview();
                FieldEditorActorPreview actor = FieldEditorWire.Decode<FieldEditorActorPreview>(request.Argument) ?? throw new ArgumentException("A preview actor is required.");
                if (editorLayout is { } actorLayout)
                {
                    actorLayout.ApplyActorPreview(actor);
                }
                else
                {
                    world!.ApplyEditorPreview(actor);
                }
                editorFrameDirty = true;
                break;
            case "clear-preview":
                EnsureEditorCanPreview();
                if (editorLayout is { } clearLayout)
                {
                    clearLayout.ClearActorPreview();
                }
                else
                {
                    world!.ClearEditorPreview();
                }
                editorFrameDirty = true;
                break;
            case "preview-decoration":
                EnsureEditorCanPreview();
                if (fieldEditor?.IsAuthoringPreview != true)
                {
                    throw new InvalidOperationException("Decoration pose is available in the authoring viewport.");
                }
                FieldEditorDecorationPreview? decoration = FieldEditorWire.Decode<FieldEditorDecorationPreview>(request.Argument);
                if (editorLayout is { } decorationLayout)
                {
                    decorationLayout.PreviewDecoration(decoration);
                }
                else
                {
                    world!.PreviewEditorDecoration(decoration);
                }
                editorFrameDirty = true;
                break;
            default:
                throw new ArgumentException("Unsupported viewport command.");
        }
        return true;
    }

    private void EnsureEditorCanPreview()
    {
        if (fieldEditor?.Paused != true || !EditorCanInspect)
        {
            throw new InvalidOperationException("Pause a loaded field before editing its presentation.");
        }
    }

    private void RestartEditorField(FieldEditorTestState? replacement)
    {
        if (resourceHost is null)
        {
            throw new InvalidOperationException("The resource host is still initializing.");
        }
        FieldEditorTestState? state = replacement ?? fieldEditor!.TestState;
        GameSession session = FieldEditorStartup.CreateSession(options, state, out var startupScene, resourceHost, isAuthoringPreview: fieldEditor!.IsAuthoringPreview);
        MovieClock clock = new(session, options.GameDirectory, options.MediaToolsDirectory, resourceHost.ResolveGameFile);
        GameWorld? candidate = null;
        try
        {
            candidate = AllocatePlayerWorld(session, clock);
            candidate.EditorInitialScene = startupScene;
            candidate.EditorInitialParty = FieldEditorStartup.FieldParty(options, state);
            candidate.EditorInitialLocalMemory = EditorLocals(state);
            candidate.EditorInitialNamedMemory = state?.NamedVariables;
            candidate.PrepareSavedBattleLoadouts();
            candidate.EnsureField();
            ReplacePlayerSession(session, clock, candidate);
        }
        catch
        {
            candidate?.Dispose();
            clock.Dispose();
            throw;
        }
        fieldEditor!.TestState = state;
        fieldEditor.StartupScene = startupScene;
        editorLayout = null;
        editorLayoutReason = null;
        editorNativePreviewWait = TimeSpan.Zero;
        editorReadyFieldWorld = null;
        editorReadyFieldId = null;
        editorFrameDirty = true;
        ResumeGameplayAudio();
    }

    private static IReadOnlyList<(int Address, int Width, int Value)>? EditorLocals(FieldEditorTestState? state)
    {
        var locals = FieldEditorStartup.EnumerateMemory(state).Where(value => value.Address >= 1024).ToArray();
        return locals.Length == 0 ? null : locals;
    }

    private FieldEditorPick? PickEditorField(FieldEditorPixel pointer)
    {
        if (ReadEditorProjection() is not { } projection || pointer.X < projection.Fit.X || pointer.X >= projection.Fit.X + projection.Fit.Width || pointer.Y < projection.Fit.Y || pointer.Y >= projection.Fit.Y + projection.Fit.Height)
        {
            return null;
        }
        var pixel = new System.Numerics.Vector2((pointer.X - projection.Fit.X) * projection.Renderer.OutputWidth / (float)projection.Fit.Width, (pointer.Y - projection.Fit.Y) * projection.Renderer.OutputHeight / (float)projection.Fit.Height);
        int[] actors = projection.Renderer.PickEditorActors(pixel);
        int? actor = actors.Length > 0 ? actors[0] : null;
        FieldEditorGroundHit[] ground = projection.Renderer.PickGroundIntersections(pixel).OrderBy(hit => hit.Distance).Select(hit => new FieldEditorGroundHit(hit.Triangle, new(hit.Position.X, hit.Position.Y, hit.Position.Z))).ToArray();
        return ground.Length > 0 ? new(actor, ground[0].Triangle, ground[0].Position) { Actors = actors, Ground = ground } : actor is null ? null : new(actor, null, null) { Actors = actors };
    }

    private FieldEditorScreenPoint?[]? ProjectEditorBatch(FieldEditorPoint[] points)
    {
        if (points.Length > 8192)
        {
            throw new ArgumentOutOfRangeException(nameof(points), "Editor projection batches are limited to 8192 coordinates.");
        }
        if (ReadEditorProjection() is not { } projection)
        {
            return null;
        }
        return points.Select(point => Project(point, projection.Renderer, projection.Fit)).ToArray();
    }

    private FieldEditorScreenPoint? ProjectEditorField(FieldEditorPoint position)
    {
        return ReadEditorProjection() is { } projection ? Project(position, projection.Renderer, projection.Fit) : null;
    }

    private static FieldEditorScreenPoint? Project(FieldEditorPoint position, FieldRenderer renderer, PixelBounds fit)
    {
        if (renderer.ProjectWorldPoint(new(position.X, position.Y, position.Z)) is not { } point)
        {
            return null;
        }
        return new(fit.X + point.X * fit.Width / renderer.OutputWidth, fit.Y + point.Y * fit.Height / renderer.OutputHeight);
    }

    private (FieldRenderer Renderer, PixelBounds Fit)? ReadEditorProjection()
    {
        if (editorLayout?.Renderer is { } layout)
        {
            return (layout, new PixelBounds(0, 0, layout.OutputWidth, layout.OutputHeight));
        }
        if (!EditorCanInspect || editorSurface is null || ReadDrawableFieldTexture() is null || !ReferenceEquals(texturePresentedWorldOwner, world) || world?.EditorFieldRenderer is not { } renderer)
        {
            return null;
        }
        return (renderer, ViewportLayout.Fit(renderer.OutputWidth, renderer.OutputHeight, editorSurface.Width, editorSurface.Height));
    }
}
