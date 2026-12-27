using System.Buffers.Binary;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class GameWorld
{
    private PreparedWorldEntry? preparedWorldEntry;
    private bool pendingWorldDepartureCapture;

    internal event Action<NativeWorldTransitionRequest>? BeforeWorldEntry;

    private Action PrepareNativeWorldEntry(NativeWorldTransitionRequest request)
    {
        using DiagnosticHostPhaseTiming.Scope timing = HostPhaseTiming?.Measure(DiagnosticHostPhase.WorldDeparturePreparation) ?? default;
        ValidateWorldDeparture(request);
        BeforeWorldEntry?.Invoke(request);
        GameState departure = session.State;
        preparedWorldEntry?.Dispose();
        PreparedWorldEntry ticket = WorldEntryPreflight.Prepare(session.State, assets.GameDirectory, request.Transition, validateWorldPresentation, Field?.Name, assets.Resources, modelOverrides);
        Action publishMusic;
        try
        {
            publishMusic = PrepareInstalledWorldMusic(request.Transition);
        }
        catch
        {
            ticket.Dispose();
            throw;
        }
        preparedWorldEntry = ticket;
        bool committed = false;
        return () =>
        {
            if (committed || !ReferenceEquals(preparedWorldEntry, ticket) || !ReferenceEquals(session.State, departure))
            {
                throw new InvalidOperationException("The original prepared world request has already been used or replaced.");
            }
            ValidateWorldDeparture(request);
            session.CommitPreparedWorldEntry(request.Transition, ticket.InitialState, request.ControlsAtDeparture, ticket.ValidateAdoption, ticket.InitialSavedWorld, ticket.InitialEventMemory);
            worldScene = ticket.Adopt(session);
            pendingWorldDepartureCapture = true;
            ConfigureWorldScene(worldScene);
            committed = true;
            preparedWorldEntry = null;
            ticket.Dispose();
            publishMusic();
        };
    }

    private Action PrepareInstalledWorldMusic(WorldTransition transition, NativeBattleMusicProcessState? battleReturn = null, byte? battleEntityType = null)
    {
        // Transition music uses the installed source's default language, independently of the scene's selected resource service.
        return PrepareInstalledWorldMusic(Events, transition, () => GameDataSourceFactory.Open(assets.GameDirectory), battleReturn, battleEntityType);
    }

    internal static Action PrepareInstalledWorldMusic(EventEngine events, WorldTransition transition, Func<IResourceSource> openSource, NativeBattleMusicProcessState? battleReturn = null, byte? battleEntityType = null)
    {
        IResourceSource? source = null;
        WorldMusicResources? music = null;
        try
        {
            return events.PrepareWorldMusic(transition, id => Resources().ReadMusicResource(id), index => Resources().ReadMusicFileResource(index), battleReturn, battleEntityType);
        }
        finally
        {
            source?.Dispose();
        }

        WorldMusicResources Resources() => music ??= new(new ResourceService(source ??= openSource()));
    }

    private void ConfigureWorldScene(WorldMapScene scene)
    {
        scene.AppearanceProvider = crossoverAppearance;
        scene.PlayerMovementSpeedPercent = worldMovementSpeedPercent;
        scene.PrepareFieldEntry = PrepareNativeWorldFieldEntry;
        scene.PublishPartySelection = PublishWorldPartySelection;
        scene.ReadFieldMagicStatRules = (vitals, row) => BattleResources.ReadPlayerNativeStatRules(vitals, row, session.State.BattleLoadouts?.ResolveWeaponId(vitals.Records[row].CharacterId));
        scene.IsFieldMagicAvailable = (spell, seals) => FieldItemCatalog.IsFieldMagic(spell, seals);
        scene.ResolveNativeAutoJunction = Events.ResolveNativeAutoJunction;
        scene.PrepareSalaryEffects = Events.PrepareSalaryEffects;
        scene.SelectedSalaryTable = Events.SelectedSalaryTable;
        scene.ResolveNativeMenuRules = Events.ResolveNativeMenuRules;
        scene.PreserveOtherGuardianCompatibility = Events.PreserveOtherGuardianCompatibility;
        scene.PrepareGlobalSound = Events.PrepareGlobalSound;
        scene.ReadDrawPointCatalog = assets.ReadNativeDrawPointCatalog;
        scene.PublishSalaryEffects = Events.PublishSalaryEffects;
        scene.PrepareChocoboDismountMusic = Events.PrepareChocoboDismountMusic;
        scene.PublishChocoboDismountMusic = Events.PublishChocoboDismountMusic;
        scene.PublishFootstepSound = Events.PublishWorldFootstepSound;
        scene.PublishVehicleSound = frame => WorldVehicleSound?.Invoke(frame);
        ConfigureWorldRandomEncounters(scene);
    }

    private void PublishWorldPartySelection(NativeCharacterVitals next)
    {
        if (Events.PublishWorldPartySelection(next))
        {
            PublishEventProcess();
        }
    }

    private Action PrepareNativeWorldFieldEntry(WorldFieldSelection selection, WorldState finalWorld, short mapLocationId, NativeWorldSalaryState salary)
    {
        using DiagnosticHostPhaseTiming.Scope timing = HostPhaseTiming?.Measure(DiagnosticHostPhase.WorldArrivalPreparation) ?? default;
        GameState departure = session.State;
        if (departure.Scene != SceneKind.WorldMap || worldScene is null || departure.World is null || departure.WorldControls is null || departure.SavedWorld is null)
        {
            throw new NotSupportedException("World field entry requires its current original foot scene and native saved/control provenance.");
        }
        FieldAssets destination = assets.LoadField(selection.Entry.FieldId);
        if (destination.Information is null || selection.Entry.Triangle >= destination.Walkmesh.Triangles.Count || selection.Entry.X == short.MaxValue)
        {
            throw new NotSupportedException("World field entry requires the original explicit-triangle packet and destination INF.");
        }
        int? height = FieldPartyTraceGeometry.ResolveTriangleHeight(destination.Walkmesh, selection.Entry.Triangle, selection.Entry.X, selection.Entry.Y);
        if (height is null)
        {
            throw new InvalidDataException("Original world field entry references an invalid destination triangle plane.");
        }
        WorldEntryVariables inputs = WorldEntryVariables.Read(departure);
        FieldTransition transition = new(selection.Entry.FieldId, selection.Entry.X, selection.Entry.Y, selection.Entry.Triangle, selection.Entry.Direction);
        FieldResourceIdentity identity = new(destination.Id, destination.Name);
        if (finalWorld.NativeScriptedRuntime is not null)
        {
            NativeSavedWorldScriptedReturn scriptedReceipt = finalWorld.NativeScriptedRuntime.Return ?? throw new NotSupportedException("Boat field entry has no actual endpoint saved globals.");
            if (selection.Entry.Index != unchecked((byte)scriptedReceipt.Packet.Extra) || transition != scriptedReceipt.FieldEntry || mapLocationId != scriptedReceipt.MapLocationId)
            {
                throw new InvalidDataException("Prepared scripted arrival differs from its original terminal row or endpoint map metadata.");
            }
            return () => session.CommitPreparedScriptedFieldEntry(departure, finalWorld, transition, identity, salary, ValidatePreparedField);
        }
        if (finalWorld.NativeCarRuntime is not null)
        {
            NativeSavedWorldCarReturn carReceipt = NativeSavedWorldCarReturn.Create(finalWorld, checked((ushort)departure.FieldId), inputs.StoryWord, mapLocationId);
            return () => session.CommitPreparedCarFieldEntry(departure, finalWorld, transition, identity, carReceipt, salary, ValidatePreparedField);
        }
        if (finalWorld.NativeRagnarokRuntime is not null && finalWorld.NativeFootRuntime is null)
        {
            NativeSavedWorldRagnarokReturn ragnarokReceipt = NativeSavedWorldRagnarokReturn.Create(finalWorld, checked((ushort)departure.FieldId), inputs.StoryWord, mapLocationId);
            return () => session.CommitPreparedRagnarokFieldEntry(departure, finalWorld, transition, identity, ragnarokReceipt, salary, ValidatePreparedField);
        }
        if (finalWorld.NativeGardenRuntime is not null && finalWorld.NativeFootRuntime is null)
        {
            NativeSavedWorldGardenReturn gardenReceipt = NativeSavedWorldGardenReturn.Create(finalWorld, checked((ushort)departure.FieldId), inputs.StoryWord, mapLocationId);
            return () => session.CommitPreparedGardenFieldEntry(departure, finalWorld, transition, identity, gardenReceipt, salary, ValidatePreparedField);
        }
        NativeSavedWorldFootReturn receipt = NativeSavedWorldFootReturn.RecordFootDeparture(finalWorld, checked((ushort)departure.FieldId), inputs.StoryWord, mapLocationId);
        return () => session.CommitPreparedWorldFieldEntry(departure, finalWorld, transition, identity, receipt, salary, ValidatePreparedField);

        void ValidatePreparedField(GameState candidate)
        {
            if (candidate.FieldArrival != transition || candidate.PreviousFieldId != departure.FieldId || identity.Id != candidate.FieldId || identity.Name != candidate.FieldName)
            {
                throw new InvalidOperationException("Prepared native world field packet changed before publication.");
            }
        }
    }

    private void ValidateWorldDeparture(NativeWorldTransitionRequest request)
    {
        if (request.Version != 1 || !Enum.IsDefined(request.Origin) || session.State.Scene != SceneKind.Field || Field?.Id != request.SourceFieldId || session.State.FieldId != request.SourceFieldId || Events.FieldId != request.SourceFieldId || Events.Frame != request.SourceFrame || Events.Scene.NativeFieldLoadVersion != 1 || Events.Scene.NativeActorLayoutVersion != 1 || session.WorldControls != request.ControlsAtDeparture || worldScene is not null)
        {
            throw new NotSupportedException("World entry does not match its original canonical field departure.");
        }
        NativeWorldControlState loader = request.ControlsAtDeparture.WithWorldEntryMenuFlag();
        NativeWorldControlState issue = request.Origin == NativeWorldTransitionOrigin.Script ? loader : request.ControlsAtDeparture;
        if (request.ControlsAtIssue != issue || request.ControlsAtLoader != loader || (request.Origin == NativeWorldTransitionOrigin.Gateway) != (request.Gateway is not null))
        {
            throw new NotSupportedException("World entry controls or source metadata disagree with the original request.");
        }
    }

    private static InfGateway CreateInfGateway(FieldGateway gateway, int index)
    {
        byte[] record = new byte[32];
        short[] words = [(short)gateway.Start.X, (short)gateway.Start.Y, (short)gateway.Start.Z, (short)gateway.End.X, (short)gateway.End.Y, (short)gateway.End.Z, gateway.DestinationX, gateway.DestinationY, gateway.DestinationTriangle, unchecked((short)gateway.DestinationField)];
        for (int word = 0; word < words.Length; word++)
        {
            BinaryPrimitives.WriteInt16LittleEndian(record.AsSpan(word * 2), words[word]);
        }
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(20), gateway.Extra20);
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(24), gateway.Extra24);
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(28), gateway.Extra28);
        return new InfGateway(gateway.Start, gateway.End, new FieldTransition(gateway.DestinationField, gateway.DestinationX, gateway.DestinationY, gateway.DestinationTriangle, gateway.Direction), index, record);
    }
}
