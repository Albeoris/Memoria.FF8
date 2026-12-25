using System.Numerics;
using System.Text.Json.Serialization;

namespace Memoria.FF7.Formats;

[JsonPolymorphic(TypeDiscriminatorPropertyName = "Callback")]
[JsonDerivedType(typeof(Ff7BattlePrimaryTargetReaction), "TargetReaction")]
[JsonDerivedType(typeof(Ff7BattlePrimaryResourceRelease), "ResourceRelease")]
[JsonDerivedType(typeof(Ff7BattlePrimaryWindInitializer), "WindInitializer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryWindController), "WindController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryWindCloud), "WindCloud")]
[JsonDerivedType(typeof(Ff7BattlePrimaryWindSpiral), "WindSpiral")]
[JsonDerivedType(typeof(Ff7BattlePrimaryDrainController), "DrainController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryDrainOrb), "DrainOrb")]
[JsonDerivedType(typeof(Ff7BattlePrimaryDrainParticle), "DrainParticle")]
[JsonDerivedType(typeof(Ff7BattlePrimaryNeedlesController), "NeedlesController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryNeedlesMesh), "NeedlesMesh")]
[JsonDerivedType(typeof(Ff7BattlePrimaryNeedlesSpark), "NeedlesSpark")]
[JsonDerivedType(typeof(Ff7BattlePrimaryQuakeController), "QuakeController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryReviveInitializer), "ReviveInitializer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryReviveController), "ReviveController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryReviveEmitter), "ReviveEmitter")]
[JsonDerivedType(typeof(Ff7BattlePrimaryReviveParticle), "ReviveParticle")]
[JsonDerivedType(typeof(Ff7BattlePrimaryWhiteWindController), "WhiteWindController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryDeathForceStart), "DeathForceStart")]
[JsonDerivedType(typeof(Ff7BattlePrimaryDeathForceController), "DeathForceController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryDeathForceLight), "DeathForceLight")]
[JsonDerivedType(typeof(Ff7BattlePrimaryDeathForceSpark), "DeathForceSpark")]
[JsonDerivedType(typeof(Ff7BattlePrimaryDemiController), "DemiController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryDemiParticle), "DemiParticle")]
[JsonDerivedType(typeof(Ff7BattlePrimaryTranquilizerController), "TranquilizerController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryTranquilizerDrop), "TranquilizerDrop")]
[JsonDerivedType(typeof(Ff7BattlePrimarySleepelMesh), "SleepelMesh")]
[JsonDerivedType(typeof(Ff7BattlePrimarySleepelEmitter), "SleepelEmitter")]
[JsonDerivedType(typeof(Ff7BattlePrimarySleepelParticle), "SleepelParticle")]
[JsonDerivedType(typeof(Ff7BattlePrimarySilenceMesh), "SilenceMesh")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBerserkController), "BerserkController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBerserkMesh), "BerserkMesh")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBerserkSprite), "BerserkSprite")]
[JsonDerivedType(typeof(Ff7BattlePrimaryRecoveryController), "RecoveryController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryRecoveryParticle), "RecoveryParticle")]
[JsonDerivedType(typeof(Ff7BattlePrimaryDispelController), "DispelController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryDispelLayer), "DispelLayer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryHasteGroup), "HasteGroup")]
[JsonDerivedType(typeof(Ff7BattlePrimaryHasteController), "HasteController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryHasteClock), "HasteClock")]
[JsonDerivedType(typeof(Ff7BattlePrimarySlowController), "SlowController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryStopPart), "StopPart")]
[JsonDerivedType(typeof(Ff7BattlePrimaryProtectionController), "ProtectionController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryProtectionLayer), "ProtectionLayer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFire2Mesh), "Fire2Mesh")]
[JsonDerivedType(typeof(Ff7BattlePrimaryIce2Controller), "Ice2Controller")]
[JsonDerivedType(typeof(Ff7BattlePrimaryIce2Mesh), "Ice2Mesh")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBolt2Controller), "Bolt2Controller")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBolt2Mesh), "Bolt2Mesh")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBolt2Sprite), "Bolt2Sprite")]
[JsonDerivedType(typeof(Ff7BattlePrimaryTransformationController), "TransformationController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryTransformationCloud), "TransformationCloud")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBigGuardController), "BigGuardController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBigGuardMesh), "BigGuardMesh")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBigGuardSpark), "BigGuardSpark")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFlameThrowerController), "FlameThrowerController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFlameThrowerStream), "FlameThrowerStream")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBadBreathInitializer), "BadBreathInitializer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBadBreathController), "BadBreathController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBadBreathCloud), "BadBreathCloud")]
[JsonDerivedType(typeof(Ff7BattlePrimaryAqualungInitializer), "AqualungInitializer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryAqualungController), "AqualungController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryAqualungPair), "AqualungPair")]
[JsonDerivedType(typeof(Ff7BattlePrimaryIndexedReaction), "IndexedReaction")]
[JsonDerivedType(typeof(Ff7BattlePrimaryElectromagController), "ElectromagController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryElectromagCore), "ElectromagCore")]
[JsonDerivedType(typeof(Ff7BattlePrimaryElectromagSmoke), "ElectromagSmoke")]
[JsonDerivedType(typeof(Ff7BattlePrimaryElectromagBurst), "ElectromagBurst")]
[JsonDerivedType(typeof(Ff7BattlePrimaryElectromagGroundRing), "ElectromagGroundRing")]
[JsonDerivedType(typeof(Ff7BattlePrimaryElectromagSourceRing), "ElectromagSourceRing")]
[JsonDerivedType(typeof(Ff7BattlePrimaryElectromagShell), "ElectromagShell")]
[JsonDerivedType(typeof(Ff7BattlePrimaryElectromagRock), "ElectromagRock")]
[JsonDerivedType(typeof(Ff7BattlePrimaryElectromagExplosion), "ElectromagExplosion")]
[JsonDerivedType(typeof(Ff7BattlePrimaryActionTitle), "ActionTitle")]
[JsonDerivedType(typeof(Ff7BattlePrimaryLaserCannonController), "LaserCannonController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryLaserCannonBeam), "LaserCannonBeamCallback")]
[JsonDerivedType(typeof(Ff7BattlePrimaryLaserCannonImpact), "LaserCannonImpactCallback")]
[JsonDerivedType(typeof(Ff7BattlePrimaryLaserCannonFlare), "LaserCannonFlare")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBigBomberController), "BigBomberController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBigBomberMuzzle), "BigBomberMuzzle")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBigBomberDebris), "BigBomberDebris")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBigBomberSmoke), "BigBomberSmoke")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBigBomberWave), "BigBomberWave")]
[JsonDerivedType(typeof(Ff7BattleTailLaserStage), "TailLaserStage")]
[JsonDerivedType(typeof(Ff7BattleTailLaserSweep), "TailLaserSweep")]
[JsonDerivedType(typeof(Ff7BattleTailLaserBeam), "TailLaserBeam")]
[JsonDerivedType(typeof(Ff7BattleTailLaserFragment), "TailLaserFragment")]
[JsonDerivedType(typeof(Ff7BattleTailLaserImpact), "TailLaserImpact")]
[JsonDerivedType(typeof(Ff7BattleTailLaserBlast), "TailLaserBlast")]
[JsonDerivedType(typeof(Ff7BattleTailLaserSmoke), "TailLaserSmoke")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBeamGunController), "BeamGunController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBeamGunFlash), "BeamGunFlash")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBeamGunShot), "BeamGunShot")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBeamGunBurst), "BeamGunBurst")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBubbleGroup), "BubbleGroup")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBubbleController), "BubbleController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBubbleStream), "BubbleStream")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBubbleCloud), "BubbleCloud")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBubbleBurst), "BubbleBurst")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBubbleRibbon), "BubbleRibbon")]
[JsonDerivedType(typeof(Ff7BattlePrimaryStageFade), "StageFade")]
[JsonDerivedType(typeof(Ff7BattlePrimaryScopeController), "ScopeController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryScopeEmitter), "ScopeEmitter")]
[JsonDerivedType(typeof(Ff7BattlePrimaryScopeSprite), "ScopeSprite")]
[JsonDerivedType(typeof(Ff7BattlePrimarySilkGroup), "SilkGroup")]
[JsonDerivedType(typeof(Ff7BattlePrimarySilkController), "SilkController")]
[JsonDerivedType(typeof(Ff7BattlePrimarySilkLines), "SilkLines")]
[JsonDerivedType(typeof(Ff7BattlePrimarySilkSprite), "SilkSprite")]
[JsonDerivedType(typeof(Ff7BattlePrimarySilkStrand), "SilkStrand")]
[JsonDerivedType(typeof(Ff7BattlePrimaryTargetGroup), "TargetGroup")]
[JsonDerivedType(typeof(Ff7BattlePrimaryCureController), "CureController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryCureParticle), "CureParticle")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBoltController), "BoltController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBoltSpark), "BoltSpark")]
[JsonDerivedType(typeof(Ff7BattlePrimaryDestroyedController), "DestroyedController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryDestroyedSprite), "DestroyedSprite")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFireController), "FireController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFireSprite), "FireSprite")]
[JsonDerivedType(typeof(Ff7BattlePrimaryIceInitializer), "IceInitializer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryIceMesh), "IceMesh")]
[JsonDerivedType(typeof(Ff7BattlePrimaryMindblowGroup), "MindblowGroup")]
[JsonDerivedType(typeof(Ff7BattlePrimaryMindblowController), "MindblowController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryMindblowMesh), "MindblowMesh")]
[JsonDerivedType(typeof(Ff7BattlePrimaryMindblowParticle), "MindblowParticle")]
[JsonDerivedType(typeof(Ff7BattlePrimaryCrossSlashGroup), "CrossSlashGroup")]
[JsonDerivedType(typeof(Ff7BattlePrimaryCrossSlashController), "CrossSlashController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryCrossSlashSprite), "CrossSlashSprite")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBraverGroup), "BraverGroup")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBraverController), "BraverController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBraverShine), "BraverShine")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBraverTrail), "BraverTrail")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBraverImpact), "BraverImpact")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBeatRushController), "BeatRushController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBeatRushTrail), "BeatRushTrail")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBeatRushSprite), "BeatRushSprite")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBigShotGroup), "BigShotGroup")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBigShotController), "BigShotController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBigShotCharge), "BigShotCharge")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBigShotParticle), "BigShotParticle")]
[JsonDerivedType(typeof(Ff7BattlePrimarySmokeShotController), "SmokeShotController")]
[JsonDerivedType(typeof(Ff7BattlePrimarySmokeShotSprite), "SmokeShotSprite")]
[JsonDerivedType(typeof(Ff7BattlePrimarySmogController), "SmogController")]
[JsonDerivedType(typeof(Ff7BattlePrimarySmogCloud), "SmogCloud")]
[JsonDerivedType(typeof(Ff7BattlePrimarySmogSprite), "SmogSprite")]
[JsonDerivedType(typeof(Ff7BattlePrimaryDeathController), "ActorDeath")]
[JsonDerivedType(typeof(Ff7BattlePrimaryRocketController), "RocketController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryResourceProjectile), "ResourceProjectile")]
[JsonDerivedType(typeof(Ff7BattlePrimaryRocketMissile), "RocketMissile")]
[JsonDerivedType(typeof(Ff7BattlePrimaryRocketExplosion), "RocketExplosion")]
[JsonDerivedType(typeof(Ff7BattlePrimaryWaveController), "WaveController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryWaveOptionalFlash), "WaveOptionalFlash")]
[JsonDerivedType(typeof(Ff7BattlePrimaryWaveBeam), "WaveBeam")]
[JsonDerivedType(typeof(Ff7BattlePrimaryWaveOrb), "WaveOrb")]
[JsonDerivedType(typeof(Ff7BattlePrimaryWaveCenter), "WaveCenter")]
[JsonDerivedType(typeof(Ff7BattlePrimaryWaveRing), "WaveRing")]
[JsonDerivedType(typeof(Ff7BattlePrimaryWaveExplosion), "WaveExplosion")]
[JsonDerivedType(typeof(Ff7BattlePrimaryWaveFragment), "WaveFragment")]
[JsonDerivedType(typeof(Ff7BattlePrimaryEnergyBallController), "EnergyBallController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryEnergyBallSourceLight), "EnergyBallSourceLight")]
[JsonDerivedType(typeof(Ff7BattlePrimaryEnergyBallCharge), "EnergyBallCharge")]
[JsonDerivedType(typeof(Ff7BattlePrimaryEnergyBallRing), "EnergyBallRing")]
[JsonDerivedType(typeof(Ff7BattlePrimaryEnergyBallArc), "EnergyBallArc")]
[JsonDerivedType(typeof(Ff7BattlePrimaryEnergyBallOrb), "EnergyBallOrb")]
[JsonDerivedType(typeof(Ff7BattlePrimaryEnergyBallBlast), "EnergyBallBlast")]
public abstract record Ff7BattlePrimaryCallback
{
    public int Owner { get; init; }
    public int Age { get; init; }
}

public sealed record Ff7BattlePrimaryStageFade(Ff7BattleStageFadeRamp Ramp) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryResourceRelease : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryScopeController(ushort Targets, Ff7BattleBraverPoint Source, Ff7BattleSearchScopeBasis Basis, short Length) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryScopeEmitter(Ff7BattleBraverPoint Source, Ff7BattleSearchScopeBasis Basis, short Length, int Index) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryScopeSprite(Ff7BattleBraverPoint Position, int Stage = 0) : Ff7BattlePrimaryCallback;

[JsonPolymorphic(TypeDiscriminatorPropertyName = "Packet")]
[JsonDerivedType(typeof(Ff7BattlePrimaryWindCloudDraw), "WindCloud")]
[JsonDerivedType(typeof(Ff7BattlePrimaryWindSpiralDraw), "WindSpiral")]
[JsonDerivedType(typeof(Ff7BattlePrimaryDrainDraw), "Drain")]
[JsonDerivedType(typeof(Ff7BattlePrimaryNeedlesMeshDraw), "NeedlesMesh")]
[JsonDerivedType(typeof(Ff7BattlePrimaryNeedlesSparkDraw), "NeedlesSpark")]
[JsonDerivedType(typeof(Ff7BattlePrimaryQuakeDraw), "Quake")]
[JsonDerivedType(typeof(Ff7BattlePrimaryReviveModelDraw), "ReviveModel")]
[JsonDerivedType(typeof(Ff7BattlePrimaryReviveParticleDraw), "ReviveParticle")]
[JsonDerivedType(typeof(Ff7BattlePrimaryDeathForceDraw), "DeathForce")]
[JsonDerivedType(typeof(Ff7BattlePrimaryDemiDraw), "Demi")]
[JsonDerivedType(typeof(Ff7BattlePrimaryTranquilizerDraw), "Tranquilizer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryStatusMeshDraw), "StatusMesh")]
[JsonDerivedType(typeof(Ff7BattlePrimarySleepelParticleDraw), "SleepelParticle")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBerserkSpriteDraw), "BerserkSprite")]
[JsonDerivedType(typeof(Ff7BattlePrimaryRecoveryDraw), "Recovery")]
[JsonDerivedType(typeof(Ff7BattlePrimaryDispelDraw), "Dispel")]
[JsonDerivedType(typeof(Ff7BattlePrimaryTimeMagicDraw), "TimeMagic")]
[JsonDerivedType(typeof(Ff7BattlePrimaryProtectionDraw), "Protection")]
[JsonDerivedType(typeof(Ff7BattlePrimaryElementalMeshDraw), "ElementalMesh")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBolt2SpriteDraw), "Bolt2Sprite")]
[JsonDerivedType(typeof(Ff7BattlePrimaryTransformationDraw), "Transformation")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBigGuardMeshDraw), "BigGuardMesh")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBigGuardSparkDraw), "BigGuardSpark")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFlameThrowerDraw), "FlameThrower")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBadBreathDraw), "BadBreath")]
[JsonDerivedType(typeof(Ff7BattlePrimaryAqualungDraw), "Aqualung")]
[JsonDerivedType(typeof(Ff7BattlePrimaryLaserCannonBeamDraw), "LaserCannonBeam")]
[JsonDerivedType(typeof(Ff7BattlePrimaryLaserCannonImpactDraw), "LaserCannonImpact")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBigBomberMeshDraw), "BigBomberMesh")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBigBomberSpriteDraw), "BigBomberSprite")]
[JsonDerivedType(typeof(Ff7BattleTailLaserMeshDraw), "TailLaserMesh")]
[JsonDerivedType(typeof(Ff7BattleTailLaserSpriteDraw), "TailLaserSprite")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBeamGunMeshDraw), "BeamGunMesh")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBeamGunSpriteDraw), "BeamGunSprite")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBubbleSpriteDraw), "BubbleSprite")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBubbleRibbonDraw), "BubbleRibbon")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBubbleCloudDraw), "BubbleCloud")]
[JsonDerivedType(typeof(Ff7BattlePrimaryScopeMeshDraw), "ScopeMesh")]
[JsonDerivedType(typeof(Ff7BattlePrimaryScopeSpriteDraw), "ScopeSprite")]
[JsonDerivedType(typeof(Ff7BattlePrimarySilkLineDraw), "SilkLine")]
[JsonDerivedType(typeof(Ff7BattlePrimarySilkSpriteDraw), "SilkSprite")]
[JsonDerivedType(typeof(Ff7BattlePrimaryCureDraw), "Cure")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBoltStrikeDraw), "BoltStrike")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBoltSparkDraw), "BoltSpark")]
[JsonDerivedType(typeof(Ff7BattlePrimaryDestroyedSpriteDraw), "DestroyedSprite")]
[JsonDerivedType(typeof(Ff7BattlePrimaryDestroyedPulseDraw), "DestroyedPulse")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFireDraw), "Fire")]
[JsonDerivedType(typeof(Ff7BattlePrimaryIceDraw), "Ice")]
[JsonDerivedType(typeof(Ff7BattlePrimaryMindblowMeshDraw), "MindblowMesh")]
[JsonDerivedType(typeof(Ff7BattlePrimaryMindblowParticleDraw), "MindblowParticle")]
[JsonDerivedType(typeof(Ff7BattlePrimaryMindblowPulseDraw), "MindblowPulse")]
[JsonDerivedType(typeof(Ff7BattlePrimaryCrossSlashDraw), "CrossSlash")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBraverDraw), "Braver")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBeatRushDraw), "BeatRush")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBigShotDraw), "BigShot")]
[JsonDerivedType(typeof(Ff7BattlePrimarySmokeShotDraw), "SmokeShot")]
[JsonDerivedType(typeof(Ff7BattlePrimarySmogSpriteDraw), "SmogSprite")]
[JsonDerivedType(typeof(Ff7BattlePrimarySmogCloudDraw), "SmogCloud")]
[JsonDerivedType(typeof(Ff7BattlePrimaryRocketDraw), "Rocket")]
[JsonDerivedType(typeof(Ff7BattlePrimaryResourceProjectileDraw), "ResourceProjectile")]
[JsonDerivedType(typeof(Ff7BattlePrimaryWaveMeshDraw), "WaveMesh")]
[JsonDerivedType(typeof(Ff7BattlePrimaryWaveSpriteDraw), "WaveSprite")]
[JsonDerivedType(typeof(Ff7BattlePrimaryEnergyBallMeshDraw), "EnergyBallMesh")]
[JsonDerivedType(typeof(Ff7BattlePrimaryEnergyBallSpriteDraw), "EnergyBallSprite")]
[JsonDerivedType(typeof(Ff7BattleElectromagMeshDraw), "ElectromagMesh")]
[JsonDerivedType(typeof(Ff7BattleElectromagSpriteDraw), "ElectromagSprite")]
public abstract record Ff7BattlePrimaryDraw
{
    private int slot;
    private int owner;

    public int Slot
    {
        get => slot;
        init => slot = value;
    }

    public int Owner
    {
        get => owner;
        init => owner = value;
    }

    internal void Bind(int slot, int owner)
    {
        this.slot = slot;
        this.owner = owner;
    }
}

public sealed record Ff7BattlePrimaryScopeMeshDraw(Ff7BattleBraverPoint Source, Ff7BattleSearchScopeBasis Basis, Ff7BattleSearchScopeMesh Mesh) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryScopeSpriteDraw(Ff7BattleBraverPoint Position, int Stage, int Frame) : Ff7BattlePrimaryDraw;

public sealed record Ff7BattlePrimaryContext(Func<int, int, Vector3, Vector3> ActorPoint, Func<int, BattleRotationWords> ActorRotation, Func<int, int> CollisionRadius, Func<int> NextCrt, Func<int, int>? BoneCount = null, Func<int, int, Vector3>? JointPoint = null, Func<int, int, int>? JointSelector = null, Func<int, Vector3, Vector3>? WeaponPoint = null, Func<int, Ff7BattleActorModelModifiers>? ActorModel = null, Func<int, short>? ActorRootZ = null, Func<int, short>? ActorHomeZ = null)
{
    public Ff7BattleActorDeathResources? ActorDeathResources { get; init; }
    public Func<ushort, Vector3>? TargetMaskCenter { get; init; }
    public Func<int, int>? BaseCollisionRadius { get; init; }
    public Func<int, int>? ActorScale { get; init; }
    public Func<int, (ushort X, ushort Z)>? ShadowScale { get; init; }
    public Func<int, Vector3>? ActorRoot { get; init; }
    public Func<SceneCameraPlacement>? CurrentCamera { get; init; }
    public Func<SceneCameraPlacement>? ScriptCamera { get; init; }

    public int UnscaledRadius(int slot) => (BaseCollisionRadius ?? CollisionRadius)(slot);
}
public sealed record Ff7BattlePrimarySoundRelease(ushort Sound, int QueueBank);
public sealed record Ff7BattlePrimaryHitmark(int Target, int Style);
public sealed record Ff7BattlePrimaryReactionReceipt(int Target, bool RespectDeathMask)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public byte? Row { get; init; }
}

public sealed record Ff7BattlePrimaryState
{
    public IReadOnlyList<Ff7BattlePrimaryCallback?> Slots { get; init; } = new Ff7BattlePrimaryCallback?[Ff7BattlePrimaryEffects.Capacity];
    public IReadOnlyList<Ff7BattlePrimaryDraw> Draws { get; init; } = [];
    public IReadOnlyList<ushort> SoundIds { get; init; } = [];
    public IReadOnlyList<Ff7BattlePrimarySoundRelease> SoundReleases { get; init; } = [];
    public IReadOnlyList<Ff7BattlePrimaryHitmark> Hitmarks { get; init; } = [];
    public IReadOnlyList<Ff7BattlePrimaryReactionReceipt> TargetReactions { get; init; } = [];
    public Ff7BattleSearchScopeBasis? BeamGunBasis { get; init; }
    public Ff7BattleBubblePool Bubbles { get; init; } = new();
    public Ff7BattleWaveGlobals WaveGlobals { get; init; } = new();
    public Ff7BattleEnergyBallGlobals EnergyBallGlobals { get; init; } = new();
    public IReadOnlyList<Ff7BattlePrimaryPositionedSound> PositionedSounds { get; init; } = [];
    public IReadOnlyList<Ff7BattleBraverPoint> WaveSparks { get; init; } = [];
    [JsonPropertyName("TailLaserSecondaries")]
    public IReadOnlyList<Ff7BattleSecondaryCallback> SecondaryCallbacks { get; init; } = [];
    public short CameraFocusYDelta { get; init; }
    public IReadOnlyList<Ff7BattleActorModelWrite> ActorWrites { get; init; } = [];
    public IReadOnlyList<Ff7BattleActorModelSound> ActorSounds { get; init; } = [];
    public IReadOnlyList<Ff7BattleBossDeathShakeRequest> BossDeathShakes { get; init; } = [];
    public Ff7BattleActionTitle? ActionTitle { get; init; }
    public ushort ImpactTargets { get; init; }
    public int Tick { get; init; } = -1;
    public short SearchScopeCounter { get; init; }
    public byte StageRed { get; init; }
    public byte StageGreen { get; init; }
    public byte StageBlue { get; init; }
    public short StageTransparency { get; init; }
    public Ff7BattleSilkLinePool SilkLines { get; init; } = new();
    [JsonIgnore]
    public Ff7BattleStageFadeState StageFade => new(StageRed, StageGreen, StageBlue, StageTransparency, Slots.OfType<Ff7BattlePrimaryStageFade>().FirstOrDefault()?.Ramp);
    [JsonIgnore]
    public bool HasCallbacks
    {
        get
        {
            for (int index = 0; index < Slots.Count; index++)
            {
                if (Slots[index] is not null)
                {
                    return true;
                }
            }
            return false;
        }
    }
    [JsonIgnore]
    public int OccupiedSlotCount => Slots.Count(slot => slot is not null);

    public bool HasOwner(int owner)
    {
        for (int index = 0; index < Slots.Count; index++)
        {
            if (Slots[index]?.Owner == owner)
            {
                return true;
            }
        }
        return false;
    }
}

public static partial class Ff7BattlePrimaryEffects
{
    public const int Capacity = 100;

    private static Ff7BattlePrimaryState Schedule(Ff7BattlePrimaryState state, Ff7BattlePrimaryCallback callback)
    {
        PrimaryPass pass = new(state, null);
        pass.Allocate(callback);
        return pass.Finish(state.Tick, preserveReceipts: true);
    }


    public static Ff7BattlePrimaryState ScheduleSearchScope(Ff7BattlePrimaryState state, ushort targets, Vector3 source, Vector3 targetCenter, int owner = 0)
    {
        Ff7BattleSearchScopeState scope = Ff7BattleSearchScopeEffect.CreateState(targets, source, targetCenter, state.SearchScopeCounter);
        short length = Length(scope.Source, scope.TargetCenter);
        PrimaryPass pass = new(state, null);
        pass.Allocate(new Ff7BattlePrimaryScopeController(targets, scope.Source, scope.Basis, length) { Owner = owner });
        pass.StageRed = 0;
        pass.StageGreen = 0;
        pass.StageBlue = 0;
        pass.FadeTo(1024, 10);
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    public static Ff7BattlePrimaryState FadeTo(Ff7BattlePrimaryState state, int target, int duration)
    {
        PrimaryPass pass = new(state, null);
        pass.FadeTo(target, duration);
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    public static Ff7BattlePrimaryState ImportStageFade(Ff7BattlePrimaryState state, Ff7BattleStageFadeState previous)
    {
        ArgumentNullException.ThrowIfNull(previous);
        PrimaryPass pass = new(state, null) { StageRed = previous.Red, StageGreen = previous.Green, StageBlue = previous.Blue, StageTransparency = previous.Transparency };
        if (previous.Ramp is { } ramp)
        {
            pass.Allocate(new Ff7BattlePrimaryStageFade(ramp) { Owner = -1 });
        }
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    public static Ff7BattlePrimaryState ImportSearchScope(Ff7BattlePrimaryState state, Ff7BattleSearchScopeState previous, int owner = 0)
    {
        ArgumentNullException.ThrowIfNull(previous);
        PrimaryPass pass = new(state, null) { SearchScopeCounter = previous.ScaleCounter };
        short length = Length(previous.Source, previous.TargetCenter);
        if (previous.Frame < 39)
        {
            pass.Allocate(new Ff7BattlePrimaryScopeController(previous.Targets, previous.Source, previous.Basis, length) { Owner = owner, Age = previous.Frame + 1 });
        }
        if (previous.Frame < 31)
        {
            for (int index = 0; index < 4; index++)
            {
                pass.Allocate(new Ff7BattlePrimaryScopeEmitter(previous.Source, previous.Basis, length, index) { Owner = owner, Age = previous.Frame + 1 });
            }
        }
        foreach (Ff7BattleSearchScopeSprite sprite in previous.Sprites)
        {
            int age = previous.Frame - sprite.StartedAt + 1;
            if (age < Ff7BattleSearchScopeEffect.FirstSpriteFrames + Ff7BattleSearchScopeEffect.SecondSpriteFrames)
            {
                bool second = age >= Ff7BattleSearchScopeEffect.FirstSpriteFrames;
                pass.Allocate(new Ff7BattlePrimaryScopeSprite(sprite.Position, second ? 1 : 0) { Owner = owner, Age = second ? age - Ff7BattleSearchScopeEffect.FirstSpriteFrames : age });
            }
        }
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    public static Ff7BattlePrimaryState Advance(Ff7BattlePrimaryState state, Ff7BattlePrimaryContext? context = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Slots.Count == Capacity && !state.HasCallbacks)
        {
            // The clock still runs on an empty pass. Receipts belong to one presentation callback.
            return state with
            {
                Tick = state.Tick + 1,
                Draws = [],
                SoundIds = [],
                SoundReleases = [],
                Hitmarks = [],
                TargetReactions = [],
                PositionedSounds = [],
                WaveSparks = [],
                SecondaryCallbacks = [],
                CameraFocusYDelta = 0,
                ActorWrites = [],
                ActorSounds = [],
                BossDeathShakes = [],
                ActionTitle = null,
                ImpactTargets = 0
            };
        }
        PrimaryPass pass = new(state, context);
        for (int index = 0; index < Capacity; index++)
        {
            pass.Cursor = index;
            if (pass.Slots[index] is not { } callback)
            {
                continue;
            }
            pass.CurrentOwner = callback.Owner;
            pass.Slots[index] = Execute(callback, pass);
        }
        return pass.Finish(state.Tick + 1);
    }

    private static Ff7BattlePrimaryCallback? Execute(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        switch (callback)
        {
            case Ff7BattlePrimaryResourceRelease:
                // The native packet buffer occupies one slot until the other callbacks drain.
                for (int index = 0; index < pass.Slots.Length; index++)
                {
                    if (index != pass.Cursor && pass.Slots[index] is not null and not Ff7BattlePrimaryResourceRelease)
                    {
                        return callback;
                    }
                }
                return null;
            case Ff7BattlePrimaryAqualungInitializer:
            case Ff7BattlePrimaryAqualungController:
            case Ff7BattlePrimaryAqualungPair:
                return ExecuteAqualung(callback, pass);
            case Ff7BattlePrimaryBadBreathInitializer:
            case Ff7BattlePrimaryBadBreathController:
            case Ff7BattlePrimaryBadBreathCloud:
                return ExecuteBadBreath(callback, pass);
            case Ff7BattlePrimaryFlameThrowerController:
            case Ff7BattlePrimaryFlameThrowerStream:
                return ExecuteFlameThrower(callback, pass);
            case Ff7BattlePrimaryBigGuardController:
            case Ff7BattlePrimaryBigGuardMesh:
            case Ff7BattlePrimaryBigGuardSpark:
                return ExecuteBigGuard(callback, pass);
            case Ff7BattlePrimaryTransformationController:
            case Ff7BattlePrimaryTransformationCloud:
                return ExecuteTransformation(callback, pass);
            case Ff7BattlePrimaryFire2Mesh:
            case Ff7BattlePrimaryIce2Controller:
            case Ff7BattlePrimaryIce2Mesh:
            case Ff7BattlePrimaryBolt2Controller:
            case Ff7BattlePrimaryBolt2Mesh:
            case Ff7BattlePrimaryBolt2Sprite:
                return ExecuteElementalMagic(callback, pass);
            case Ff7BattlePrimaryProtectionController:
            case Ff7BattlePrimaryProtectionLayer:
                return ExecuteProtection(callback, pass);
            case Ff7BattlePrimaryHasteGroup:
            case Ff7BattlePrimaryHasteController:
            case Ff7BattlePrimaryHasteClock:
            case Ff7BattlePrimarySlowController:
            case Ff7BattlePrimaryStopPart:
                return ExecuteTimeMagic(callback, pass);
            case Ff7BattlePrimaryDispelController:
            case Ff7BattlePrimaryDispelLayer:
                return ExecuteDispel(callback, pass);
            case Ff7BattlePrimaryRecoveryController:
            case Ff7BattlePrimaryRecoveryParticle:
                return ExecuteRecoveryMagic(callback, pass);
            case Ff7BattlePrimarySleepelMesh:
            case Ff7BattlePrimarySleepelEmitter:
            case Ff7BattlePrimarySleepelParticle:
            case Ff7BattlePrimarySilenceMesh:
            case Ff7BattlePrimaryBerserkController:
            case Ff7BattlePrimaryBerserkMesh:
            case Ff7BattlePrimaryBerserkSprite:
                return ExecuteStatusMagic(callback, pass);
            case Ff7BattlePrimaryTranquilizerController:
            case Ff7BattlePrimaryTranquilizerDrop:
                return ExecuteTranquilizer(callback, pass);
            case Ff7BattlePrimaryDemiController:
            case Ff7BattlePrimaryDemiParticle:
                return ExecuteDemi(callback, pass);
            case Ff7BattlePrimaryWhiteWindController:
            case Ff7BattlePrimaryDeathForceStart:
            case Ff7BattlePrimaryDeathForceController:
            case Ff7BattlePrimaryDeathForceLight:
            case Ff7BattlePrimaryDeathForceSpark:
                return ExecuteSupportSkill(callback, pass);
            case Ff7BattlePrimaryReviveInitializer:
            case Ff7BattlePrimaryReviveController:
            case Ff7BattlePrimaryReviveEmitter:
            case Ff7BattlePrimaryReviveParticle:
                return ExecuteReviveMagic(callback, pass);
            case Ff7BattlePrimaryQuakeController:
                return ExecuteQuake(callback, pass);
            case Ff7BattlePrimaryNeedlesController:
            case Ff7BattlePrimaryNeedlesMesh:
            case Ff7BattlePrimaryNeedlesSpark:
                return ExecuteNeedles(callback, pass);
            case Ff7BattlePrimaryDrainController:
            case Ff7BattlePrimaryDrainOrb:
            case Ff7BattlePrimaryDrainParticle:
                return ExecuteDrain(callback, pass);
            case Ff7BattlePrimaryWindInitializer:
            case Ff7BattlePrimaryWindController:
            case Ff7BattlePrimaryWindCloud:
            case Ff7BattlePrimaryWindSpiral:
                return ExecuteWind(callback, pass);
            case Ff7BattlePrimaryElectromagController electromag:
                return ExecuteElectromag(electromag, pass);
            case Ff7BattlePrimaryElectromagCore:
            case Ff7BattlePrimaryElectromagSmoke:
            case Ff7BattlePrimaryElectromagBurst:
            case Ff7BattlePrimaryElectromagGroundRing:
            case Ff7BattlePrimaryElectromagSourceRing:
            case Ff7BattlePrimaryElectromagShell:
            case Ff7BattlePrimaryElectromagRock:
            case Ff7BattlePrimaryElectromagExplosion:
                return ExecuteElectromagChild(callback, pass);
            case Ff7BattlePrimaryRocketController:
            case Ff7BattlePrimaryRocketMissile:
            case Ff7BattlePrimaryRocketExplosion:
                return ExecuteRocket(callback, pass);
            case Ff7BattlePrimaryResourceProjectile projectile:
                return ExecuteResourceProjectile(projectile, pass);
            case Ff7BattlePrimaryDeathController death:
                return ExecuteDeath(death, pass);
            case Ff7BattlePrimarySmogController:
            case Ff7BattlePrimarySmogCloud:
            case Ff7BattlePrimarySmogSprite:
                return ExecuteSmog(callback, pass);
            case Ff7BattlePrimarySmokeShotController:
            case Ff7BattlePrimarySmokeShotSprite:
                return ExecuteSmokeShot(callback, pass);
            case Ff7BattlePrimaryBigShotGroup:
            case Ff7BattlePrimaryBigShotController:
            case Ff7BattlePrimaryBigShotCharge:
            case Ff7BattlePrimaryBigShotParticle:
                return ExecuteBigShot(callback, pass);
            case Ff7BattlePrimaryBeatRushController:
            case Ff7BattlePrimaryBeatRushTrail:
            case Ff7BattlePrimaryBeatRushSprite:
                return ExecuteBeatRush(callback, pass);
            case Ff7BattlePrimaryMindblowGroup:
            case Ff7BattlePrimaryMindblowController:
            case Ff7BattlePrimaryMindblowMesh:
            case Ff7BattlePrimaryMindblowParticle:
                return ExecuteMindblow(callback, pass);
            case Ff7BattlePrimaryCrossSlashGroup:
            case Ff7BattlePrimaryCrossSlashController:
            case Ff7BattlePrimaryCrossSlashSprite:
                return ExecuteCrossSlash(callback, pass);
            case Ff7BattlePrimaryBraverGroup:
            case Ff7BattlePrimaryBraverController:
            case Ff7BattlePrimaryBraverShine:
            case Ff7BattlePrimaryBraverTrail:
            case Ff7BattlePrimaryBraverImpact:
                return ExecuteBraver(callback, pass);
            case Ff7BattlePrimaryEnergyBallController:
            case Ff7BattlePrimaryEnergyBallSourceLight:
            case Ff7BattlePrimaryEnergyBallCharge:
            case Ff7BattlePrimaryEnergyBallRing:
            case Ff7BattlePrimaryEnergyBallArc:
            case Ff7BattlePrimaryEnergyBallOrb:
            case Ff7BattlePrimaryEnergyBallBlast:
                return ExecuteEnergyBall(callback, pass, ref pass.EnergyBallGlobals);
            case Ff7BattleTailLaserCallback tailLaser:
                return ExecuteTailLaser(tailLaser, pass);
            case Ff7BattlePrimaryWaveController:
            case Ff7BattlePrimaryWaveOptionalFlash:
            case Ff7BattlePrimaryWaveBeam:
            case Ff7BattlePrimaryWaveOrb:
            case Ff7BattlePrimaryWaveCenter:
            case Ff7BattlePrimaryWaveRing:
            case Ff7BattlePrimaryWaveExplosion:
            case Ff7BattlePrimaryWaveFragment:
                return ExecuteWave(callback, pass, pass.Wave);
            case Ff7BattlePrimaryLaserCannonController:
            case Ff7BattlePrimaryLaserCannonBeam:
            case Ff7BattlePrimaryLaserCannonImpact:
            case Ff7BattlePrimaryLaserCannonFlare:
                return ExecuteLaserCannon(callback, pass);
            case Ff7BattlePrimaryBigBomberController:
            case Ff7BattlePrimaryBigBomberMuzzle:
            case Ff7BattlePrimaryBigBomberDebris:
            case Ff7BattlePrimaryBigBomberSmoke:
            case Ff7BattlePrimaryBigBomberWave:
                return ExecuteBigBomber(callback, pass);
            case Ff7BattlePrimaryBeamGunController:
            case Ff7BattlePrimaryBeamGunFlash:
            case Ff7BattlePrimaryBeamGunShot:
            case Ff7BattlePrimaryBeamGunBurst:
                return ExecuteBeamGun(callback, pass);
            case Ff7BattlePrimaryBubbleGroup:
            case Ff7BattlePrimaryBubbleController:
            case Ff7BattlePrimaryBubbleStream:
            case Ff7BattlePrimaryBubbleCloud:
            case Ff7BattlePrimaryBubbleBurst:
            case Ff7BattlePrimaryBubbleRibbon:
                return ExecuteHellBubbles(callback, pass);
            case Ff7BattlePrimaryActionTitle title:
                return ExecuteActionTitle(title, pass);
            case Ff7BattlePrimaryTargetReaction reaction:
                return ExecuteTargetReaction(reaction, pass);
            case Ff7BattlePrimaryIndexedReaction reaction:
                return ExecuteIndexedReaction(reaction, pass);
            case Ff7BattlePrimaryStageFade fade:
                Ff7BattleStageFadeState updated = Ff7BattleStageFade.Advance(new(pass.StageRed, pass.StageGreen, pass.StageBlue, pass.StageTransparency, fade.Ramp));
                pass.StageTransparency = updated.Transparency;
                return updated.Ramp is { } ramp ? fade with { Ramp = ramp, Age = fade.Age + 1 } : null;
            case Ff7BattlePrimaryScopeController scope:
                if (scope.Age == 0)
                {
                    for (int index = 0; index < 4; index++)
                    {
                        pass.Allocate(new Ff7BattlePrimaryScopeEmitter(scope.Source, scope.Basis, scope.Length, index) { Owner = scope.Owner });
                    }
                }
                if (scope.Age == 32)
                {
                    pass.ContactMask(scope.Targets);
                }
                if (scope.Age == 39)
                {
                    pass.FadeTo(0, 10);
                    return null;
                }
                return scope with { Age = scope.Age + 1 };
            case Ff7BattlePrimaryScopeEmitter emitter:
                int sign = (emitter.Index >> 1) * 2 - 1;
                short pitch = (short)(Ff7BattleSearchScopeEffect.Sine(emitter.Age << 8) / 40 * sign);
                short yaw = (short)((Ff7BattleSearchScopeEffect.Sine(emitter.Age << 7) >> 4) * sign);
                bool inner = (emitter.Index & 1) == 0;
                Ff7BattleSearchScopeMesh mesh = new(inner ? 1 : 0, new((short)(pitch - 1024), yaw, 0), (short)(emitter.Length * 5376 / 2800), inner ? 12288 : 16384, (short)(4096 - pass.SearchScopeCounter * (inner ? 32 : 24)));
                pass.Emit(new Ff7BattlePrimaryScopeMeshDraw(emitter.Source, emitter.Basis, mesh));
                if (inner)
                {
                    Matrix4x4 transform = BattleRigidPose.Rotation(new(pitch, yaw, 0)) * emitter.Basis.Matrix;
                    Ff7BattleBraverPoint offset = Ff7BattleBraverPoint.At(Vector3.Transform(new(0, 0, emitter.Length), transform));
                    Ff7BattleBraverPoint point = new((short)(emitter.Source.X + offset.X), (short)(emitter.Source.Y + offset.Y), (short)(emitter.Source.Z + offset.Z));
                    pass.Allocate(new Ff7BattlePrimaryScopeSprite(point) { Owner = emitter.Owner });
                }
                if (emitter.Age < 8)
                {
                    pass.SearchScopeCounter = (short)(pass.SearchScopeCounter + 1);
                }
                if (emitter.Age > 24)
                {
                    pass.SearchScopeCounter = (short)(pass.SearchScopeCounter - 1);
                }
                return emitter.Age == 31 ? null : emitter with { Age = emitter.Age + 1 };
            case Ff7BattlePrimaryScopeSprite sprite:
                pass.Emit(new Ff7BattlePrimaryScopeSpriteDraw(sprite.Position, sprite.Stage, sprite.Age));
                int count = sprite.Stage == 0 ? Ff7BattleSearchScopeEffect.FirstSpriteFrames : Ff7BattleSearchScopeEffect.SecondSpriteFrames;
                if (sprite.Age + 1 < count)
                {
                    return sprite with { Age = sprite.Age + 1 };
                }
                return sprite.Stage == 0 ? sprite with { Stage = 1, Age = 0 } : null;
            case Ff7BattlePrimarySilkGroup:
            case Ff7BattlePrimarySilkController:
            case Ff7BattlePrimarySilkLines:
            case Ff7BattlePrimarySilkSprite:
            case Ff7BattlePrimarySilkStrand:
                return ExecuteSilk(callback, pass);
            case Ff7BattlePrimaryTargetGroup:
            case Ff7BattlePrimaryCureController:
            case Ff7BattlePrimaryCureParticle:
            case Ff7BattlePrimaryBoltController:
            case Ff7BattlePrimaryBoltSpark:
            case Ff7BattlePrimaryDestroyedController:
            case Ff7BattlePrimaryDestroyedSprite:
                return ExecuteParticles(callback, pass);
            case Ff7BattlePrimaryFireController:
            case Ff7BattlePrimaryFireSprite:
            case Ff7BattlePrimaryIceInitializer:
            case Ff7BattlePrimaryIceMesh:
                return ExecuteFireIce(callback, pass);
            default:
                throw new NotSupportedException("FFVII primary callback has no admitted executor.");
        }
    }

    private static short Length(Ff7BattleBraverPoint from, Ff7BattleBraverPoint to)
    {
        int x = (short)(to.X - from.X);
        int y = (short)(to.Y - from.Y);
        int z = (short)(to.Z - from.Z);
        return (short)(int)Math.Sqrt(x * x + y * y + z * z);
    }

    private sealed partial class PrimaryPass
    {
        private readonly Ff7BattlePrimaryState previous;
        public readonly Ff7BattlePrimaryCallback?[] Slots;
        public Ff7BattleOutputBuffer<Ff7BattlePrimaryDraw> Draws;
        public Ff7BattleOutputBuffer<Ff7BattlePrimaryHitmark> Hitmarks;
        public Ff7BattleOutputBuffer<Ff7BattlePrimaryReactionReceipt> TargetReactions;
        public readonly Ff7BattlePrimaryContext? Context;
        public int Cursor;
        public int CurrentOwner;
        public Ff7BattleActionTitle? ActionTitle;
        public Ff7BattleBubblePool Bubbles;
        public Ff7BattleSearchScopeBasis? BeamGunBasis;
        public readonly WavePass Wave;
        public Ff7BattleEnergyBallGlobals EnergyBallGlobals;
        public Ff7BattleOutputBuffer<Ff7BattlePrimaryPositionedSound> PositionedSounds;
        public Ff7BattleOutputBuffer<Ff7BattleSecondaryCallback> SecondaryCallbacks;
        public Ff7BattleOutputBuffer<Ff7BattlePrimarySoundRelease> SoundReleases;
        public short CameraFocusYDelta;
        public ushort ImpactTargets;
        public short SearchScopeCounter;
        public byte StageRed;
        public byte StageGreen;
        public byte StageBlue;
        public short StageTransparency;
        public Ff7BattleSilkLinePool SilkLines;
        public int Tick => previous.Tick + 1;

        public PrimaryPass(Ff7BattlePrimaryState state, Ff7BattlePrimaryContext? context)
        {
            ArgumentNullException.ThrowIfNull(state);
            if (state.Slots.Count != Capacity)
            {
                throw new InvalidDataException("FFVII primary continuation requires exactly 100 native slots.");
            }
            previous = state;
            Slots = state.Slots.ToArray();
            Context = context;
            SearchScopeCounter = state.SearchScopeCounter;
            StageRed = state.StageRed;
            StageGreen = state.StageGreen;
            StageBlue = state.StageBlue;
            StageTransparency = state.StageTransparency;
            SilkLines = state.SilkLines;
            Wave = new(state.WaveGlobals);
            EnergyBallGlobals = state.EnergyBallGlobals;
            Bubbles = state.Bubbles;
            BeamGunBasis = state.BeamGunBasis;
        }

        public int Allocate(Ff7BattlePrimaryCallback callback)
        {
            for (int index = Cursor; index < Capacity; index++)
            {
                if (Slots[index] is null)
                {
                    Slots[index] = callback;
                    return index;
                }
            }
            throw new InvalidOperationException("FFVII primary callback pool exhausted its remaining native slots.");
        }

        public void Emit(Ff7BattlePrimaryDraw draw)
        {
            // Producers transfer a fresh packet to this pass. Never mutate a published snapshot.
            draw.Bind(Cursor, CurrentOwner);
            Draws.Add(draw);
        }

        public void ReleaseSound(ushort sound, int queueBank)
        {
            SoundReleases.Add(new(sound, queueBank));
        }

        public void Contact(int target)
        {
            ImpactTargets |= (ushort)(1 << target);
            TargetReactions.Add(new(target, true));
        }

        public void ContactMask(ushort targets)
        {
            for (int target = 0; target < 10; target++)
            {
                if ((targets & (1 << target)) != 0)
                {
                    Contact(target);
                }
            }
        }

        public void FadeTo(int target, int duration)
        {
            if (Slots.Any(callback => callback is Ff7BattlePrimaryStageFade))
            {
                return;
            }
            Ff7BattleStageFadeState fade = Ff7BattleStageFade.FadeTo(new(StageRed, StageGreen, StageBlue, StageTransparency), target, duration);
            Allocate(new Ff7BattlePrimaryStageFade(fade.Ramp!) { Owner = -1 });
        }

        public Ff7BattlePrimaryState Finish(int tick, bool preserveReceipts = false)
        {
            return previous with
            {
                Slots = Slots,
                BeamGunBasis = BeamGunBasis,
                Bubbles = Bubbles,
                WaveGlobals = Wave.Globals,
                EnergyBallGlobals = EnergyBallGlobals,
                PositionedSounds = PositionedSounds.Finish(previous.PositionedSounds, preserveReceipts),
                WaveSparks = Wave.Sparks.Finish(previous.WaveSparks, preserveReceipts),
                SecondaryCallbacks = SecondaryCallbacks.Finish(previous.SecondaryCallbacks, preserveReceipts),
                CameraFocusYDelta = preserveReceipts ? previous.CameraFocusYDelta : CameraFocusYDelta,
                Tick = tick,
                Draws = Draws.Finish(previous.Draws, preserveReceipts),
                SoundIds = preserveReceipts ? previous.SoundIds : [],
                SoundReleases = SoundReleases.Finish(previous.SoundReleases, preserveReceipts),
                Hitmarks = Hitmarks.Finish(previous.Hitmarks, preserveReceipts),
                TargetReactions = TargetReactions.Finish(previous.TargetReactions, preserveReceipts),
                ActionTitle = ActionTitle ?? (preserveReceipts ? previous.ActionTitle : null),
                ImpactTargets = preserveReceipts ? previous.ImpactTargets : ImpactTargets,
                SearchScopeCounter = SearchScopeCounter,
                StageRed = StageRed,
                StageGreen = StageGreen,
                StageBlue = StageBlue,
                StageTransparency = StageTransparency,
                SilkLines = SilkLines,
                ActorWrites = ActorWrites.Finish(previous.ActorWrites, preserveReceipts),
                ActorSounds = ActorSounds.Finish(previous.ActorSounds, preserveReceipts),
                BossDeathShakes = BossDeathShakes.Finish(previous.BossDeathShakes, preserveReceipts)
            };
        }
    }
}
