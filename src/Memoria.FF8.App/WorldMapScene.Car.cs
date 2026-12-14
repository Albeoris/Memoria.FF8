using System.Numerics;
using Memoria.FF8.Assets;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class WorldMapScene
{
    private void EnsureCarContactCertificate(WorldState state)
    {
        state.NativeCarRuntime!.Validate();
        WorldEntryVariables inputs = WorldEntryVariables.Read(session.State);
        NativeSavedWorldState saved = session.State.SavedWorld!;
        if (state.NativeCarRuntime.RagnarokObjects is not null)
        {
            ValidateCarRagnarok(state, state.NativeCarRuntime);
            return;
        }
        if (state.NativeCarRuntime.GardenObjects is not null)
        {
            ValidateCarGarden(state, state.NativeCarRuntime);
            return;
        }
        if (state.NativeCarRuntime.Allocation is null)
        {
            throw new NotSupportedException("Native car callbacks require their executed dense allocation; migrate the historical snapshot explicitly.");
        }
        ValidateDenseCarAllocation(state, inputs, saved);
        if (state.NativeCarRuntime.ObjectProcess is not null)
        {
            ValidateCarObjects(state, state.NativeCarRuntime);
        }
        else if ((inputs.EventFlags265 & 1) == 0)
        {
            throw new NotSupportedException("Native car rails require their executed object process; migrate the historical snapshot explicitly.");
        }
    }

    private static NativeWorldPathProjectionCertificate CarProjection(WorldState world)
    {
        //557250 establishes the loader baseline; reboarding retains the executed
        //pre-terrain projection while558D70 prepares the next callback's live words.
        NativeWorldFootCameraState camera = world.NativeCarRuntime?.ProjectionCamera ?? throw new InvalidDataException("Native car projection requires its executed pre-terrain camera words.");
        if (camera.TargetX != world.CameraTargetX || camera.TargetRawZ != world.CameraTargetZ || camera.TargetNativeHeight != world.CameraTargetNativeHeight || camera.Yaw != world.CameraYaw || camera.Pitch != (world.NativeCarRuntime!.Forest?.CameraPitch ?? -112) && world.NativeCarRuntime.CameraTransition is null || camera.OffsetY != -341 || camera.OffsetZ != -7168)
        {
            throw new InvalidDataException("Native car projection differs from its actual selected camera and supported loader words.");
        }
        return NativeWorldPathProjectionCertificate.CreateFoot(camera);
    }

    private void ValidateDenseCarAllocation(WorldState state, WorldEntryVariables inputs, NativeSavedWorldState saved)
    {
        NativeCarWorldRuntimeState car = state.NativeCarRuntime!;
        NativeTrainWorldAllocation allocation = car.Allocation!;
        if (saved.Slot4.ShapeId != car.ShapeId)
        {
            throw new NotSupportedException("Native car requires its actual selected saved vehicle.");
        }
        ValidateCarAppendedAllocation(car, inputs);
        NativeTrainWorldAllocation actual = assets.ReadTrainWorldAllocation(inputs.StoryWord, inputs.EventFlags265);
        if (actual.EventFlags103 != allocation.EventFlags103 || actual.Story != allocation.Story || actual.ProgramHash != allocation.ProgramHash || actual.CoordinateHash != allocation.CoordinateHash || !actual.ClauseWords.SequenceEqual(allocation.ClauseWords) || actual.Objects.Length != allocation.Objects.Length || actual.Objects.Where((item, index) => item.Flags != allocation.Objects[index].Flags || !item.CoordinateBytes.SequenceEqual(allocation.Objects[index].CoordinateBytes)).Any())
        {
            throw new InvalidDataException("Native fuel-using car retained allocation differs from its actual original clause and coordinate records.");
        }
    }

    private int DenseCarContact(WorldState cameraState, IReadOnlyList<WorldNativeGardenProbe> probes, int padding)
    {
        NativeCarWorldRuntimeState car = cameraState.NativeCarRuntime!;
        if (car.RagnarokObjects is not null)
        {
            return CarRagnarokContact(cameraState, car, probes, car.EntityType, padding);
        }
        if (car.GardenObjects is not null)
        {
            return CarGardenContact(cameraState, car, probes, car.EntityType, padding);
        }
        NativeWorldPathProjectionCertificate context = CarProjection(cameraState);
        WorldNativeGardenProbe center = probes[0];
        NativeWorldPathWords player = context.RelativeWords(new NativeWorldPathPosition(center.X, center.Y, -center.Z));
        NativeWorldContactShape selected = assets.ReadNativeContactShape(car.ShapeId);
        return WorldStationContactCertificate.Evaluate(assets, car.Allocation!, CarRailBanks(car), player, center.Y, position => context.ProjectNode(position) ?? throw new NotSupportedException(context.UnsupportedReason), context.IsNear, padding, NativeWorldTerrain.ProbeRadius(car.EntityType), selected.Height, appendedObjects: CarContactAppendedObjects(cameraState, car), ignoredObjectIndex: CarSelectedAllocationIndex(car)).ContactIndex;
    }

    private IReadOnlyList<NativeWorldStaticModelDraw> ReadCarModels(WorldState world, Vector3 position, NativeCarWorldRuntimeState car)
    {
        List<NativeWorldStaticModelDraw> models = [new NativeWorldStaticModelDraw(assets.GetCarModel(car.EntityType), new NativeWorldStaticModelPose(position, new NativeWorldPathAngles(checked((short)car.ModelTilt), unchecked((short)(world.BodyYaw - 1024)), 0))) { ObjectId = new(WorldRenderObjectKind.Controlled, 0) }];
        if (car.RagnarokObjects is not null)
        {
            models.AddRange(ReadCarRagnarokModels(world, car, false));
            return models;
        }
        if (car.GardenObjects is not null)
        {
            models.AddRange(ReadCarGardenModels(world, car, false));
            return models;
        }
        if (car.Allocation is not { } allocation)
        {
            return models;
        }
        EnsureCarContactCertificate(world);
        if (car.ObjectProcess is not null)
        {
            ValidateCarObjects(world, car, true);
        }
        models.AddRange(ReadCarRailModels(world, car));
        NativeWorldPathProjectionCertificate context = CarProjection(world);
        for (int index = 0; index < car.AllocatedObjects.Length; index++)
        {
            NativeTrainWorldObject item = car.AllocatedObjects[index];
            if (index == allocation.ControlledObjectIndex || index == CarSelectedAllocationIndex(car) || item.ShapeId == 94 || !context.IsNear(item.Position))
            {
                continue;
            }
            NativeWorldPathNodeProjection projection = context.ProjectNode(item.Position) ?? throw new NotSupportedException(context.UnsupportedReason);
            if (SubmitWorldModel(world, context, projection))
            {
                models.Add(new NativeWorldStaticModelDraw(assets.ReadScriptedStaticModel(item.ShapeId), new NativeWorldStaticModelPose(context.CanonicalModelAnchor(projection), WorldStaticModelTransform.AnimatedAllocationAngles(item, car.AllocationAnimationCounter))) { ObjectId = new(WorldRenderObjectKind.Allocation, index) });
            }
        }
        return models;
    }

    private WorldState StepCar(WorldState before, int movementSpeedPercent, float horizontal, float vertical, float cameraHorizontal, int priorGraphicsSpeed, ref NativeWorldSalaryState salary, out WorldFieldSelection? fieldEntry, out uint salaryMovementUnits, out int graphicsSpeed, bool mapOnly = false)
    {
        NativeCarWorldRuntimeState car = before.NativeCarRuntime!;
        bool cameraEnabled = !mapOnly && before.EventUi?.ScriptMode is null or 0 or 13;
        car.Validate();
        fieldEntry = null;
        // Original5573C0 supplies signed steering/throttle bytes to557A90.
        // Full digital input retains127; fractional input keeps stick magnitude.
        int steering = ReadSignedMovementComponent(-horizontal);
        bool orbit = before.OrbitCamera is { Active: true };
        int turnShift = !orbit && car.AnimationVariant == 0 && Math.Abs(unchecked((short)before.CameraYaw) - unchecked((short)before.BodyYaw)) > 511 ? 3 : 2;
        int bodyYaw = WrapYaw(before.BodyYaw + (-steering >> turnShift));
        int throttle = ReadSignedMovementComponent(-vertical);
        int maximumSpeed = 64;
        if (car.EntityType != 33 && throttle != 0)
        {
            NativeEconomy economy = session.State.Economy ?? throw new NotSupportedException("Native fuel-using car throttle requires its actual fuel inventory.");
            economy.Validate();
            if (!economy.Items.Any(item => item.ItemId == 162 && item.Count != 0) && car.MovementMagnitude20409F4 != 0)
            {
                maximumSpeed >>= 2;
            }
        }
        int speed = throttle == 0 ? Math.Abs(car.Speed) <= 4 ? 0 : car.Speed + (car.Speed > 0 ? -4 : 4) : Math.Clamp(car.Speed + throttle / 48, -maximumSpeed, maximumSpeed);
        (int moveX, int graphicsZ) = Rotate(0, speed, bodyYaw);
        // Native speed latches drive fuel, vibration and presentation; scale only the ground-query translation.
        graphicsSpeed = NativeWorldVectorMagnitude.Truncate(moveX, 0, graphicsZ);
        moveX = ScalePlayerMovement(moveX, movementSpeedPercent);
        graphicsZ = ScalePlayerMovement(graphicsZ, movementSpeedPercent);
        // 557A90 computes this callback's motion before applying the prior selected terrain yaw.
        bodyYaw = WrapYaw(bodyYaw + (car.GroundYaw!.Value >> 3));
        int x = WrapCoordinate(before.X + moveX, 262144);
        int z = WrapCoordinate(before.Z - graphicsZ, 196608);
        int delta = YawDelta(bodyYaw, before.CameraYaw);
        int followLimit = Math.Min(128, Math.Abs(delta >> 1));
        int follow = Math.Clamp(car.CameraFollowSpeed + (Math.Abs(delta) >= 64 ? 8 : -2), 0, followLimit);
        int cameraYaw = WrapYaw(before.CameraYaw + (delta > 0 ? follow >> 3 : -(follow >> 3)));
        int cameraVelocity = car.ManualCameraVelocity;
        if (orbit)
        {
            cameraVelocity = 0;
            cameraYaw = before.CameraYaw;
            follow = car.CameraFollowSpeed;
        }
        else if (car.AnimationVariant == 1 && cameraEnabled)
        {
            (cameraYaw, cameraVelocity) = NativeVehicleCamera.Step(before.CameraYaw, cameraVelocity, NativeWorldEntryControl.DelayAfterCallback(before.Frame + 1, 0) > 0 ? 0 : cameraHorizontal);
            follow = car.CameraFollowSpeed;
        }
        if (!cameraEnabled)
        {
            follow = car.CameraFollowSpeed;
            cameraYaw = before.CameraYaw;
        }
        car = car with { ManualCameraVelocity = cameraVelocity };
        short cameraPitch = car.Forest?.CameraPitch ?? -112;
        if (car.CameraTransition is not null && cameraEnabled)
        {
            NativeWorldProcess process = session.WorldProcess! with { CameraCooldown = salary.CarCameraCooldown ?? car.Forest!.CameraCooldown };
            NativeForestCameraResult cameraStep = process.StepOrdinaryCamera(cameraPitch, before.GroundType!.Value, car.EntityType, car.PriorTerrainOcclusion!.Value);
            cameraPitch = cameraStep.Pitch;
            car = car with { Forest = car.Forest! with { CameraPitch = cameraPitch, CameraCooldown = cameraStep.Process.CameraCooldown } };
            salary = salary.WithCarTransferCooldown(before, cameraStep.Process.CameraCooldown);
        }
        int targetX = (before.X + NearWrapped(before.CameraTargetX, before.X, 262144)) >> 1;
        int targetZ = (before.Z + NearWrapped(before.CameraTargetZ, before.Z, 196608)) >> 1;
        int targetHeight = (3 * before.CameraTargetNativeHeight + before.NativeHeight - 256) >> 2;
        if (car.EntityType != 33 || car.ObjectProcess is not null || car.CameraTransition is not null)
        {
            car = car with { ProjectionCamera = new NativeWorldFootCameraState(before.X, before.Z, before.NativeHeight, targetX, targetZ, targetHeight, cameraYaw, cameraPitch, -341, -7168) { ProjectionDistance = car.CameraTransition?.ProjectionDistance ?? 1024 } };
        }
        WorldState candidate = before with { Frame = before.Frame + 1, X = x, Z = z, BodyYaw = bodyYaw, CameraYaw = cameraYaw, CameraTargetX = targetX, CameraTargetZ = targetZ, CameraTargetNativeHeight = targetHeight, NativeCarRuntime = car };
        car = StepCarObjects(before with { CameraYaw = cameraYaw, CameraTargetX = targetX, CameraTargetZ = targetZ, CameraTargetNativeHeight = targetHeight, NativeCarRuntime = car }, car, car.EntityType);
        candidate = candidate with { NativeCarRuntime = car };
        if (mapOnly)
        {
            salaryMovementUnits = (uint)car.MovementMagnitude20409F4!.Value / 8;
            return candidate with { X = before.X, Z = before.Z, NativeCarRuntime = CompleteCarObjectCallback(car with { Speed = speed, CameraFollowSpeed = follow }, before.X, before.Z, before.NativeHeight) };
        }
        car = StepCarAllocationAnimation(car, before);
        candidate = candidate with { NativeCarRuntime = car };
        EnsureCarContactCertificate(candidate);
        int previousHeight = -unchecked((short)(before.NativeHeight - (before.GroundType is <= 5 ? 320 : 0)));
        // Drawing uses the prior ground pointers and lookup cache before this callback's movement query.
        (int tilt, int tiltBlend) = CarModelTilt(before, bodyYaw, car);
        NativeWorldForestState forest = car.Forest ?? throw new NotSupportedException("Ordinary car callbacks require their retained native forest owner; migrate this historical save explicitly.");
        //550070 reads the selected allocation's retained pose, not5472C0's local render tilt.
        car = car with { Forest = forest.AdvanceCar(before.GroundType!.Value, car.EntityType, new(before.X, before.NativeHeight, -before.Z), 0, checked((short)before.BodyYaw), 0, priorGraphicsSpeed, assets.ForestTables.Random, assets.ForestTables.AllEffects) };
        candidate = candidate with { NativeCarRuntime = car };
        int proposedMoveX = NearWrapped(x, before.X, 262144) - before.X;
        int proposedGraphicsZ = before.Z - NearWrapped(z, before.Z, 196608);
        int? selectedGroup = horizontal > 0 ? 0 : horizontal < 0 ? 1 : null;
        //53BB90 queries the selected terrain fan before publishing XYZ. A hard contact rejects
        //that commit; padding200 alone retains proximity and accepts ordinary movement.
        WorldNativeGroundResult ground = assets.ResolveNativeGround(before.X, before.Z, proposedMoveX, proposedGraphicsZ, previousHeight, selectedGroup, car.GroundCache!, replacements, car.EntityType, footprintContact: car.Allocation is not null || car.GardenObjects is not null || car.RagnarokObjects is not null ? (probes, padding) => DenseCarContact(candidate, probes, padding) : null);
        candidate = candidate with { X = ground.X, Z = ground.Z };
        if (car.CameraTransition is not null)
        {
            var occlusion = assets.CertifyNativeTerrainCameraOcclusion(car.ProjectionCamera!, unchecked((short)previousHeight), replacements, car.EntityType);
            car = car with { PriorTerrainOcclusion = occlusion.Occluded ?? throw new NotSupportedException(occlusion.Reason) };
        }
        WorldGround? accepted = ground.Center?.Ground;
        int height = accepted is WorldGround selected ? NativeWorldTerrain.ResolveHeight(car.EntityType, -(int)selected.Height, selected.Triangle.GroundType, before.NativeHeight).Height : before.NativeHeight;
        // Accepted53BB90 retains the unrotated raw velocity, even when a sliding candidate wins.
        salaryMovementUnits = NativeWorldSalaryMovement.AcceptedVectorUnits(ground.Blocked ? 0 : moveX, 0, ground.Blocked ? 0 : graphicsZ);
        car = CompleteCarObjectCallback(car with { Speed = speed, CameraFollowSpeed = follow, TerrainTiltBlend = tiltBlend, ModelTilt = tilt + tiltBlend, GroundCache = ground.Cache, GroundYaw = ground.GroundYaw, MovementMagnitude20409F4 = ground.Blocked ? 0 : graphicsSpeed, PrimaryContact = ground.PrimaryContact, BroadContact = ground.BroadContact }, candidate.X, candidate.Z, height);
        return candidate with { NativeHeight = height, GroundType = accepted?.Triangle.GroundType ?? before.GroundType, NativeCarRuntime = car };
    }

    private (int Tilt, int Blend) CarModelTilt(WorldState before, int bodyYaw, NativeCarWorldRuntimeState car)
    {
        int lookahead = assets.ReadNativeContactShape(car.ShapeId).Length >> 1;
        (int aheadX, int aheadGraphicsZ) = Rotate(lookahead, 0, bodyYaw - 1024);
        (int Tilt, int Blend)? result = null;
        foreach (NativeWorldGroundAlternative alternative in car.GroundCache!.Alternatives)
        {
            byte currentType = assets.ResolveNativeGroundIdentity(alternative.CurrentGround, replacements).GroundType;
            byte previousType = assets.ResolveNativeGroundIdentity(alternative.PreviousGround, replacements).GroundType;
            int blend = Math.Max(0, (currentType == previousType ? car.TerrainTiltBlend : 64) - 16);
            WorldGroundSelection? ahead = assets.LookupNativeGround(before.X + aheadX, before.Z - aheadGraphicsZ, replacements, alternative.Entries);
            int tilt = ahead is not null && (ahead.Ground.Triangle.VertexFlags & 0x40) != 0 && Math.Abs(before.NativeHeight + ahead.Ground.Height) < 200 ? Math.Clamp(NativeRound(Math.Atan2(-before.NativeHeight - ahead.Ground.Height, lookahead) * NativeAtanScale) >> 1, -128, 128) : 0;
            if (result is not null && result.Value != (tilt, blend))
            {
                throw new NotSupportedException("Retained native car cache alternatives disagree on model ground tilt.");
            }
            result = (tilt, blend);
        }
        return result!.Value;
    }
}
