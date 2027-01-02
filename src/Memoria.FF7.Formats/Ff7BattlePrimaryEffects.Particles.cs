using System.Numerics;

namespace Memoria.FF7.Formats;

public enum Ff7BattlePrimaryFamily
{
    Cure,
    Bolt,
    Destroyed,
    Fire,
    Ice,
    SmokeShot,
    Smog,
    Rocket,
    Wave,
    EnergyBall,
    BeamGun,
    BigBomber,
    LaserCannon,
    FlameThrower,
    BigGuard,
    Toad,
    Mini,
    Fire2,
    Ice2,
    Bolt2,
    Barrier,
    MBarrier,
    Reflect,
    Wall,
    Stop,
    Sleepel,
    Silence,
    Berserk,
    DeBarrier,
    DeSpell,
    Esuna,
    Resist,
    Remedy,
    Tranquilizer,
    Demi,
    WhiteWind,
    Quake,
    HpDrain,
    MpDrain,
    Needles,
    Greens,
    EchoScreen,
    Bio,
    Bio2,
    Bio3,
    Bio3Area,
    Break,
    Level5Death,
    Demi2,
    Demi3,
    MagicHammer,
    Level4Suicide,
    Comet,
    Tornado,
    Napalm,
    Fireball,
    LightShell,
    FlyingSickle,
    SelfDestruct,
    ColdBreath,
    PoisonBreath,
    Fascination,
    Thunder,
    EyeFlash,
    RedEyeFlash,
    BlueEyeFlash,
    GrandSpark,
    Pollen,
    BoltBall,
    Sandgun,
    SmokeBullet,
    Ultrasound,
    PetrifiedFrog,
    Harrier,
    WaterWave,
    StoneStare,
    BadMouth,
    Geyser,
    RockToss,
    WaterGun,
    WLaser,
    Aero3,
    Waterball,
    ColdSnap,
    Vacuum,
    TriangleAttack,
    BombBlast,
    ShieldThrow,
    IcicleDrop,
    Shot,
    FallingRocks,
    CrawlerBreath,
    Oil,
    Search,
    Shower,
    MagicExtinguish,
    ConfuMissile,
    Peacock,
    Blaster,
    AtomicRay,
    BoostJump,
    CidDragon
}

public sealed record Ff7BattlePrimaryTargetGroup(Ff7BattlePrimaryFamily Family, ushort Targets, int Step, Ff7BattleCureKind CureKind = Ff7BattleCureKind.Cure, int NextTarget = 0, int Source = 0, byte Variant = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryCureController(int Target, Ff7BattleCureKind Kind, int PreviousBone = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryCureParticle(Ff7BattleCureKind Kind, Ff7BattleCureParticle Particle) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryBoltController(int Target, Ff7BattleBoltStrike Strike) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryBoltSpark(Ff7BattleBoltSpark Spark) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryDestroyedController(int Target) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryDestroyedSprite(Ff7BattleDestroyedSprite Sprite) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryCureDraw(Ff7BattleCureKind Kind, Ff7BattleCureParticle Particle) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryBoltStrikeDraw(Ff7BattleBoltStrike Strike, int Frame) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryBoltSparkDraw(Ff7BattleBoltSpark Spark) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryDestroyedSpriteDraw(Ff7BattleDestroyedSprite Sprite, int Frame) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryDestroyedPulseDraw(byte Blue) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleCure(Ff7BattlePrimaryState state, ushort targets, Ff7BattleCureKind kind = Ff7BattleCureKind.Cure, int owner = 0)
    {
        ValidateTargets(targets);
        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind));
        }
        int step = Ff7BattleCureEffect.TargetInterval(kind, BitOperations.PopCount(targets));
        return ScheduleGroup(state, new(Ff7BattlePrimaryFamily.Cure, targets, step, kind) { Owner = owner });
    }

    public static Ff7BattlePrimaryState ScheduleBolt(Ff7BattlePrimaryState state, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        return ScheduleGroup(state, new(Ff7BattlePrimaryFamily.Bolt, targets, 2) { Owner = owner });
    }

    public static Ff7BattlePrimaryState ScheduleDestroyed(Ff7BattlePrimaryState state, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        return ScheduleGroup(state, new(Ff7BattlePrimaryFamily.Destroyed, targets, 4) { Owner = owner });
    }

    private static Ff7BattlePrimaryState ScheduleGroup(Ff7BattlePrimaryState state, Ff7BattlePrimaryTargetGroup group)
    {
        PrimaryPass pass = new(state, null);
        pass.Allocate(group);
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static Ff7BattlePrimaryCallback? ExecuteParticles(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        Ff7BattlePrimaryContext context = pass.Context ?? throw new InvalidOperationException("FFVII primary particles require their original actor and random owners.");
        switch (callback)
        {
            case Ff7BattlePrimaryTargetGroup group:
                if ((group.Targets & ~0x03F7) != 0 || (uint)group.NextTarget >= 10 || (group.Targets >> group.NextTarget) == 0 || group.Step < 0 || (uint)group.Age >= Math.Max(1, group.Step))
                {
                    throw new InvalidDataException("FFVII primary target group has an invalid mask, cursor or dispatch interval.");
                }
                if (group.Age != 0)
                {
                    return group with { Age = group.Age + 1 >= group.Step ? 0 : group.Age + 1 };
                }
                uint pending = (uint)group.Targets & (uint.MaxValue << group.NextTarget);
                while (true)
                {
                    int next = BitOperations.TrailingZeroCount(pending);
                    switch (group.Family)
                    {
                        case Ff7BattlePrimaryFamily.Cure:
                            pass.Allocate(new Ff7BattlePrimaryCureController(next, group.CureKind) { Owner = group.Owner });
                            break;
                        case Ff7BattlePrimaryFamily.Bolt:
                            Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Bolt requires original target joint selectors.");
                            Ff7BattleBraverPoint point = Ff7BattleBraverPoint.At(joint(next, 0));
                            pass.Allocate(new Ff7BattlePrimaryBoltController(next, new(point.X, point.Y, point.Z, context.CollisionRadius(next), pass.Tick)) { Owner = group.Owner });
                            break;
                        case Ff7BattlePrimaryFamily.Destroyed:
                            pass.Allocate(new Ff7BattlePrimaryDestroyedController(next) { Owner = group.Owner });
                            break;
                        case Ff7BattlePrimaryFamily.Fire:
                            pass.Allocate(new Ff7BattlePrimaryFireController(next, context.CollisionRadius(next)) { Owner = group.Owner });
                            break;
                        case Ff7BattlePrimaryFamily.EnergyBall:
                            InitializeEnergyBallTarget(group.Source, next, group.Owner, pass, ref pass.EnergyBallGlobals);
                            break;
                        case Ff7BattlePrimaryFamily.LaserCannon:
                            pass.Allocate(new Ff7BattlePrimaryLaserCannonController(group.Source, next) { Owner = group.Owner });
                            break;
                        case Ff7BattlePrimaryFamily.BigBomber:
                            InitializeBigBomberTarget(group, next, pass, context);
                            break;
                        case Ff7BattlePrimaryFamily.Fire2:
                        case Ff7BattlePrimaryFamily.Ice2:
                        case Ff7BattlePrimaryFamily.Bolt2:
                            InitializeElementalMagicTarget(group, next, pass, context);
                            break;
                        case Ff7BattlePrimaryFamily.Sleepel:
                        case Ff7BattlePrimaryFamily.Silence:
                        case Ff7BattlePrimaryFamily.Berserk:
                            InitializeStatusMagicTarget(group, next, pass, context);
                            break;
                        case Ff7BattlePrimaryFamily.Demi:
                            InitializeDemiTarget(group, next, pass, context);
                            break;
                        case Ff7BattlePrimaryFamily.Quake:
                            InitializeQuakeTarget(group, next, pass, context);
                            break;
                        case Ff7BattlePrimaryFamily.HpDrain:
                        case Ff7BattlePrimaryFamily.MpDrain:
                            InitializeDrainTarget(group, next, pass, context);
                            break;
                        case Ff7BattlePrimaryFamily.Needles:
                            InitializeNeedlesTarget(group, next, pass, context);
                            break;
                        case Ff7BattlePrimaryFamily.Greens:
                            InitializeGreensTarget(group, next, pass, context);
                            break;
                        case Ff7BattlePrimaryFamily.EchoScreen:
                            InitializeEchoScreenTarget(group, next, pass, context);
                            break;
                        case Ff7BattlePrimaryFamily.Bio:
                        case Ff7BattlePrimaryFamily.Bio2:
                        case Ff7BattlePrimaryFamily.Bio3:
                            InitializeBioTarget(group, next, pass, context);
                            break;
                        case Ff7BattlePrimaryFamily.Break:
                            InitializeBreakTarget(group, next, pass, context);
                            break;
                        case Ff7BattlePrimaryFamily.Level5Death:
                            InitializeLevel5Death(group, next, pass, context);
                            break;
                        case Ff7BattlePrimaryFamily.Demi2:
                        case Ff7BattlePrimaryFamily.Demi3:
                            InitializeGreaterDemiTarget(group, next, pass, context);
                            break;
                        case Ff7BattlePrimaryFamily.MagicHammer:
                            InitializeMagicHammer(group, next, pass, context);
                            break;
                        case Ff7BattlePrimaryFamily.Level4Suicide:
                            InitializeLevel4Suicide(group, next, pass, context);
                            break;
                        case Ff7BattlePrimaryFamily.Comet:
                            InitializeCometTarget(group, next, pass, context);
                            break;
                        case Ff7BattlePrimaryFamily.Tornado:
                            InitializeTornadoTarget(group, next, pass, context);
                            break;
                        case Ff7BattlePrimaryFamily.Napalm:
                            InitializeNapalmTarget(group, next, pass, context);
                            break;
                        case Ff7BattlePrimaryFamily.Fireball:
                            InitializeFireballTarget(group, next, pass, context);
                            break;
                        case Ff7BattlePrimaryFamily.LightShell:
                            InitializeLightShellTarget(group, next, pass, context);
                            break;
                        case Ff7BattlePrimaryFamily.FlyingSickle:
                            InitializeFlyingSickleTarget(group, next, pass, context);
                            break;
                        case Ff7BattlePrimaryFamily.SelfDestruct:
                            InitializeSelfDestructTarget(group, next, pass, context);
                            break;
                        case Ff7BattlePrimaryFamily.ColdBreath:
                            InitializeColdBreathTarget(group, next, pass, context);
                            break;
                        case Ff7BattlePrimaryFamily.PoisonBreath:
                            InitializePoisonBreathTarget(group, next, pass, context);
                            break;
                        case Ff7BattlePrimaryFamily.Fascination:
                            InitializeFascinationTarget(group, next, pass, context);
                            break;
                        case Ff7BattlePrimaryFamily.Thunder:
                            InitializeThunderTarget(group, next, pass, context);
                            break;
                        case Ff7BattlePrimaryFamily.EyeFlash:
                        case Ff7BattlePrimaryFamily.RedEyeFlash:
                        case Ff7BattlePrimaryFamily.BlueEyeFlash:
                            InitializeEyeFlashTarget(group, next, pass, context);
                            break;
                        case Ff7BattlePrimaryFamily.GrandSpark:
                            InitializeGrandSparkTarget(group, next, pass, context);
                            break;
                        case Ff7BattlePrimaryFamily.Pollen:
                            InitializePollenTarget(group, next, pass, context);
                            break;
                        case Ff7BattlePrimaryFamily.BoltBall:
                            InitializeGreaterDemiTarget(group, next, pass, context);
                            break;
                        case Ff7BattlePrimaryFamily.Sandgun:
                            InitializeSandgunTarget(group, next, pass, context);
                            break;
                        case Ff7BattlePrimaryFamily.SmokeBullet:
                            InitializeSmokeBulletTarget(group, next, pass, context);
                            break;
                        case Ff7BattlePrimaryFamily.Ultrasound:
                            InitializeUltrasoundTarget(group, next, pass, context);
                            break;
                        case Ff7BattlePrimaryFamily.PetrifiedFrog:
                            InitializePetrifiedFrogTarget(group, next, pass, context);
                            break;
                        case Ff7BattlePrimaryFamily.Harrier:
                            InitializeHarrierTarget(group, next, pass, context);
                            break;
                        case Ff7BattlePrimaryFamily.StoneStare:
                            InitializeStoneStareTarget(group, next, pass, context);
                            break;
                        case Ff7BattlePrimaryFamily.BadMouth:
                            InitializeBadMouthTarget(group, next, pass, context);
                            break;
                        case Ff7BattlePrimaryFamily.Geyser:
                            InitializeGeyserTarget(group, next, pass, context);
                            break;
                        case Ff7BattlePrimaryFamily.RockToss:
                            InitializeRockTossTarget(group, next, pass, context);
                            break;
                        case Ff7BattlePrimaryFamily.WaterGun:
                            InitializeWaterGunTarget(group, next, pass, context);
                            break;
                        case Ff7BattlePrimaryFamily.WLaser:
                            InitializeWLaserTarget(group, next, pass, context);
                            break;
                        case Ff7BattlePrimaryFamily.Aero3:
                            InitializeAero3Target(group, next, pass, context);
                            break;
                        case Ff7BattlePrimaryFamily.Waterball:
                            InitializeWaterballTarget(group, next, pass, context);
                            break;
                        case Ff7BattlePrimaryFamily.ColdSnap:
                            InitializeColdSnapTarget(group, next, pass, context);
                            break;
                        case Ff7BattlePrimaryFamily.Vacuum:
                            InitializeVacuumTarget(group, next, pass, context);
                            break;
                        case Ff7BattlePrimaryFamily.TriangleAttack:
                            InitializeTriangleAttackTarget(group, next, pass, context);
                            break;
                        case Ff7BattlePrimaryFamily.BombBlast:
                            InitializeBombBlastTarget(group, next, pass, context);
                            break;
                        case Ff7BattlePrimaryFamily.ShieldThrow:
                            InitializeShieldThrowTarget(group, next, pass, context);
                            break;
                        case Ff7BattlePrimaryFamily.IcicleDrop:
                            InitializeIcicleDropTarget(group, next, pass, context);
                            break;
                        case Ff7BattlePrimaryFamily.Shot:
                            InitializeShotTarget(group, next, pass, context);
                            break;
                        case Ff7BattlePrimaryFamily.FallingRocks:
                            InitializeFallingRocksTarget(group, next, pass, context);
                            break;
                        case Ff7BattlePrimaryFamily.CrawlerBreath:
                            InitializeCrawlerBreathTarget(group, next, pass, context);
                            break;
                        case Ff7BattlePrimaryFamily.Oil:
                            InitializeWaterGunTarget(group, next, pass, context);
                            break;
                        case Ff7BattlePrimaryFamily.Search:
                            InitializeSearchTarget(group, next, pass, context);
                            break;
                        case Ff7BattlePrimaryFamily.Shower:
                            InitializeShowerTarget(group, next, pass, context);
                            break;
                        case Ff7BattlePrimaryFamily.MagicExtinguish:
                            InitializeMagicExtinguishTarget(group, next, pass, context);
                            break;
                        case Ff7BattlePrimaryFamily.ConfuMissile:
                            InitializeConfuMissileTarget(group, next, pass, context);
                            break;
                        case Ff7BattlePrimaryFamily.Peacock:
                            InitializePeacockTarget(group, next, pass, context);
                            break;
                        case Ff7BattlePrimaryFamily.Blaster:
                            InitializeBlasterTarget(group, next, pass, context);
                            break;
                        case Ff7BattlePrimaryFamily.AtomicRay:
                            InitializeAtomicRayTarget(group, next, pass, context);
                            break;
                        case Ff7BattlePrimaryFamily.BoostJump:
                            InitializeBoostJumpTarget(group, next, pass, context);
                            break;
                        case Ff7BattlePrimaryFamily.CidDragon:
                            InitializeCidDragonTarget(group, next, pass, context);
                            break;
                        case Ff7BattlePrimaryFamily.Tranquilizer:
                            InitializeTranquilizerTarget(group, next, pass, context);
                            break;
                        case Ff7BattlePrimaryFamily.DeBarrier:
                        case Ff7BattlePrimaryFamily.DeSpell:
                            InitializeDispelTarget(group, next, pass, context);
                            break;
                        case Ff7BattlePrimaryFamily.Esuna:
                        case Ff7BattlePrimaryFamily.Resist:
                        case Ff7BattlePrimaryFamily.Remedy:
                            InitializeRecoveryTarget(group, next, pass, context);
                            break;
                        case Ff7BattlePrimaryFamily.Barrier:
                        case Ff7BattlePrimaryFamily.MBarrier:
                        case Ff7BattlePrimaryFamily.Reflect:
                        case Ff7BattlePrimaryFamily.Wall:
                            InitializeProtectionTarget(group, next, pass, context);
                            break;
                        case Ff7BattlePrimaryFamily.Stop:
                            InitializeStopTarget(group, next, pass, context);
                            break;
                        case Ff7BattlePrimaryFamily.Toad:
                        case Ff7BattlePrimaryFamily.Mini:
                            InitializeTransformationTarget(group, next, pass, context);
                            break;
                        case Ff7BattlePrimaryFamily.BigGuard:
                            InitializeBigGuardTarget(group, next, pass, context);
                            break;
                        case Ff7BattlePrimaryFamily.FlameThrower:
                            InitializeFlameThrowerTarget(group, next, pass, context);
                            break;
                        case Ff7BattlePrimaryFamily.BeamGun:
                            InitializeBeamGunTarget(group, next, pass, context);
                            break;
                        case Ff7BattlePrimaryFamily.WaterWave:
                            InitializeWaveTarget(group.Source, next, group.Owner, pass, pass.Wave, water: true);
                            break;
                        case Ff7BattlePrimaryFamily.Wave:
                            InitializeWaveTarget(group.Source, next, group.Owner, pass, pass.Wave);
                            break;
                        case Ff7BattlePrimaryFamily.Rocket:
                            Func<int, int, Vector3> rocketJoint = context.JointPoint ?? throw new InvalidOperationException("FFVII rocket requires original actor joint selectors.");
                            Ff7BattleRocketProjectile rocket = Ff7BattleRocketEffect.CreateProjectile(Ff7BattleBraverPoint.At(rocketJoint(group.Source, 9)), Ff7BattleBraverPoint.At(rocketJoint(next, 0)));
                            pass.Allocate(new Ff7BattlePrimaryRocketController(next, rocket) { Owner = group.Owner });
                            break;
                        case Ff7BattlePrimaryFamily.Smog:
                            Func<int, int, Vector3> smogJoint = context.JointPoint ?? throw new InvalidOperationException("FFVII Smog requires original actor joint selectors.");
                            Ff7BattleBraverPoint smogSource = Ff7BattleBraverPoint.At(smogJoint(group.Source, 9));
                            Ff7BattleBraverPoint smogDestination = Ff7BattleBraverPoint.At(smogJoint(next, 0));
                            Ff7BattleBraverPoint smogVelocity = new((short)((smogDestination.X - smogSource.X) / 12), (short)((smogDestination.Y - smogSource.Y) / 12), (short)((smogDestination.Z - smogSource.Z) / 12));
                            pass.Allocate(new Ff7BattlePrimarySmogController(next, smogSource, smogVelocity) { Owner = group.Owner });
                            break;
                        case Ff7BattlePrimaryFamily.SmokeShot:
                            Func<int, int, Vector3> smokeJoint = context.JointPoint ?? throw new InvalidOperationException("FFVII Smoke Shot requires original actor joint selectors.");
                            Ff7BattleBraverPoint source = Ff7BattleBraverPoint.At(smokeJoint(group.Source, 8));
                            Ff7BattleBraverPoint destination = Ff7BattleBraverPoint.At(smokeJoint(next, 0));
                            Ff7BattleBraverPoint velocity = new((short)((destination.X - source.X) / 16), (short)((destination.Y - source.Y) / 16), (short)((destination.Z - source.Z) / 16));
                            pass.Allocate(new Ff7BattlePrimarySmokeShotController(next, source, velocity) { Owner = group.Owner });
                            break;
                        case Ff7BattlePrimaryFamily.Ice:
                            pass.Allocate(new Ff7BattlePrimaryIceInitializer(next) { Owner = group.Owner });
                            break;
                        default:
                            throw new NotSupportedException("FFVII primary target driver has an unsupported initializer.");
                    }
                    pending &= pending - 1;
                    if (pending == 0)
                    {
                        return null;
                    }
                    if (group.Step != 0)
                    {
                        return group with { NextTarget = next + 1, Age = group.Step == 1 ? 0 : 1 };
                    }
                }
            case Ff7BattlePrimaryCureController cure:
                int count = BoneCount(context, cure.Target);
                int bone = cure.PreviousBone;
                for (int spawn = 0; spawn < 2; spawn++)
                {
                    bone = (bone + (context.NextCrt() & 3) + 1) % count;
                    Ff7BattleBraverPoint anchor = Ff7BattleBraverPoint.At(context.ActorPoint(cure.Target, bone, Vector3.Zero));
                    short x = (short)(anchor.X + Ff7BattleCureEffect.Offset(cure.Kind, context.NextCrt()));
                    short y = (short)(anchor.Y + Ff7BattleCureEffect.Offset(cure.Kind, context.NextCrt()));
                    short z = (short)(anchor.Z + Ff7BattleCureEffect.Offset(cure.Kind, context.NextCrt()));
                    byte atlasY = cure.Kind switch
                    {
                        Ff7BattleCureKind.Antidote => (byte)(0x20 + (context.NextCrt() & 1) * 0x60),
                        Ff7BattleCureKind.PhoenixDown or Ff7BattleCureKind.HiPotion or Ff7BattleCureKind.TurboEther => 0x20,
                        Ff7BattleCureKind.XPotion => 0x40,
                        Ff7BattleCureKind.Regen => 0x60,
                        Ff7BattleCureKind.Elixir => (byte)(context.NextCrt() % 3 * 0x20),
                        _ => 0
                    };
                    byte paletteIndex = cure.Kind == Ff7BattleCureKind.Elixir ? (byte)(context.NextCrt() % Ff7BattleCureEffect.ElixirPalettes.Length) : (byte)0;
                    int scale = (context.NextCrt() & 4095) + 4096;
                    Ff7BattleCureParticle particle = new(x, y, z, scale, AtlasY: atlasY) { PaletteIndex = paletteIndex };
                    pass.Allocate(new Ff7BattlePrimaryCureParticle(cure.Kind, particle) { Owner = cure.Owner });
                }
                if (cure.Age == Ff7BattleCureEffect.ImpactFrame(cure.Kind))
                {
                    pass.Contact(cure.Target);
                    return null;
                }
                return cure with { Age = cure.Age + 1, PreviousBone = bone };
            case Ff7BattlePrimaryCureParticle cureParticle:
                pass.Emit(new Ff7BattlePrimaryCureDraw(cureParticle.Kind, cureParticle.Particle with { Frame = cureParticle.Age }));
                return cureParticle.Age + 1 == cureParticle.Particle.FrameCount ? null : cureParticle with { Age = cureParticle.Age + 1 };
            case Ff7BattlePrimaryBoltController bolt:
                pass.Emit(new Ff7BattlePrimaryBoltStrikeDraw(bolt.Strike, bolt.Age));
                if (bolt.Age == 0)
                {
                    pass.Contact(bolt.Target);
                }
                if (bolt.Age >= 2)
                {
                    short x = (short)(bolt.Strike.X + context.NextCrt() % 1000 - 500);
                    short y = (short)(bolt.Strike.Y + context.NextCrt() % 1000 - 500);
                    short z = (short)(bolt.Strike.Z + context.NextCrt() % 1000 - 500);
                    int flip = context.NextCrt() & 3;
                    pass.Allocate(new Ff7BattlePrimaryBoltSpark(new(x, y, z, bolt.Strike.CollisionRadius, flip)) { Owner = bolt.Owner });
                }
                return bolt.Age == 15 ? null : bolt with { Age = bolt.Age + 1 };
            case Ff7BattlePrimaryBoltSpark spark:
                pass.Emit(new Ff7BattlePrimaryBoltSparkDraw(spark.Spark with { Frame = spark.Age }));
                return spark.Age == 7 ? null : spark with { Age = spark.Age + 1 };
            case Ff7BattlePrimaryDestroyedController destroyed:
                pass.Emit(new Ff7BattlePrimaryDestroyedPulseDraw((byte)((destroyed.Age & 1) * 32 + 32)));
                if (destroyed.Age < 22)
                {
                    int selectedBone = context.NextCrt() % BoneCount(context, destroyed.Target);
                    Ff7BattleBraverPoint anchor = Ff7BattleBraverPoint.At(context.ActorPoint(destroyed.Target, selectedBone, Vector3.Zero));
                    Ff7BattleBraverPoint position = new((short)(anchor.X + context.NextCrt() % 400 - 200), (short)(anchor.Y + context.NextCrt() % 400 - 200), (short)(anchor.Z + context.NextCrt() % 400 - 200));
                    int scale = 6144 + (context.NextCrt() & 4095);
                    int variant = context.NextCrt() & 1;
                    pass.Allocate(new Ff7BattlePrimaryDestroyedSprite(new(position, pass.Tick, scale, variant)) { Owner = destroyed.Owner });
                }
                if (destroyed.Age == 29)
                {
                    pass.Contact(destroyed.Target);
                    return null;
                }
                return destroyed with { Age = destroyed.Age + 1 };
            case Ff7BattlePrimaryDestroyedSprite destroyedSprite:
                pass.Emit(new Ff7BattlePrimaryDestroyedSpriteDraw(destroyedSprite.Sprite, destroyedSprite.Age));
                return destroyedSprite.Age + 1 == Ff7BattleDestroyedEffect.SpriteFrameCount ? null : destroyedSprite with { Age = destroyedSprite.Age + 1 };
            default:
                throw new NotSupportedException("FFVII particle callback has no admitted executor.");
        }
    }

    private static int BoneCount(Ff7BattlePrimaryContext context, int target)
    {
        Func<int, int> count = context.BoneCount ?? throw new InvalidOperationException("FFVII particle placement requires the original model bone count.");
        int value = count(target);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
        return value;
    }

    private static void ValidateTargets(ushort targets)
    {
        if (targets == 0 || (targets & ~0x03F7) != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(targets));
        }
    }
}
