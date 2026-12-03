using System.Text.Json;
using System.Text.Json.Nodes;

namespace Memoria.FF8.Runtime;

public sealed partial class GameSession
{
    public NativeFieldButtonInput? FieldButtonInput => State.FieldButtonInput;
    public bool CanStoreFieldButtonInput => true;

    public void SetFieldButtonInput(NativeFieldButtonInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        input.Validate();
        State = State with { FieldButtonInput = input };
    }

    public NativeInputConfiguration? InputConfiguration => State.InputConfiguration;
    public bool CanStoreInputConfiguration => true;

    public void InitializeNewGameInputConfiguration(NativeInputConfiguration configuration)
    {
        if (State.InputConfiguration is not null || State.Scene != SceneKind.Field || State.FieldId != 74 || State.EventState is not null || State.SavedWorld?.Origin.Kind != NativeSavedWorldOriginKind.NativeNewGame)
        {
            throw new NotSupportedException("Input initialization requires the untouched authentic New Game template load.");
        }
        configuration.Validate();
        State = State with { InputConfiguration = configuration };
    }

    public void SetInputConfiguration(NativeInputConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        configuration.Validate();
        State = State with { InputConfiguration = configuration };
    }

    public void RestoreLegacyInputConfiguration(Func<NativeInputConfiguration> readConfiguration)
    {
        GameState prior = State;
        if (!prior.RequiresLegacyInputConfiguration)
        {
            return;
        }
        NativeInputConfiguration configuration = prior.InputConfiguration ?? readConfiguration();
        configuration.Validate();
        NativeFieldButtonInput? input = Remap(prior.FieldButtonInput);
        JsonElement? active = RestoreField(prior.EventState, true);
        JsonElement? departed = RestoreField(prior.DepartingFieldState, false);
        Change(prior with { InputConfiguration = configuration, FieldButtonInput = input, EventState = active, DepartingFieldState = departed, RequiresLegacyInputConfiguration = false }, advancePlaytime: false);

        NativeFieldButtonInput? Remap(NativeFieldButtonInput? buttons)
        {
            return buttons is null ? null : buttons with { Held = configuration.Map(buttons.RawHeld), Pressed = configuration.Map(buttons.RawPressed) };
        }

        JsonElement? RestoreField(JsonElement? snapshot, bool current)
        {
            if (snapshot is not { } field)
            {
                return null;
            }
            JsonObject owner = JsonObject.Create(field)!;
            owner["InputConfiguration"] ??= JsonSerializer.SerializeToNode(configuration, JsonOptions);
            var sample = Remap(owner["FieldButtonInput"]?.Deserialize<NativeFieldButtonInput>(JsonOptions));
            if (sample is { Origin: NativeFieldInputOrigin.GameplayContinuationReset } && owner["Scene"]?["ButtonInput"] is JsonObject legacy && legacy["Version"]?.GetValue<int>() == 2)
            {
                ushort held = legacy["Held"]!.GetValue<ushort>();
                ushort pressed = legacy["Pressed"]!.GetValue<ushort>();
                ushort pulse = legacy["PendingPulse"]!.GetValue<ushort>();
                if (legacy["PendingPressed"]!.GetValue<ushort>() != pulse || legacy["SampledFrame"]!.GetValue<long>() != sample.SampledFrame)
                {
                    throw new InvalidDataException("The legacy field input sample disagrees with its pending edge or field clock.");
                }
                sample = sample with { Origin = NativeFieldInputOrigin.Sampled, RawHeld = configuration.RawForMappedPulse(held), RawPressed = configuration.RawForMappedPulse(pressed), PhysicalHeld = configuration.RawForMappedPulse(legacy["PhysicalHeld"]!.GetValue<ushort>()), PendingPulse = configuration.RawForMappedPulse(pulse), Held = held, Pressed = pressed };
                sample.ValidateSample(sample.SampledFieldId, sample.SampledFrame, configuration);
            }
            if (current)
            {
                input = sample;
            }
            owner["FieldButtonInput"] = JsonSerializer.SerializeToNode(sample, JsonOptions);
            return JsonSerializer.SerializeToElement(owner, JsonOptions);
        }
    }

    internal static JsonElement SerializeFieldInputConfiguration(NativeInputConfiguration? configuration)
        => JsonSerializer.SerializeToElement(configuration, JsonOptions);

    private static void ValidateInputConfigurationCheckpoint(GameState state, JsonElement? vm)
    {
        state.InputConfiguration?.Validate();
        if (vm is not JsonElement snapshot)
        {
            return;
        }
        if (!snapshot.TryGetProperty("InputConfiguration", out JsonElement saved))
        {
            throw new InvalidDataException("Saved VM is missing its canonical native input configuration; migrate this save explicitly.");
        }
        if (!snapshot.TryGetProperty("FieldButtonInput", out JsonElement savedInput) || !JsonElement.DeepEquals(savedInput, JsonSerializer.SerializeToElement(state.FieldButtonInput, JsonOptions)))
        {
            throw new InvalidDataException("Root and VM native input sampler processes disagree.");
        }
        JsonElement expected = SerializeFieldInputConfiguration(state.InputConfiguration);
        if (!JsonElement.DeepEquals(saved, expected))
        {
            throw new InvalidDataException("Root and VM native input configurations disagree.");
        }
    }
}
