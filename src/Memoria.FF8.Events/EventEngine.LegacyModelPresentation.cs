using System.Globalization;
using System.Numerics;
using System.Text.Json;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Events;

public sealed partial class EventEngine
{
    private void RestoreLegacyModelPresentation(Checkpoint saved, JsonElement snapshot)
    {
        if (!snapshot.TryGetProperty("LegacyModelPresentation", out JsonElement migration))
        {
            return;
        }
        if (migration.ValueKind != JsonValueKind.Object || !migration.TryGetProperty("Version", out JsonElement version) || !version.TryGetInt32(out int value) || value != 1)
        {
            throw new InvalidDataException("Invalid legacy model-presentation migration.");
        }
        if (NativeRuntimeProfile is not { IsVerified: true } || program is null)
        {
            return;
        }
        if (saved.Scene.NativeActorObjectIds.Any(id => (uint)id >= saved.Actors.Length || saved.Actors[id].ObjectId != id))
        {
            throw new InvalidDataException("Saved native model layout contains an invalid actor.");
        }

        NativeFieldModelPartsState? bank = saved.Scene.ModelParts;
        if (bank is not null && (bank.Instances is null || bank.Instances.Length > 32 || bank.Instances.Any(instance => instance is null) || bank.Resources is null || bank.Draws is null))
        {
            throw new InvalidDataException("Saved native model registrations are malformed.");
        }
        if (bank is null && saved.DefaultsStarted && ReadNativeModelParts is not null)
        {
            NativeFieldModelInstance[] instances = saved.Scene.NativeActorObjectIds.Select(id => saved.Actors[id]).Where(actor => actor.RenderModelId is >= 0 and <= 255).Select(actor => new NativeFieldModelInstance(actor.ObjectId, actor.RenderModelId)).ToArray();
            Dictionary<int, NativeModelPartResourceState> resources = [];
            foreach (int model in instances.Select(instance => instance.ModelId).Distinct())
            {
                NativeModelPartsDefinition definition = ReadNativeModelParts(model) ?? throw new InvalidDataException("Saved native actor has no selected model-part definition.");
                resources.Add(model, NativeModelPartResourceState.Create(definition));
            }
            bank = new NativeFieldModelPartsState(resources, instances, []);
        }

        foreach (int id in program.NativeObjects.Take(program.NativeActorCount))
        {
            ActorState actor = saved.Actors[id];
            bool bound = saved.DefaultsStarted && saved.Scene.NativeActorObjectIds.Contains(id);
            int? model = bound ? bank?.Instances.FirstOrDefault(instance => instance.ObjectId == id)?.ModelId ?? (actor.ModelId is >= 0 and <= 255 ? actor.ModelId : -1) : null;
            actor.NativeAnimationHeader ??= RestoreLegacyAnimation(actor, model);
            actor.NativeAnimationBackup ??= new(1, 0, 0, 0, 0, 0, 0);
            if (actor.NativeTurnMode580 is null)
            {
                actor.NativeTurnMode580 = actor.RotationFrames > 0
                    ? actor.RotationUsesNativeCosine ? (byte)2 : (byte)1
                    : saved.Fibers.Any(fiber => fiber.ObjectId == id && fiber.WaitReason == WaitReason.NativeTurnCompletion) ? (byte)3 : (byte)0;
            }
            actor.NativeRendererMode599 ??= 17;
            actor.NativeEyeBlinkParameter611 ??= 128;
            actor.NativeEyes ??= new(1, 0x80000, null, null, null);
            actor.NativeFootstepSpecial ??= actor.CharacterId is 3 or 4 or 5 or 7;
        }

        if (bank is null || bank.CacheReset is not null || !saved.DefaultsStarted)
        {
            return;
        }
        JsonElement legacyDraws = default;
        if (snapshot.GetProperty("Scene").TryGetProperty("ModelParts", out JsonElement modelParts) && modelParts.ValueKind == JsonValueKind.Object)
        {
            modelParts.TryGetProperty("Draws", out legacyDraws);
        }
        Dictionary<int, NativeModelPartDraw> draws = new(bank.Draws);
        bool drawEnabled = !IsNativeModelRegistrationOnly(saved.Scene, saved.Frame) && !saved.TransitionRequested && NativeModelDrawEnabled(saved.Scene, saved.MovieSource, saved.Frame, true);
        foreach (NativeFieldModelInstance instance in bank.Instances)
        {
            if ((uint)instance.ObjectId >= saved.Actors.Length)
            {
                throw new InvalidDataException("Saved model presentation refers to an invalid actor.");
            }
            ActorState actor = saved.Actors[instance.ObjectId];
            NativeModelPartDraw? draw = draws.GetValueOrDefault(instance.ObjectId);
            if (draw is null && (!actor.Visible || !drawEnabled))
            {
                continue;
            }

            NativeModelPartsDefinition definition = ReadNativeModelParts?.Invoke(instance.ModelId) ?? throw new InvalidDataException("Saved model presentation has no selected resource.");
            NativeModelPartResourceState state = bank.Resources[instance.ModelId];
            if (draw is null)
            {
                draw = new(saved.Frame, instance.ModelId, new(new(state.Translations))) { Origin = NativeModelPartDrawOrigin.SnapshotReconstruction };
            }
            else if (legacyDraws.ValueKind == JsonValueKind.Object && legacyDraws.TryGetProperty(instance.ObjectId.ToString(CultureInfo.InvariantCulture), out JsonElement legacyDraw) && legacyDraw.TryGetProperty("LegacySkinTranslations", out JsonElement skins))
            {
                draw = draw with { SampleState = RestoreLegacySkinSample(state, definition, skins, actor.Visible && draw.Frame == saved.Frame), Origin = NativeModelPartDrawOrigin.SnapshotReconstruction };
            }
            draws[instance.ObjectId] = draw;

            if (actor.NativeFootstepModelOrigin is null && CaptureFootstepModelOrigin is not null)
            {
                if (draw.Frame == saved.Frame && !saved.MovieProgressExpected && !services.IsMoviePlaying)
                {
                    actor.NativeFootstepModelOrigin = CaptureFootstepModelOrigin(new(actor, ReadNativeScriptPosition(actor), instance.ModelId, draw.Frame) { CameraIndex = saved.Scene.CameraIndex });
                }
                else
                {
                    actor.NativeFootstepModelOrigin = new(1, draw.Frame, instance.ModelId, saved.Scene.CameraIndex, null, "The historical save did not preserve the camera and model position for this draw.");
                }
            }
        }
        saved.Scene.ModelParts = bank with { Draws = draws };
    }

    private NativeActorAnimationHeader RestoreLegacyAnimation(ActorState actor, int? model)
    {
        if (model is null)
        {
            return new(1, 255, 0, unchecked((ushort)actor.AnimationSpeed), 0, 0, 0, null);
        }
        if (actor.AnimationId is < 0 or > byte.MaxValue || !float.IsFinite(actor.AnimationFrame) || actor.AnimationFrame is < 0 or >= 4096 || actor.AnimationFirst is < 0 or >= 4096 || actor.AnimationLast is < 0 or >= 4096)
        {
            throw new InvalidDataException("Invalid animation values in a historical field snapshot.");
        }
        if (model == -1)
        {
            return new(1, (byte)actor.AnimationId, null, unchecked((ushort)actor.AnimationSpeed), (ushort)(actor.AnimationFirst * 16), null, null, model);
        }
        int fullFrames = AnimationFrameCount?.Invoke(model.Value, actor.AnimationId) ?? throw new InvalidDataException("Saved actor animation has no selected model frame table.");
        if (fullFrames <= 0)
        {
            throw new InvalidDataException("Saved actor animation selector has no frames in the selected model.");
        }
        int frameLimit = actor.AnimationLoop && actor.AnimationFirst == 0 && actor.AnimationLast == 0 ? fullFrames : Math.Min(actor.AnimationLast + 1, fullFrames);
        ushort terminal = unchecked((ushort)(frameLimit * 16));
        ushort phase = (ushort)Math.Min((int)(actor.AnimationFrame * 16), terminal == 0 ? ushort.MaxValue : terminal - 1);
        ushort flags = 0;
        if (actor.AnimationLoop)
        {
            flags |= AnimationRepeating;
        }
        if (actor.AnimationKeep)
        {
            flags |= AnimationHold;
        }
        if (!actor.AnimationPlaying)
        {
            flags |= AnimationFrozen | AnimationComplete;
        }
        return new(1, (byte)actor.AnimationId, phase, unchecked((ushort)actor.AnimationSpeed), (ushort)(actor.AnimationFirst * 16), terminal, flags, model);
    }

    private static NativeModelPartResourceState RestoreLegacySkinSample(NativeModelPartResourceState state, NativeModelPartsDefinition definition, JsonElement skins, bool completeSample)
    {
        Dictionary<int, Vector3> offsets = skins.Deserialize<Dictionary<int, Vector3>>(CheckpointOptions) ?? throw new InvalidDataException("Empty historical skin translation receipt.");
        bool Matches(NativeModelPartResourceState sample)
        {
            IReadOnlyDictionary<int, Vector3> computed = sample.ReadSkinTranslations(definition);
            return offsets.Count == computed.Count && computed.All(entry => offsets.TryGetValue(entry.Key, out Vector3 offset) && offset == entry.Value);
        }

        if (Matches(state))
        {
            return new(new(state.Translations));
        }
        // A live counter usually represents the visit after the one stored in the draw. Only
        // accept a prior candidate when the selected native sampler reproduces every saved offset.
        Dictionary<int, NativeModelPartTranslation> prior = new(state.Translations);
        foreach ((int part, NativeModelPartTranslation translation) in state.Translations)
        {
            int counter = translation.Counter - definition.Parts[part].SkinBindingCount;
            if (counter is >= 1 and <= short.MaxValue && counter <= translation.Duration)
            {
                prior[part] = translation with { Counter = (short)counter, Mode = 1 };
            }
        }
        NativeModelPartResourceState previous = new(prior);
        if (Matches(previous))
        {
            return previous;
        }

        Dictionary<int, NativeModelPartTranslation> parts = [];
        int recovered = 0;
        for (int index = 0; index < definition.Parts.Count; index++)
        {
            NativeModelPartDefinition part = definition.Parts[index];
            if (part.SkinBindingCount == 0 || !offsets.TryGetValue(part.FirstSkinBinding, out Vector3 offset) || offset.X is < short.MinValue or > short.MaxValue || offset.Y is < short.MinValue or > short.MaxValue || offset.Z is < short.MinValue or > short.MaxValue)
            {
                continue;
            }
            bool constant = true;
            for (int skin = part.FirstSkinBinding + 1; skin < part.FirstSkinBinding + part.SkinBindingCount; skin++)
            {
                constant &= offsets.TryGetValue(skin, out Vector3 other) && other == offset;
            }
            if (constant)
            {
                parts.Add(index, new(1, (short)offset.X, (short)offset.Y, (short)offset.Z, (short)offset.X, (short)offset.Y, (short)offset.Z, 1, 4));
                recovered += part.SkinBindingCount;
            }
        }
        // Keep the live process independently. If the older draw sampled different offsets within one
        // part and no equivalent logical input survives, the current part position is a neutral visual reset.
        NativeModelPartResourceState settled = new(parts);
        return recovered == offsets.Count && (!completeSample || parts.Keys.Order().SequenceEqual(state.Translations.Keys.Order())) && Matches(settled) ? settled : new(new(state.Translations));
    }
}
