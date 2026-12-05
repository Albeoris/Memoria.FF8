namespace Memoria.FF8.Runtime;

/// <summary>Transaction-local owners accumulated over actual world callbacks.</summary>
public sealed partial record NativeWorldSalaryState
{
    private NativeWorldSalaryState(GameState departure)
    {
        Departure = departure;
        WorldEntryMemory = departure.WorldEntryMemory;
        SeeD = departure.SeeD;
        Economy = departure.Economy;
        Presentation = departure.SalaryPresentation;
        SoundProcess = departure.GlobalSoundProcess;
        EventRandom = departure.EventRandom;
        RandomEncounters = departure.RandomEncounters;
        VibrationProcess = departure.VibrationProcess;
        FuelDistance112 = departure.SavedWorld?.FuelDistance112;
        SavedWorldEvents = departure.SavedWorld;
        EventUi = departure.World?.EventUi;
        InputHistory = departure.WorldProcess?.InputHistory;
        TextureAnimation = departure.WorldProcess?.TextureAnimation;
        ForcedAnimationC76628 = departure.WorldProcess?.ForcedAnimationC76628;
        WaterStepEdges2045C7C = departure.WorldProcess?.WaterStepEdges2045C7C;
        // Historical snapshots restore presentation from the retained phase without replaying contacts.
        FootstepSoundEdges = departure.WorldProcess?.FootstepSoundEdges ?? ReadFootstepSoundEdges(departure.World);
        MountWaterStepEdges = departure.WorldProcess?.MountWaterStepEdges ?? 0;
        CompanionWaterStepEdges = departure.WorldProcess?.CompanionWaterStepEdges ?? 0;
        PreviousContactC76784 = departure.WorldProcess?.PreviousContactC76784;
        FuelMessageMovementCallbacks = departure.WorldProcess?.FuelMessageMovementCallbacks2045C78 ?? 0;
        CarCameraCooldown = departure.World?.NativeCarRuntime is null ? null : departure.WorldProcess?.CameraCooldown ?? throw new NotSupportedException("Native car callbacks require the actual shared camera cooldown owner.");
    }

    public GameState Departure { get; }
    public long Callbacks { get; private init; }
    public long Payments { get; private init; }
    public uint MovementUnits { get; private init; }
    public NativeSeeDState? SeeD { get; private init; }
    public NativeEconomy? Economy { get; private init; }
    public NativeSalaryPresentation? Presentation { get; private init; }
    public NativeGlobalSoundProcess? SoundProcess { get; private init; }
    public NativeEventRandomState? EventRandom { get; private init; }
    public RandomEncounterSessionState? RandomEncounters { get; init; }
    public NativeVibrationProcessState? VibrationProcess { get; private init; }
    public uint? FuelDistance112 { get; private init; }
    public NativeSavedWorldState? SavedWorldEvents { get; private init; }
    public NativeWorldEventUi? EventUi { get; private init; }
    public int? CarCameraCooldown { get; private init; }
    public NativeWorldInputHistory? InputHistory { get; private init; }
    public NativeWorldTextureAnimationState? TextureAnimation { get; private init; }
    public int? ForcedAnimationC76628 { get; private init; }
    public byte? WaterStepEdges2045C7C { get; private init; }
    private byte FootstepSoundEdges { get; init; }
    public byte MountWaterStepEdges { get; private init; }
    public byte CompanionWaterStepEdges { get; private init; }
    public int? PreviousContactC76784 { get; private init; }
    public int FuelMessageMovementCallbacks { get; private init; }

    public NativeWorldSalaryState WithSoundProcess(NativeGlobalSoundProcess sound)
    {
        return this with { SoundProcess = sound };
    }

    public NativeWorldSalaryState WithPreviousContact(int? contact)
    {
        if (contact < -1)
        {
            throw new InvalidDataException("Native previous contact has an invalid dense object index.");
        }
        return this with { PreviousContactC76784 = contact };
    }

    public NativeWorldSalaryState WithForcedAnimation(int value)
    {
        if (value is not (-1 or 0 or 4))
        {
            throw new ArgumentOutOfRangeException(nameof(value));
        }
        return this with { ForcedAnimationC76628 = value };
    }

    public NativeWorldSalaryState WithWaterStepEdges(byte? edges)
    {
        if (edges > 3)
        {
            throw new InvalidDataException("Native footprint edge flags are outside their two-bit owner.");
        }
        return this with { WaterStepEdges2045C7C = edges };
    }

    public NativeWorldSalaryState SampleFootstepSounds(WorldState world, out byte contacts)
    {
        contacts = 0;
        if (!IsFootstepSoundAnimation(world))
        {
            return this;
        }

        byte edges = ReadFootstepSoundEdges(world);
        contacts = (byte)(edges & ~FootstepSoundEdges);
        return this with { FootstepSoundEdges = edges };
    }

    private static bool IsFootstepSoundAnimation(WorldState? world)
    {
        return world is { AnimationId: 1, NativeFootRuntime: { EntityType: var entityType } } && NativeWorldEntityTypes.IsOrdinaryFoot(entityType);
    }

    private static byte ReadFootstepSoundEdges(WorldState? world)
    {
        // 542620 updates slot 0 before slot 1 and leaves both latches alone outside animation 1.
        if (!IsFootstepSoundAnimation(world))
        {
            return 0;
        }
        return (byte)(world!.AnimationCounter >= 272 ? 3 : world.AnimationCounter >= 112 ? 2 : 0);
    }

    public NativeWorldSalaryState WithChocoboWaterStepEdges(byte mount, byte companion)
    {
        return this with { MountWaterStepEdges = mount, CompanionWaterStepEdges = companion };
    }

    public static NativeWorldSalaryState Begin(GameState departure)
    {
        ArgumentNullException.ThrowIfNull(departure);
        return new NativeWorldSalaryState(departure);
    }

    public NativeWorldSalaryState BeginWorldEventCallback()
    {
        return this with { EventUi = EventUi?.BeginCallback() };
    }

    public NativeWorldSalaryState AdvanceTextureAnimation(int entityType, byte scriptMode)
    {
        NativeWorldTextureAnimationState animation = TextureAnimation ?? throw new NotSupportedException("Native world texture animation requires its retained process clocks; migrate this save explicitly.");
        return this with { TextureAnimation = animation.AdvanceWorldCallback(entityType, scriptMode) };
    }

    public NativeWorldSalaryState WithWorldInputSample(uint buttons)
    {
        return this with { InputHistory = Departure.World?.Frame == 0 && Callbacks == 0 ? NativeWorldInputHistory.SampleAfterWorldLoad(InputHistory, buttons) : NativeWorldInputHistory.Sample(InputHistory, buttons) };
    }

    public NativeWorldSalaryState WithWorldScriptMode(byte mode)
    {
        return this with { EventUi = RequireWorldEventUi().WithScriptMode(mode) };
    }

    private NativeWorldEventUi RequireWorldEventUi()
    {
        NativeWorldEventUi ui = EventUi ?? throw new NotSupportedException("Native world UI commands require authenticated script-mode and window ownership; an omitted historical owner needs an explicit migration.");
        ui.Validate();
        return ui;
    }

    public NativeWorldSalaryState Advance(NativeSalaryResult? result, NativeSalaryPresentation? presentation, NativeGlobalSoundProcess? soundProcess, uint movementUnits, int uiTicks, int? vibrationClockUnits = null)
    {
        result?.SeeD.Validate();
        result?.Economy?.Validate();
        presentation?.Validate();
        soundProcess?.Validate();
        EventRandom?.Validate();
        RandomEncounters?.Validate();
        NativeVibrationProcessState? vibration = VibrationProcess?.Advance(vibrationClockUnits ?? uiTicks);
        if (movementUnits > 5792 || Presentation is not null && presentation is null || SoundProcess is not null && soundProcess is null || Economy is not null && result is not null && result.Economy is null)
        {
            throw new InvalidDataException("World callback lost a current salary process owner or its native movement bound.");
        }
        return this with { Payments = result?.Payment is null ? Payments : checked(Payments + 1), Callbacks = checked(Callbacks + 1), MovementUnits = checked(MovementUnits + movementUnits), SeeD = result?.SeeD ?? SeeD, Economy = result?.Economy ?? Economy, Presentation = presentation, SoundProcess = soundProcess, VibrationProcess = vibration, EventUi = EventUi?.AdvanceText(uiTicks, InputHistory?.CurrentButtons ?? 0) };
    }

    public GameState ApplyTo(GameState candidate, WorldState finalWorld)
    {
        if (Departure.Scene != SceneKind.WorldMap || Departure.World is null || Callbacks != finalWorld.Frame - Departure.World.Frame || MovementUnits > (ulong)Callbacks * 5792 || (finalWorld.NativeScriptedRuntime is not null || finalWorld.NativeTrainRuntime is not null) && MovementUnits != 0)
        {
            throw new InvalidDataException("World salary owners do not belong to the actual callback sequence.");
        }
        return ApplyOwnersTo(candidate);
    }

    private GameState ApplyOwnersTo(GameState candidate)
    {
        candidate = ApplyMovementProgress(candidate);
        SeeD?.Validate();
        Economy?.Validate();
        Presentation?.Validate();
        SoundProcess?.Validate();
        EventRandom?.Validate();
        VibrationProcess?.Validate();
        EventUi?.Validate();
        InputHistory?.Validate();
        if (Economy is not null && Departure.CharacterVitals is not null && Economy.InitOutSha256 != Departure.CharacterVitals.InitOutSha256)
        {
            throw new InvalidDataException("World salary and character owners have different authentic initialization.");
        }
        WorldEntryMemory?.ValidateEventMemory(candidate.EventMemory);
        NativeWorldProcess? process = candidate.WorldProcess;
        if (process is not null)
        {
            process = process with { ForcedAnimationC76628 = ForcedAnimationC76628, TextureAnimation = TextureAnimation, WaterStepEdges2045C7C = WaterStepEdges2045C7C, FootstepSoundEdges = FootstepSoundEdges, MountWaterStepEdges = MountWaterStepEdges, CompanionWaterStepEdges = CompanionWaterStepEdges, PreviousContactC76784 = PreviousContactC76784, FuelMessageMovementCallbacks2045C78 = FuelMessageMovementCallbacks };
        }
        if (InputHistory is not null)
        {
            process = (process ?? throw new NotSupportedException("World input publication requires its persistent process owner.")) with { InputHistory = InputHistory };
        }
        if (CarCameraCooldown is int cooldown)
        {
            process = (process ?? throw new NotSupportedException("Car camera publication requires its persistent process owner.")) with { CameraCooldown = cooldown };
        }
        return candidate with { World = candidate.World is { } world ? world with { EventUi = EventUi } : candidate.World, CharacterVitals = DrawPointVitals ?? candidate.CharacterVitals, SeeD = SeeD, Economy = Economy?.DeepCopy(), SalaryPresentation = Presentation, GlobalSoundProcess = SoundProcess, EventRandom = EventRandom, RandomEncounters = RandomEncounters, VibrationProcess = VibrationProcess, WorldEntryMemory = WorldEntryMemory, SavedWorld = ApplySavedWorldOwners(candidate.SavedWorld), WorldProcess = process };
    }

    public NativeWorldSalaryState PrepareDrawPointAging(uint movementUnits)
    {
        NativeEventRandomState random = EventRandom ?? throw new NotSupportedException("Native world6519D0 requires its actual shared random process and saved draw-point bank.");
        return this with { EventRandom = random.AdvanceMovement(movementUnits) };
    }

    public NativeWorldSalaryState PrepareCarVibration(int entityType, NativeVibrationBank bank)
    {
        NativeVibrationProcessState vibration = VibrationProcess ?? throw new NotSupportedException("Native car vibration requires its current process queue and prior graphics-speed latch.");
        return this with { VibrationProcess = vibration.SampleCarStart(entityType, bank) };
    }

    public NativeWorldSalaryState WithGraphicsSpeed(int magnitude)
    {
        NativeVibrationProcessState vibration = VibrationProcess ?? throw new NotSupportedException("Native world graphics magnitude has no current process owner.");
        NativeVibrationProcessState next = vibration with { GraphicsSpeed20409F0 = magnitude };
        next.Validate();
        return this with { VibrationProcess = next };
    }

    public NativeWorldSalaryState PrepareCarFuel(byte entityType, byte groundType, int rawMagnitude, Func<byte, NativeWorldMessage>? prepareMessage = null)
    {
        if (!NativeCarWorldRuntimeState.IsSupportedEntity(entityType) || rawMagnitude is < 0 or > 64)
        {
            throw new NotSupportedException("Native car fuel requires the supported entity and actual raw car velocity magnitude.");
        }
        NativeWorldSalaryState staged = AdvanceFuelMessage(rawMagnitude);
        if (entityType == 33 || staged.EventUi?.ScriptMode is > 0)
        {
            return staged;
        }
        uint distance = FuelDistance112 ?? throw new NotSupportedException("Native car fuel requires its executed saved-world DWORD112 owner.");
        NativeEconomy economy = Economy ?? throw new NotSupportedException("Native car fuel requires its canonical original inventory pairs.");
        economy.Validate();
        //54FDA0 tests the old unsigned DWORD before adding this callback's raw velocity.
        if (distance >= 0x20000)
        {
            int slot = Array.FindIndex(economy.Items, item => item.ItemId == 162 && item.Count != 0);
            byte remaining = slot < 0 ? (byte)0 : (byte)(economy.Items[slot].Count - 1);
            NativeWorldMessage message = (prepareMessage ?? throw new NotSupportedException("Native car fuel requires its original message resource producer."))(remaining);
            if (message.WindowId != 1 || message.MessageId != (remaining == 0 ? 43 : 254) || message.FuelRemaining != (remaining == 0 ? null : remaining))
            {
                throw new InvalidDataException("Native car fuel message differs from its consumed inventory quantity.");
            }
            NativeWorldEventUi ui = staged.RequireWorldEventUi().Show(message);
            NativeEconomy next = economy.DeepCopy();
            if (slot >= 0)
            {
                next.Items[slot] = next.Items[slot] with { Count = remaining };
            }
            return staged with { Economy = next, EventUi = ui, FuelDistance112 = 0, FuelMessageMovementCallbacks = 30 };
        }
        if (!economy.Items.Any(item => item.ItemId == 162 && item.Count != 0))
        {
            return staged;
        }
        int increment = groundType == 28 ? rawMagnitude >> 1 : groundType is 27 or 8 ? 2 * rawMagnitude : rawMagnitude;
        return staged with { FuelDistance112 = unchecked(distance + (uint)increment) };
    }

    public NativeWorldSalaryState AdvanceFuelMessage(int rawMagnitude)
    {
        return FuelMessageMovementCallbacks <= 0 ? this with { EventUi = EventUi?.Close(1) } : rawMagnitude != 0 ? this with { FuelMessageMovementCallbacks = FuelMessageMovementCallbacks - 1 } : this;
    }

    public NativeWorldSalaryState WithCarTransferCooldown(WorldState world, int? footCooldown)
    {
        return this with { CarCameraCooldown = world.NativeCarRuntime is null ? null : footCooldown ?? CarCameraCooldown ?? Departure.WorldProcess!.CameraCooldown, EventUi = world.NativeCarRuntime is null ? EventUi?.Close(1) : EventUi };
    }

    public NativeWorldSalaryState AdvanceCarCameraCooldown(bool throttle, bool steering)
    {
        int cooldown = CarCameraCooldown ?? throw new NotSupportedException("Native car camera update requires its retained shared process cooldown.");
        //The camera owner applies pitch/collision changes before these held-byte
        //modifiers. Actual throttle BYTE11 and steering BYTE13 change this DWORD.
        return this with { CarCameraCooldown = unchecked(cooldown - (throttle ? 2 : 0) - (steering ? 10 : 0)) };
    }
}
