using System.Buffers.Binary;
using System.Numerics;
using System.Text.Json.Serialization;

namespace Memoria.FF7.Formats;

[JsonPolymorphic(TypeDiscriminatorPropertyName = "Callback")]
[JsonDerivedType(typeof(Ff7BattleActorUvAnimationCallback), "ActorUvAnimation")]
[JsonDerivedType(typeof(Ff7BattleGunEmitter), "GunEmitter")]
[JsonDerivedType(typeof(Ff7BattleGunMuzzleCallback), "GunMuzzle")]
[JsonDerivedType(typeof(Ff7BattleGunCasingCallback), "GunCasing")]
[JsonDerivedType(typeof(Ff7BattleGunSparkCallback), "GunSpark")]
[JsonDerivedType(typeof(Ff7BattleGunDustCallback), "GunDust")]
[JsonDerivedType(typeof(Ff7BattleFootDustEmitter), "FootDustEmitter")]
[JsonDerivedType(typeof(Ff7BattleFootDustCallback), "FootDust")]
[JsonDerivedType(typeof(Ff7BattleDelayedDustCallback), "DelayedDust")]
[JsonDerivedType(typeof(Ff7BattleHitmarkOwnerCallback), "HitmarkOwner")]
[JsonDerivedType(typeof(Ff7BattleHitmarkSpriteCallback), "HitmarkSprite")]
[JsonDerivedType(typeof(Ff7BattleDelayedSoundCallback), "Sound")]
[JsonDerivedType(typeof(Ff7BattleDelayedScreenPulseCallback), "ScreenPulse")]
[JsonDerivedType(typeof(Ff7BattleScreenFadeCallback), "ScreenFade")]
[JsonDerivedType(typeof(Ff7BattleFinalDissolveWhite), "FinalDissolveWhite")]
[JsonDerivedType(typeof(Ff7BattleDelayedActorHitmarkCallback), "DelayedActorHitmark")]
[JsonDerivedType(typeof(Ff7BattleBossDeathShakeCallback), "BossDeathShake")]
[JsonDerivedType(typeof(Ff7BattleLimitPreparationEntry), "LimitPreparationEntry")]
[JsonDerivedType(typeof(Ff7BattleLimitPreparationEmitter), "LimitPreparationEmitter")]
[JsonDerivedType(typeof(Ff7BattleLimitPreparationMesh), "LimitPreparationMesh")]
[JsonDerivedType(typeof(Ff7BattleSummonSparkEmitter), "SummonSparkEmitter")]
[JsonDerivedType(typeof(Ff7BattleSummonSpark), "SummonSpark")]
[JsonDerivedType(typeof(Ff7BattleWaveSpark), "WaveSpark")]
[JsonDerivedType(typeof(Ff7BattleElectromagFragment), "ElectromagFragment")]
[JsonDerivedType(typeof(Ff7BattleElectromagSpinningFragment), "ElectromagSpinningFragment")]
[JsonDerivedType(typeof(Ff7BattleTailLaserSecondarySprite), "TailLaserSprite")]
[JsonDerivedType(typeof(Ff7BattleTailLaserSecondarySpark), "TailLaserSpark")]
[JsonDerivedType(typeof(Ff7BattleReviveFade), "ReviveFade")]
[JsonDerivedType(typeof(Ff7BattleTimedBillboard), "TimedBillboard")]
[JsonDerivedType(typeof(Ff7BattleTrailEmitter), "TrailEmitter")]
[JsonDerivedType(typeof(Ff7BattleTrailSegment), "TrailSegment")]
public abstract record Ff7BattleSecondaryCallback
{
    public int Age { get; init; }
}

public sealed record Ff7BattleActorUvAnimationCallback(int Actor, string Model, byte Selector, BattleActorUvAnimationState State) : Ff7BattleSecondaryCallback;

public sealed record Ff7BattleGunEmitter(int Actor, int Bone, short Offset, byte Delay, byte Duration) : Ff7BattleSecondaryCallback;
public sealed record Ff7BattleGunMuzzleCallback(int Actor, int Bone, short Offset) : Ff7BattleSecondaryCallback;
public sealed record Ff7BattleGunCasingCallback(Ff7BattleBraverPoint Position, Ff7BattleBraverPoint Velocity, short Yaw, int Bounces = 0) : Ff7BattleSecondaryCallback;
public sealed record Ff7BattleGunSparkCallback(Ff7BattleBraverPoint Position) : Ff7BattleSecondaryCallback;
public sealed record Ff7BattleGunDustCallback(Ff7BattleBraverPoint Position, int MinimumScale, int MaximumScale) : Ff7BattleSecondaryCallback;
public sealed record Ff7BattleFootDustEmitter(int Actor, int FirstBone, int SecondBone, int Scale) : Ff7BattleSecondaryCallback;
public sealed record Ff7BattleFootDustCallback(Ff7BattleBraverPoint Position, int Scale) : Ff7BattleSecondaryCallback;
public sealed record Ff7BattleDelayedDustCallback(int Actor, Ff7BattleBraverPoint Offset, byte Delay, short ScaleX, short ScaleY) : Ff7BattleSecondaryCallback;
public sealed record Ff7BattleHitmarkOwnerCallback(int Target, Ff7BattleHitmarkDefinition Definition, Ff7BattleBraverPoint Anchor, int CollisionRadius, bool Flipped, int Scale = 4096) : Ff7BattleSecondaryCallback;
public sealed record Ff7BattleHitmarkSpriteCallback(int Target, Ff7BattleHitmarkCue Cue, Ff7BattleBraverPoint Anchor, int CollisionRadius, bool Flipped) : Ff7BattleSecondaryCallback
{
    public Ff7BattleHitmarkCue Cue { get; } = Cue ?? throw new InvalidDataException("A hitmark sprite requires its source cue.");

    [JsonIgnore]
    public Ff7BattleHitmarkDefinition Sprite { get; } = new(-1, [Cue.Frame == 0 ? Cue : Cue with { Frame = 0 }]);
}
public sealed record Ff7BattleDelayedSoundCallback(ushort Sound, int Delay) : Ff7BattleSecondaryCallback;
public sealed record Ff7BattleDelayedScreenPulseCallback(byte Remaining) : Ff7BattleSecondaryCallback;
public sealed record Ff7BattleDelayedActorHitmarkCallback(int Actor, Ff7BattleHitmarkDefinition Definition, int Delay) : Ff7BattleSecondaryCallback;

public sealed record Ff7BattleGunMuzzle(Ff7BattleBraverPoint Origin, Ff7BattleBraverPoint XAxis, Ff7BattleBraverPoint YAxis, Ff7BattleBraverPoint ZAxis);
public sealed record Ff7BattleGunCasing(Ff7BattleBraverPoint Position, short Yaw);
public sealed record Ff7BattleGunSpark(Ff7BattleBraverPoint Position, short Yaw);
public sealed record Ff7BattleGunDust(Ff7BattleBraverPoint Position, int Frame, int MinimumScale, int MaximumScale, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? DepthOffset = null);
public enum Ff7BattleSecondaryDrawKind
{
    Muzzle,
    Casing,
    Spark,
    Dust,
    Hitmark,
    ScreenPulse,
    LimitPreparation,
    WaveSpark,
    TailLaser,
    Electromag,
    Trail,
    SummonSpark,
    Revive,
    Billboard
}
public sealed record Ff7BattleSecondaryDraw(Ff7BattleSecondaryDrawKind Kind, int Index);

public sealed record Ff7BattleSecondaryState
{
    private static readonly IReadOnlyList<Ff7BattleSecondaryCallback?> EmptySlots = Array.AsReadOnly(new Ff7BattleSecondaryCallback?[Ff7BattleSecondaryEffects.Capacity]);
    public IReadOnlyList<Ff7BattleSecondaryCallback?> Slots { get; init; } = EmptySlots;
    public IReadOnlyList<Ff7BattleGunMuzzle> Muzzles { get; init; } = [];
    public IReadOnlyList<Ff7BattleGunCasing> Casings { get; init; } = [];
    public IReadOnlyList<Ff7BattleGunSpark> Sparks { get; init; } = [];
    public IReadOnlyList<Ff7BattleGunDust> Dust { get; init; } = [];
    public IReadOnlyList<Ff7BattleHitmarkState> Hitmarks { get; init; } = [];
    public IReadOnlyList<ushort> SoundIds { get; init; } = [];
    public IReadOnlyList<Ff7BattleActorModelWrite> ActorWrites { get; init; } = [];
    public IReadOnlyList<Ff7BattleActorScreenPulse> ScreenPulses { get; init; } = [];
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public byte? ScreenFadeOpacity { get; init; }
    public IReadOnlyList<Ff7BattleLimitPreparationDraw> LimitPreparations { get; init; } = [];
    public IReadOnlyList<Ff7BattleSummonSpark> SummonSparks { get; init; } = [];
    public IReadOnlyList<Ff7BattleWaveSparkDraw> WaveSparks { get; init; } = [];
    public IReadOnlyList<Ff7BattleTailLaserSprite> TailLaserDraws { get; init; } = [];
    public IReadOnlyList<Ff7BattleElectromagSpriteDraw> ElectromagSprites { get; init; } = [];
    public IReadOnlyList<Ff7BattleTrailDraw> Trails { get; init; } = [];
    public IReadOnlyList<Ff7BattlePrimaryReviveModelDraw> ReviveModels { get; init; } = [];
    public IReadOnlyList<Ff7BattleTimedBillboard> Billboards { get; init; } = [];
    public IReadOnlyList<Ff7BattleSecondaryDraw> DrawOrder { get; init; } = [];
    [JsonIgnore]
    public bool HasCallbacks
    {
        get
        {
            for (int i = 0; i < Slots.Count; i++)
            {
                if (Slots[i] is not null)
                {
                    return true;
                }
            }
            return false;
        }
    }

    public bool IsIdle => Slots.Count == Ff7BattleSecondaryEffects.Capacity && DrawOrder.Count == 0 && SoundIds.Count == 0 && ActorWrites.Count == 0 && !HasCallbacks;
}

// Both effect pools publish a new buffer per pass. Empty output channels own no list.
internal struct Ff7BattleOutputBuffer<T>
{
    private List<T>? items;
    public readonly int Count => items?.Count ?? 0;
    public readonly IReadOnlyList<T> Values => items is null ? [] : items;

    public void Add(T value)
    {
        (items ??= []).Add(value);
    }

    public readonly IReadOnlyList<T> Finish(IReadOnlyList<T> previous, bool preserve)
    {
        if (!preserve || previous.Count == 0)
        {
            return Values;
        }
        return items is null ? previous : [.. previous, .. items];
    }
}

public static partial class Ff7BattleSecondaryEffects
{
    public static Ff7BattleSecondaryState ScheduleDust(Ff7BattleSecondaryState state, int actor, ReadOnlySpan<byte> operands)
    {
        ValidateActor(actor);
        if (operands.Length != 11)
        {
            throw new InvalidDataException("FFVII delayed dust requires an offset, a delay and two scales.");
        }
        Ff7BattleBraverPoint offset = new(BinaryPrimitives.ReadInt16LittleEndian(operands), BinaryPrimitives.ReadInt16LittleEndian(operands[2..]), BinaryPrimitives.ReadInt16LittleEndian(operands[4..]));
        return ScheduleCallback(state, new Ff7BattleDelayedDustCallback(actor, offset, operands[6], BinaryPrimitives.ReadInt16LittleEndian(operands[7..]), BinaryPrimitives.ReadInt16LittleEndian(operands[9..])));
    }

    public static Ff7BattleSecondaryState ScheduleCallbacks(Ff7BattleSecondaryState state, IReadOnlyList<Ff7BattleSecondaryCallback> callbacks)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(callbacks);
        if (callbacks.Count == 0)
        {
            return state;
        }
        Ff7BattleSecondaryCallback?[] slots = CopySlots(state);
        int cursor = 0;
        for (int index = 0; index < callbacks.Count; index++)
        {
            Ff7BattleSecondaryCallback callback = callbacks[index] ?? throw new InvalidDataException("A secondary callback is missing.");
            cursor = Insert(slots, cursor, callback) + 1;
        }
        return state with { Slots = slots };
    }

    public static Ff7BattleSecondaryState ScheduleCallback(Ff7BattleSecondaryState state, Ff7BattleSecondaryCallback callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        return Schedule(state, callback);
    }
    public const int Capacity = 60;

    public static Ff7BattleSecondaryState ScheduleGun(Ff7BattleSecondaryState state, int actor, int resolvedBone, short offset, byte delay, byte duration)
    {
        ValidateActor(actor);
        ArgumentOutOfRangeException.ThrowIfLessThan(resolvedBone, -1);
        return Schedule(state, new Ff7BattleGunEmitter(actor, resolvedBone, offset, delay, duration));
    }

    public static Ff7BattleSecondaryState ScheduleSound(Ff7BattleSecondaryState state, ushort sound, int delay)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(delay);
        return Schedule(state, new Ff7BattleDelayedSoundCallback(sound, delay));
    }

    public static Ff7BattleSecondaryState ScheduleActorHitmark(Ff7BattleSecondaryState state, int actor, Ff7BattleHitmarkDefinition definition, int delay)
    {
        ValidateActor(actor);
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentOutOfRangeException.ThrowIfNegative(delay);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(delay, 255);
        return Schedule(state, new Ff7BattleDelayedActorHitmarkCallback(actor, definition, delay));
    }

    public static Ff7BattleSecondaryState ScheduleHitmark(Ff7BattleSecondaryState state, int target, Ff7BattleHitmarkDefinition definition, Vector3 frozenAnchor, int collisionRadius, bool flipped = false, int scale = 4096)
    {
        ValidateActor(target);
        ArgumentNullException.ThrowIfNull(definition);
        if (scale is <= 0 or > short.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(scale));
        }
        return Schedule(state, new Ff7BattleHitmarkOwnerCallback(target, definition, Ff7BattleBraverPoint.At(frozenAnchor), collisionRadius, flipped, scale));
    }

    public static Ff7BattleSecondaryState ImportHitmark(Ff7BattleSecondaryState state, Ff7BattleHitmarkState previous)
    {
        ArgumentNullException.ThrowIfNull(previous);
        if (previous.Anchor is not { } anchor)
        {
            throw new InvalidDataException("FFVII hitmark continuation requires its recorded frozen anchor.");
        }
        if (previous.Definition.Cues.Any(cue => cue.Frame > previous.Frame))
        {
            state = Schedule(state, new Ff7BattleHitmarkOwnerCallback(previous.Target, previous.Definition, anchor, previous.CollisionRadius, previous.Flipped) { Age = previous.Frame + 1 });
        }
        foreach (Ff7BattleHitmarkCue cue in previous.Definition.Cues)
        {
            int age = previous.Frame - cue.Frame;
            if (age >= 0 && age + 1 < cue.FrameCount)
            {
                state = Schedule(state, new Ff7BattleHitmarkSpriteCallback(previous.Target, cue, anchor, previous.CollisionRadius, previous.Flipped) { Age = age + 1 });
            }
        }
        return state with { Hitmarks = [.. state.Hitmarks, previous], DrawOrder = [.. state.DrawOrder, new(Ff7BattleSecondaryDrawKind.Hitmark, state.Hitmarks.Count)] };
    }

    public static Ff7BattleSecondaryState Advance(Ff7BattleSecondaryState state, Func<int, int, Vector3, Vector3> actorPoint, Func<int, BattleRotationWords> actorRotation, Func<int> nextCrt, Func<int, (Vector3 Position, int CollisionRadius)>? actorHitmark = null, Func<Ff7BattleActorUvAnimationCallback, (byte Generation, ReadOnlyMemory<byte> Allocation, int Offset)>? actorUv = null, Func<int, Vector3>? actorTranslation = null)
    {
        ArgumentNullException.ThrowIfNull(actorPoint);
        ArgumentNullException.ThrowIfNull(actorRotation);
        ArgumentNullException.ThrowIfNull(nextCrt);
        ArgumentNullException.ThrowIfNull(state);
        return state.IsIdle ? state : AdvanceCallbacks(state, actorPoint, actorRotation, nextCrt, actorHitmark, actorUv, actorTranslation);
    }

    private static Ff7BattleSecondaryState AdvanceCallbacks(Ff7BattleSecondaryState state, Func<int, int, Vector3, Vector3> actorPoint, Func<int, BattleRotationWords> actorRotation, Func<int> nextCrt, Func<int, (Vector3 Position, int CollisionRadius)>? actorHitmark, Func<Ff7BattleActorUvAnimationCallback, (byte Generation, ReadOnlyMemory<byte> Allocation, int Offset)>? actorUv, Func<int, Vector3>? actorTranslation)
    {
        Ff7BattleSecondaryCallback?[] slots = CopySlots(state);
        Ff7BattleOutputBuffer<Ff7BattleGunMuzzle> muzzles = default;
        Ff7BattleOutputBuffer<Ff7BattleGunCasing> casings = default;
        Ff7BattleOutputBuffer<Ff7BattleGunSpark> sparks = default;
        Ff7BattleOutputBuffer<Ff7BattleGunDust> dust = default;
        Ff7BattleOutputBuffer<Ff7BattleHitmarkState> hitmarks = default;
        Ff7BattleOutputBuffer<ushort> sounds = default;
        Ff7BattleOutputBuffer<Ff7BattleSecondaryDraw> drawOrder = default;
        Ff7BattleOutputBuffer<Ff7BattleActorModelWrite> actorWrites = default;
        Ff7BattleOutputBuffer<Ff7BattleActorScreenPulse> screenPulses = default;
        byte? screenFadeOpacity = state.ScreenFadeOpacity;
        Ff7BattleOutputBuffer<Ff7BattleLimitPreparationDraw> limitPreparations = default;
        Ff7BattleOutputBuffer<Ff7BattleWaveSparkDraw> waveSparks = default;
        Ff7BattleOutputBuffer<Ff7BattleTailLaserSprite> tailLaserDraws = default;
        Ff7BattleOutputBuffer<Ff7BattleElectromagSpriteDraw> electromagSprites = default;
        Ff7BattleOutputBuffer<Ff7BattleTrailDraw> trails = default;
        Ff7BattleOutputBuffer<Ff7BattlePrimaryReviveModelDraw> reviveModels = default;
        Ff7BattleOutputBuffer<Ff7BattleTimedBillboard> billboards = default;
        Ff7BattleOutputBuffer<Ff7BattleSummonSpark> summonSparks = default;
        for (int cursor = 0; cursor < Capacity; cursor++)
        {
            if (slots[cursor] is null)
            {
                continue;
            }
            switch (slots[cursor])
            {
                case Ff7BattleActorUvAnimationCallback uv:
                    var uvSource = actorUv?.Invoke(uv) ?? throw new NotSupportedException("FFVII actor UV animation requires its original allocation and current actor generation.");
                    BattleActorUvAnimationUpdate uvUpdate = BattleActorUvAnimation.Advance(uv.State, uvSource.Generation, uvSource.Allocation, uvSource.Offset);
                    slots[cursor] = uvUpdate.State is { } uvState ? uv with { State = uvState } : null;
                    if (uvUpdate.PackedUv is ushort packedUv)
                    {
                        actorWrites.Add(new(uv.Actor, NativeUvOffset: packedUv));
                    }
                    break;
                case Ff7BattleDelayedScreenPulseCallback pulse:
                    if (pulse.Remaining == 0)
                    {
                        EmitWhitePulse();
                        slots[cursor] = null;
                    }
                    else
                    {
                        slots[cursor] = pulse with { Remaining = (byte)(pulse.Remaining - 1) };
                    }
                    break;
                case Ff7BattleScreenFadeCallback fade:
                    byte opacity = fade.Age switch
                    {
                        0 => 0,
                        Ff7BattleScreenFadeCallback.RampEndAge => byte.MaxValue,
                        _ => screenFadeOpacity ?? throw new InvalidDataException("FFVII screen fade lost its shared opacity.")
                    };
                    EmitScreenPulse(new(0, 0, 0) { Opacity = opacity });
                    screenFadeOpacity = fade.Age < Ff7BattleScreenFadeCallback.RampEndAge ? unchecked((byte)(opacity + 16)) : opacity;
                    if (fade.Age < Ff7BattleScreenFadeCallback.HoldAge)
                    {
                        slots[cursor] = fade with { Age = fade.Age + 1 };
                    }
                    break;
                case Ff7BattleFinalDissolveWhite white:
                    int level = white.Age == 60 ? 255 : (white.Age * 4096 / 60 * 255) >> 12;
                    EmitScreenPulse(new((byte)level, (byte)level, (byte)level));
                    if (white.Age < 60)
                    {
                        slots[cursor] = white with { Age = white.Age + 1 };
                    }
                    break;
                case Ff7BattleBossDeathShakeCallback shake:
                    Ff7BattleBossDeathShakeUpdate shakeUpdate = Ff7BattleActorDeath.AdvanceShake(shake.State);
                    slots[cursor] = shakeUpdate.State is { } shakeState ? shake with { State = shakeState, Age = shake.Age + 1 } : null;
                    if (shakeUpdate.Write is { } actorWrite)
                    {
                        actorWrites.Add(actorWrite);
                    }
                    if (shakeUpdate.Flash)
                    {
                        EmitWhitePulse();
                    }
                    break;
                case Ff7BattleElectromagFragment:
                case Ff7BattleElectromagSpinningFragment:
                    Ff7BattleElectromagSecondaryStep electromag = Ff7BattleElectromagEffect.AdvanceSecondary(slots[cursor]!);
                    slots[cursor] = electromag.Callback;
                    foreach (Ff7BattleElectromagSpriteDraw draw in electromag.Draws)
                    {
                        drawOrder.Add(new(Ff7BattleSecondaryDrawKind.Electromag, electromagSprites.Count));
                        electromagSprites.Add(draw with { Slot = cursor });
                    }
                    break;
                case Ff7BattleReviveFade fade:
                    slots[cursor] = ExecuteReviveFade(fade, out Ff7BattlePrimaryReviveModelDraw? reviveModel);
                    if (reviveModel is not null)
                    {
                        drawOrder.Add(new(Ff7BattleSecondaryDrawKind.Revive, reviveModels.Count));
                        reviveModels.Add(reviveModel);
                    }
                    break;
                case Ff7BattleTailLaserSecondary tailLaser:
                    slots[cursor] = ExecuteTailLaser(tailLaser, EmitTailLaser);
                    break;
                case Ff7BattleTimedBillboard billboard:
                    if (!billboard.IsValid)
                    {
                        throw new InvalidDataException("Invalid FFVII secondary billboard sequence.");
                    }
                    if (billboard.Visible)
                    {
                        drawOrder.Add(new(Ff7BattleSecondaryDrawKind.Billboard, billboards.Count));
                        billboards.Add(billboard);
                    }
                    slots[cursor] = billboard.Advance();
                    break;
                case Ff7BattleWaveSpark waveSpark:
                    slots[cursor] = ExecuteWaveSpark(waveSpark, EmitWaveSpark);
                    break;
                case Ff7BattleLimitPreparationEntry preparationEntry:
                    sounds.Add(CastingSound(preparationEntry.Kind));
                    Ff7BattleBraverPoint source = Ff7BattleBraverPoint.At(actorPoint(preparationEntry.Actor, preparationEntry.Bone, Vector3.Zero));
                    Allocate(new Ff7BattleLimitPreparationEmitter(source, preparationEntry.Kind));
                    if (preparationEntry.Kind == Ff7BattleCastingKind.Summon)
                    {
                        Allocate(new Ff7BattleSummonSparkEmitter(source));
                    }
                    slots[cursor] = null;
                    break;
                case Ff7BattleLimitPreparationEmitter preparationEmitter:
                    if ((preparationEmitter.Age & 3) == 0)
                    {
                        Allocate(new Ff7BattleLimitPreparationMesh(preparationEmitter.Position, preparationEmitter.Kind));
                    }
                    slots[cursor] = preparationEmitter.Age == 12 ? null : preparationEmitter with { Age = preparationEmitter.Age + 1 };
                    break;
                case Ff7BattleLimitPreparationMesh preparationMesh:
                    drawOrder.Add(new(Ff7BattleSecondaryDrawKind.LimitPreparation, limitPreparations.Count));
                    limitPreparations.Add(new(preparationMesh.Position, preparationMesh.Age, preparationMesh.Kind));
                    slots[cursor] = preparationMesh.Age == 15 ? null : preparationMesh with { Age = preparationMesh.Age + 1 };
                    break;
                case Ff7BattleSummonSparkEmitter sparkEmitter:
                    Allocate(CreateSummonSpark(sparkEmitter, nextCrt()));
                    slots[cursor] = sparkEmitter.Age == 22 ? null : sparkEmitter with { Age = sparkEmitter.Age + 1 };
                    break;
                case Ff7BattleSummonSpark summonSpark:
                    drawOrder.Add(new(Ff7BattleSecondaryDrawKind.SummonSpark, summonSparks.Count));
                    summonSparks.Add(summonSpark);
                    slots[cursor] = summonSpark.Age == 7 ? null : summonSpark with { Age = summonSpark.Age + 1 };
                    break;
                case Ff7BattleTrailEmitter trail:
                    slots[cursor] = AdvanceTrail(slots, cursor, trail, actorPoint);
                    break;
                case Ff7BattleTrailSegment segment:
                    if (segment.Next is int next)
                    {
                        Ff7BattleTrailSegment endpoint = slots[next] as Ff7BattleTrailSegment ?? throw new InvalidDataException("A battle trail lost its next segment.");
                        drawOrder.Add(new(Ff7BattleSecondaryDrawKind.Trail, trails.Count));
                        trails.Add(new(segment.Edge, segment.Color, endpoint.Edge, endpoint.Color));
                    }
                    slots[cursor] = FadeTrail(segment);
                    break;
                case Ff7BattleGunEmitter emitter:
                    int age = emitter.Age - emitter.Delay;
                    if (age >= (emitter.Duration & 127))
                    {
                        slots[cursor] = null;
                        break;
                    }
                    slots[cursor] = emitter with { Age = emitter.Age + 1 };
                    if (age < 0)
                    {
                        break;
                    }
                    TryInsert(slots, cursor, new Ff7BattleGunMuzzleCallback(emitter.Actor, emitter.Bone, emitter.Offset));
                    if ((emitter.Duration & 128) == 0)
                    {
                        Ff7BattleBraverPoint origin = Ff7BattleBraverPoint.At(actorPoint(emitter.Actor, emitter.Bone, Vector3.Zero));
                        Vector3 velocity = new(-60 - (nextCrt() & 15), (nextCrt() & 31) - 150, (nextCrt() & 15) + 20);
                        BattleRotationWords rotation = actorRotation(emitter.Actor);
                        Ff7BattleBraverPoint rotated = Ff7BattleBraverPoint.At(Vector3.Transform(velocity, BattleRigidPose.Rotation(rotation)));
                        TryInsert(slots, cursor, new Ff7BattleGunCasingCallback(origin, rotated, rotation.Y));
                        TryInsert(slots, cursor, new Ff7BattleGunDustCallback(origin, 1024, 2048));
                    }
                    break;
                case Ff7BattleGunMuzzleCallback muzzle:
                    if (muzzle.Age != 0)
                    {
                        slots[cursor] = null;
                        break;
                    }
                    Vector3 muzzleOrigin = actorPoint(muzzle.Actor, muzzle.Bone, new(0, 0, -muzzle.Offset));
                    drawOrder.Add(new(Ff7BattleSecondaryDrawKind.Muzzle, muzzles.Count));
                    muzzles.Add(new(Ff7BattleBraverPoint.At(muzzleOrigin), Axis(new(4096, 0, 0)), Axis(new(0, 4096, 0)), Axis(new(0, 0, 4096))));
                    TryInsert(slots, cursor, new Ff7BattleGunSparkCallback(new((short)muzzleOrigin.X, 0, (short)muzzleOrigin.Z)));
                    slots[cursor] = muzzle with { Age = 1 };
                    break;

                    Ff7BattleBraverPoint Axis(Vector3 axis) => Ff7BattleBraverPoint.At(actorPoint(muzzle.Actor, muzzle.Bone, axis + new Vector3(0, 0, -muzzle.Offset)) - muzzleOrigin);
                case Ff7BattleGunCasingCallback casing:
                    drawOrder.Add(new(Ff7BattleSecondaryDrawKind.Casing, casings.Count));
                    casings.Add(new(casing.Position, casing.Yaw));
                    Ff7BattleBraverPoint position = Add(casing.Position, casing.Velocity);
                    Ff7BattleBraverPoint movement = casing.Velocity with { Y = (short)(casing.Velocity.Y + 30) };
                    int bounces = casing.Bounces;
                    if (position.Y >= 0)
                    {
                        short bounceY = (short)((-movement.Y >> 2) - (nextCrt() & 31));
                        short bounceX = (short)((movement.X >> 2) + (nextCrt() & 31) - 16);
                        short bounceZ = (short)((movement.Z >> 2) + (nextCrt() & 31) - 16);
                        movement = new(bounceX, bounceY, bounceZ);
                        position = position with { Y = (short)(-position.Y >> 2) };
                        bounces++;
                        TryInsert(slots, cursor, new Ff7BattleGunDustCallback(position, 512, 1024));
                    }
                    slots[cursor] = bounces >= 2 ? null : casing with { Age = casing.Age + 1, Position = position, Velocity = movement, Bounces = bounces };
                    break;
                case Ff7BattleGunSparkCallback spark:
                    drawOrder.Add(new(Ff7BattleSecondaryDrawKind.Spark, sparks.Count));
                    sparks.Add(new(spark.Position, (short)(nextCrt() & 1023)));
                    slots[cursor] = null;
                    break;
                case Ff7BattleDelayedDustCallback sourceDust:
                    if (sourceDust.Age < sourceDust.Delay)
                    {
                        slots[cursor] = sourceDust with { Age = sourceDust.Age + 1 };
                        break;
                    }
                    Ff7BattleSearchScopeBasis dustBasis = Ff7BattleEffectMatrix.RotateYxz(actorRotation(sourceDust.Actor));
                    Vector3 dustRoot = actorTranslation?.Invoke(sourceDust.Actor) ?? throw new InvalidOperationException("FFVII delayed dust requires the source actor translation.");
                    Ff7BattleBraverPoint dustPosition = Ff7BattleEffectMatrix.Add(Ff7BattleBraverPoint.At(dustRoot), Ff7BattleEffectMatrix.Transform(sourceDust.Offset, dustBasis));
                    Allocate(new Ff7BattleGunDustCallback(dustPosition, sourceDust.ScaleX, sourceDust.ScaleY));
                    slots[cursor] = null;
                    break;
                case Ff7BattleFootDustEmitter feet:
                    int foot = (feet.Age & 1) == 0 ? feet.FirstBone : feet.SecondBone;
                    if (foot != byte.MaxValue)
                    {
                        var footprint = Ff7BattleBraverPoint.At(actorPoint(feet.Actor, foot, Vector3.Zero)) with { Y = 0 };
                        Allocate(new Ff7BattleFootDustCallback(footprint, feet.Scale));
                    }
                    slots[cursor] = feet.Age == 3 ? null : feet with { Age = feet.Age + 1 };
                    break;
                case Ff7BattleFootDustCallback plume:
                    int plumeScale = (short)(plume.Scale + (plume.Scale * plume.Age >> 3));
                    drawOrder.Add(new(Ff7BattleSecondaryDrawKind.Dust, dust.Count));
                    dust.Add(new(plume.Position, plume.Age, plumeScale, plumeScale, -(plume.Scale >> 4)));
                    slots[cursor] = plume.Age == 7 ? null : plume with { Age = plume.Age + 1 };
                    break;
                case Ff7BattleGunDustCallback particle:
                    drawOrder.Add(new(Ff7BattleSecondaryDrawKind.Dust, dust.Count));
                    dust.Add(new(particle.Position, particle.Age, particle.MinimumScale, particle.MaximumScale));
                    slots[cursor] = particle.Age >= 7 ? null : particle with { Age = particle.Age + 1 };
                    break;
                case Ff7BattleDelayedActorHitmarkCallback delayed:
                    if (delayed.Age >= delayed.Delay)
                    {
                        var anchor = (actorHitmark ?? throw new NotSupportedException("A delayed actor hitmark requires its current native joint and collision-radius owner."))(delayed.Actor);
                        Allocate(new Ff7BattleHitmarkOwnerCallback(delayed.Actor, delayed.Definition, Ff7BattleBraverPoint.At(anchor.Position), anchor.CollisionRadius, false));
                        slots[cursor] = null;
                    }
                    else
                    {
                        slots[cursor] = delayed with { Age = delayed.Age + 1 };
                    }
                    break;
                case Ff7BattleHitmarkOwnerCallback owner:
                    bool pending = false;
                    IReadOnlyList<Ff7BattleHitmarkCue> cues = owner.Definition.Cues;
                    for (int i = 0; i < cues.Count; i++)
                    {
                        Ff7BattleHitmarkCue cue = cues[i];
                        pending |= cue.Frame > owner.Age;
                        if (cue.Frame == owner.Age)
                        {
                            Allocate(new Ff7BattleHitmarkSpriteCallback(owner.Target, cue.Scaled(owner.Scale, owner.Flipped), owner.Anchor, owner.CollisionRadius, owner.Flipped));
                        }
                    }
                    slots[cursor] = pending ? owner with { Age = owner.Age + 1 } : null;
                    break;
                case Ff7BattleHitmarkSpriteCallback sprite:
                    drawOrder.Add(new(Ff7BattleSecondaryDrawKind.Hitmark, hitmarks.Count));
                    hitmarks.Add(new(sprite.Target, sprite.Sprite, sprite.Age, sprite.Anchor, sprite.CollisionRadius, sprite.Flipped));
                    slots[cursor] = sprite.Age + 1 >= sprite.Cue.FrameCount ? null : sprite with { Age = sprite.Age + 1 };
                    break;
                case Ff7BattleDelayedSoundCallback sound:
                    if (sound.Age >= sound.Delay)
                    {
                        sounds.Add(sound.Sound);
                        slots[cursor] = null;
                    }
                    else
                    {
                        slots[cursor] = sound with { Age = sound.Age + 1 };
                    }
                    break;
                default:
                    throw new NotSupportedException("FFVII secondary callback has no admitted executor.");
            }

            void EmitTailLaser(Ff7BattleTailLaserSprite draw)
            {
                drawOrder.Add(new(Ff7BattleSecondaryDrawKind.TailLaser, tailLaserDraws.Count));
                tailLaserDraws.Add(draw);
            }

            void EmitWaveSpark(Ff7BattleWaveSparkDraw draw)
            {
                drawOrder.Add(new(Ff7BattleSecondaryDrawKind.WaveSpark, waveSparks.Count));
                waveSparks.Add(draw);
            }

            void Allocate(Ff7BattleSecondaryCallback callback) => Insert(slots, cursor, callback);
        }
        return state with { Slots = slots, Muzzles = muzzles.Values, Casings = casings.Values, Sparks = sparks.Values, Dust = dust.Values, Hitmarks = hitmarks.Values, SoundIds = sounds.Values, ActorWrites = actorWrites.Values, ScreenPulses = screenPulses.Values, ScreenFadeOpacity = screenFadeOpacity, LimitPreparations = limitPreparations.Values, WaveSparks = waveSparks.Values, TailLaserDraws = tailLaserDraws.Values, ElectromagSprites = electromagSprites.Values, Trails = trails.Values, SummonSparks = summonSparks.Values, ReviveModels = reviveModels.Values, Billboards = billboards.Values, DrawOrder = drawOrder.Values };

        void EmitWhitePulse() => EmitScreenPulse(new(250, 250, 250));

        void EmitScreenPulse(Ff7BattleActorScreenPulse pulse)
        {
            drawOrder.Add(new(Ff7BattleSecondaryDrawKind.ScreenPulse, screenPulses.Count));
            screenPulses.Add(pulse);
        }
    }

    private static Ff7BattleBraverPoint Add(Ff7BattleBraverPoint a, Ff7BattleBraverPoint b) => new((short)(a.X + b.X), (short)(a.Y + b.Y), (short)(a.Z + b.Z));

    private static Ff7BattleSecondaryState Schedule(Ff7BattleSecondaryState state, Ff7BattleSecondaryCallback callback)
    {
        Ff7BattleSecondaryCallback?[] slots = CopySlots(state);
        Insert(slots, 0, callback);
        return state with { Slots = slots };
    }

    private static Ff7BattleSecondaryCallback?[] CopySlots(Ff7BattleSecondaryState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Slots.Count != Capacity)
        {
            throw new InvalidDataException("FFVII secondary callback continuation requires exactly 60 native slots.");
        }
        return state.Slots.ToArray();
    }

    private static int Insert(Ff7BattleSecondaryCallback?[] slots, int cursor, Ff7BattleSecondaryCallback callback)
    {
        int index = TryInsert(slots, cursor, callback);
        if (index < 0)
        {
            throw new InvalidOperationException("FFVII secondary callback pool exhausted its remaining native slots.");
        }
        return index;
    }

    // Detached gun particles accept the native -1 result. The producer still consumes
    // its random samples, and a full tail never overwrites an earlier live callback.
    private static int TryInsert(Ff7BattleSecondaryCallback?[] slots, int cursor, Ff7BattleSecondaryCallback callback)
    {
        for (int index = cursor; index < Capacity; index++)
        {
            if (slots[index] is null)
            {
                slots[index] = callback;
                return index;
            }
        }
        return -1;
    }

    private static void ValidateActor(int actor)
    {
        if (actor is < 0 or > 9 or 3)
        {
            throw new ArgumentOutOfRangeException(nameof(actor));
        }
    }
}
