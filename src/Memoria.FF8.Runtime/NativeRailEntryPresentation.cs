namespace Memoria.FF8.Runtime;

/// <summary>Presentation carried into native rail modes 1, 2 and 3. Rail position and object allocation are initialized independently.</summary>
internal readonly record struct NativeRailEntryPresentation(long SourceFrame, ushort BodyYaw, byte MapDisplay, int CameraVelocity)
{
    public static NativeRailEntryPresentation Resolve(NativeSavedWorldState saved, WorldState? previous)
    {
        saved.Validate();
        byte mapDisplay = saved.ResolveMapDisplayMode();
        if (previous is not null)
        {
            NativeRailEntryPresentation? live = ReadLivePresentation(saved, previous, mapDisplay);
            if (live is { } presentation)
            {
                return presentation;
            }
        }

        // 548080 replaces XYZ from the selected rail and retains the process heading.
        // A save without an active process can recover a heading from its last controlled pose.
        // Mode 1 saves an independent static foot pose. Its heading is unavailable in that format.
        ushort yaw = saved switch
        {
            { FootReturn: { } foot } => foot.Pose0.Yaw,
            { CarReturn: { } car } => car.Pose.Yaw,
            { GardenReturn: { } garden } => garden.Pose3.Yaw,
            { RagnarokReturn: { } ragnarok } => ragnarok.Pose2.Yaw,
            { ScriptedReturn: { } scripted } => scripted.Load.RetainedBodyYaw,
            { DormantScriptedReturn: { EntityType: >= 16 and <= 22 } train } => train.Pose.Yaw,
            { UnsupportedEntry: { EntityType105: >= 16 and <= 22 or 49 } original } => NativeSavedWorldAngleWords.Normalize(original.Poses[0].Yaw),
            _ => 0
        };
        return new(0, yaw, mapDisplay, 0);
    }

    private static NativeRailEntryPresentation? ReadLivePresentation(NativeSavedWorldState saved, WorldState previous, byte mapDisplay)
    {
        bool matches;
        switch (saved)
        {
            case { ScriptedReturn: { } scripted }:
                NativeScriptedWorldRuntimeState? runtime = previous.NativeScriptedRuntime;
                runtime?.Validate();
                matches = runtime is not null && runtime.Path.FieldTransitionReady && runtime.Return == scripted && previous.Frame == runtime.Path.Callback && previous == runtime.ToWorldState(previous);
                break;
            case { CarReturn: { Rule: NativeSavedWorldCarReturn.SaveRule } car }:
                previous.NativeCarRuntime?.Validate();
                matches = previous.NativeCarRuntime is not null && previous.Frame == car.SourceWorldFrame && MatchesPose(previous, car.Pose);
                break;
            case { FootReturn: { Rule: NativeSavedWorldFootReturn.SaveRule or NativeSavedWorldFootReturn.BattleSaveRule } foot }:
                matches = MatchesFoot(previous, foot, out byte liveMapDisplay);
                mapDisplay = foot.MapDisplayMode110 ?? liveMapDisplay;
                break;
            case { GardenReturn: { Rule: NativeSavedWorldGardenReturn.SaveRule } garden }:
                matches = previous.NativeGardenRuntime is not null && garden == NativeSavedWorldGardenReturn.Create(previous, garden.LastFieldId, garden.StoryWord, garden.MapLocationId);
                break;
            case { RagnarokReturn: { Rule: NativeSavedWorldRagnarokReturn.CurrentRule } ragnarok }:
                matches = previous.NativeRagnarokRuntime is not null && ragnarok == NativeSavedWorldRagnarokReturn.Create(previous, ragnarok.LastFieldId, ragnarok.StoryWord, ragnarok.MapLocationId);
                break;
            default:
                return null;
        }

        if (!matches)
        {
            throw new NotSupportedException("Rail entry's retained world callback disagrees with its recorded native return.");
        }
        return new(previous.Frame, checked((ushort)previous.BodyYaw), mapDisplay, previous.CameraVelocity);
    }

    private static bool MatchesFoot(WorldState previous, NativeSavedWorldFootReturn saved, out byte mapDisplay)
    {
        NativeFootWorldRuntimeState? foot = previous.NativeFootRuntime;
        NativeChocoboWorldRuntimeState? chocobo = previous.NativeChocoboRuntime;
        foot?.Validate();
        chocobo?.Validate(previous);
        byte? entity = chocobo is not null ? (byte)49 : foot?.EntityType;
        byte? animation = chocobo?.Objects.AnimationVariant ?? foot?.AnimationVariant;
        byte? liveMap = chocobo?.MapDisplayMode ?? foot?.MapDisplayMode;
        mapDisplay = liveMap is null or 3 ? (byte)0 : liveMap.Value;
        return entity == saved.EntityType105 && previous.Frame == saved.SourceWorldFrame && MatchesPose(previous, saved.Pose0) && previous.CameraYaw == saved.CameraYaw96 &&
               (saved.AnimationVariant108 is null || saved.AnimationVariant108 == animation) && (saved.MapDisplayMode110 is null || saved.MapDisplayMode110 == mapDisplay);
    }

    private static bool MatchesPose(WorldState previous, NativeSavedWorldPose pose)
    {
        return previous.X == pose.X && previous.Z == pose.RawZ && previous.NativeHeight == pose.Height && previous.BodyYaw == pose.Yaw;
    }
}
