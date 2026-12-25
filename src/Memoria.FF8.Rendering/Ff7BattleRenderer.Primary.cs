using Memoria.FF7.Formats;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    // P state carries across groups of one mesh. A new effect starts from clean defaults.
    private readonly Ff7ModelMaterialState effectMaterial = new();

    private Ff7ModelMaterialState BeginEffectMaterial(bool cull = true)
    {
        effectMaterial.Reset(cull);
        return effectMaterial;
    }

    private void DrawPrimaryEffects(ITriangleRenderer renderer, Ff7BattlePrimaryState state, CameraView view)
    {
        for (int index = 0; index < state.Draws.Count; index++)
        {
            Ff7BattlePrimaryDraw draw = state.Draws[index];
            switch (draw)
            {
                case Ff7BattlePrimaryAqualungDraw aqualung:
                    DrawAqualung(renderer, aqualung, view);
                    break;
                case Ff7BattlePrimaryBadBreathDraw badBreath:
                    DrawBadBreath(renderer, badBreath, view);
                    break;
                case Ff7BattlePrimaryFlameThrowerDraw flameThrower:
                    DrawFlameThrower(renderer, flameThrower, view);
                    break;
                case Ff7BattlePrimaryBigGuardMeshDraw bigGuardMesh:
                    DrawBigGuardMesh(renderer, bigGuardMesh, view);
                    break;
                case Ff7BattlePrimaryBigGuardSparkDraw bigGuardSpark:
                    DrawBigGuardSpark(renderer, bigGuardSpark, view);
                    break;
                case Ff7BattlePrimaryTransformationDraw transformation:
                    DrawTransformation(renderer, transformation, view);
                    break;
                case Ff7BattlePrimaryElementalMeshDraw elementalMesh:
                    DrawElementalMesh(renderer, elementalMesh, view);
                    break;
                case Ff7BattlePrimaryBolt2SpriteDraw bolt2Sprite:
                    DrawBolt2Sprite(renderer, bolt2Sprite, view);
                    break;
                case Ff7BattlePrimaryProtectionDraw protection:
                    DrawProtection(renderer, protection, view);
                    break;
                case Ff7BattlePrimaryTimeMagicDraw timeMagic:
                    DrawTimeMagic(renderer, timeMagic, view);
                    break;
                case Ff7BattlePrimaryDispelDraw dispel:
                    DrawDispel(renderer, dispel, view);
                    break;
                case Ff7BattlePrimaryRecoveryDraw recovery:
                    DrawRecoveryMagic(renderer, recovery, view);
                    break;
                case Ff7BattlePrimaryStatusMeshDraw statusMesh:
                    DrawStatusMesh(renderer, statusMesh, view);
                    break;
                case Ff7BattlePrimarySleepelParticleDraw sleepelParticle:
                    DrawSleepelParticle(renderer, sleepelParticle, view);
                    break;
                case Ff7BattlePrimaryBerserkSpriteDraw berserkSprite:
                    DrawBerserkSprite(renderer, berserkSprite, view);
                    break;
                case Ff7BattlePrimaryTranquilizerDraw tranquilizer:
                    DrawTranquilizer(renderer, tranquilizer, view);
                    break;
                case Ff7BattlePrimaryDemiDraw demi:
                    DrawDemi(renderer, demi, view);
                    break;
                case Ff7BattlePrimaryDeathForceDraw deathForce:
                    DrawDeathForce(renderer, deathForce, view);
                    break;
                case Ff7BattlePrimaryReviveModelDraw reviveModel:
                    DrawReviveModel(renderer, reviveModel, view);
                    break;
                case Ff7BattlePrimaryReviveParticleDraw reviveParticle:
                    DrawReviveParticle(renderer, reviveParticle, view);
                    break;
                case Ff7BattlePrimaryQuakeDraw quake:
                    DrawQuake(renderer, quake, view);
                    break;
                case Ff7BattlePrimaryNeedlesMeshDraw needlesMesh:
                    DrawNeedlesMesh(renderer, needlesMesh, view);
                    break;
                case Ff7BattlePrimaryNeedlesSparkDraw needlesSpark:
                    DrawNeedlesSpark(renderer, needlesSpark, view);
                    break;
                case Ff7BattlePrimaryDrainDraw drain:
                    DrawDrain(renderer, drain, view);
                    break;
                case Ff7BattlePrimaryWindCloudDraw windCloud:
                    DrawWindCloud(renderer, windCloud, view);
                    break;
                case Ff7BattlePrimaryWindSpiralDraw windSpiral:
                    DrawWindSpiral(renderer, windSpiral, view);
                    break;
                case Ff7BattleElectromagMeshDraw electromagMesh:
                    DrawElectromagMesh(renderer, electromagMesh, view);
                    break;
                case Ff7BattleElectromagSpriteDraw electromagSprite:
                    DrawElectromagSprite(renderer, electromagSprite, view);
                    break;
                case Ff7BattlePrimaryLaserCannonBeamDraw laserCannonBeam:
                    DrawLaserCannonBeam(renderer, laserCannonBeam, view);
                    break;
                case Ff7BattlePrimaryLaserCannonImpactDraw laserCannonImpact:
                    DrawLaserCannonImpact(renderer, laserCannonImpact, view);
                    break;
                case Ff7BattleTailLaserMeshDraw tailLaserMesh:
                    DrawTailLaserMesh(renderer, tailLaserMesh, view);
                    break;
                case Ff7BattleTailLaserSpriteDraw tailLaserSprite:
                    DrawTailLaserSprite(renderer, tailLaserSprite.Sprite, view);
                    break;
                case Ff7BattlePrimaryBigBomberMeshDraw bomberMesh:
                    DrawBigBomberMesh(renderer, bomberMesh, view);
                    break;
                case Ff7BattlePrimaryBigBomberSpriteDraw bomberSprite:
                    DrawBigBomberSprite(renderer, bomberSprite, view);
                    break;
                case Ff7BattlePrimaryBeamGunMeshDraw shot:
                    DrawBeamGunMesh(renderer, shot, view);
                    break;
                case Ff7BattlePrimaryBeamGunSpriteDraw flash:
                    DrawBeamGunSprite(renderer, flash, view);
                    break;
                case Ff7BattlePrimaryBubbleSpriteDraw bubble:
                    DrawBubbleSprite(renderer, bubble, view);
                    break;
                case Ff7BattlePrimaryBubbleRibbonDraw ribbon:
                    DrawBubbleRibbon(renderer, ribbon, view);
                    break;
                case Ff7BattlePrimaryBubbleCloudDraw cloud:
                    DrawBubbleCloud(renderer, cloud, view);
                    break;
                case Ff7BattlePrimaryEnergyBallMeshDraw energyBallMesh:
                    DrawEnergyBallMesh(renderer, energyBallMesh, view);
                    break;
                case Ff7BattlePrimaryEnergyBallSpriteDraw energyBallSprite:
                    DrawEnergyBallSprite(renderer, energyBallSprite, view);
                    break;
                case Ff7BattlePrimaryWaveMeshDraw waveMesh:
                    DrawWaveMesh(renderer, waveMesh, view);
                    break;
                case Ff7BattlePrimaryWaveSpriteDraw waveSprite:
                    DrawWaveSprite(renderer, waveSprite, view);
                    break;
                case Ff7BattlePrimaryResourceProjectileDraw projectile:
                    DrawResourceProjectile(renderer, projectile, view);
                    break;
                case Ff7BattlePrimaryRocketDraw rocket:
                    DrawRockets(renderer, rocket.State, view);
                    break;
                case Ff7BattlePrimarySmogSpriteDraw smogSprite:
                    DrawSmog(renderer, new(smogSprite.Frame, [], [smogSprite.Sprite]), view);
                    break;
                case Ff7BattlePrimarySmogCloudDraw smogCloud:
                    DrawSmog(renderer, new(smogCloud.Frame + 12, [new(smogCloud.Target, Cloud: smogCloud.Position)], []), view);
                    break;
                case Ff7BattlePrimarySmokeShotDraw smokeShot:
                    DrawSmokeShot(renderer, new(smokeShot.Frame, [], [smokeShot.Sprite]), view);
                    break;
                case Ff7BattlePrimaryBigShotDraw bigShot:
                    DrawBigShot(renderer, bigShot.State, view);
                    break;
                case Ff7BattlePrimaryBeatRushDraw beatRush:
                    DrawBeatRush(renderer, beatRush.State, view);
                    break;
                case Ff7BattlePrimaryMindblowMeshDraw mindblowMesh:
                    DrawMindblowMesh(renderer, mindblowMesh, view);
                    break;
                case Ff7BattlePrimaryMindblowPulseDraw mindblowPulse:
                    DrawScreenPulse(renderer, mindblowPulse.Brightness, mindblowPulse.Brightness, mindblowPulse.Brightness, view);
                    break;
                case Ff7BattlePrimaryMindblowParticleDraw mindblowParticle:
                    DrawMindblowParticle(renderer, mindblowParticle, view);
                    break;
                case Ff7BattlePrimaryCrossSlashDraw crossSlash:
                    DrawCrossSlash(renderer, crossSlash, view);
                    break;
                case Ff7BattlePrimaryBraverDraw braver:
                    DrawBraver(renderer, braver.State, view);
                    break;
                case Ff7BattlePrimaryScopeMeshDraw mesh:
                    DrawSearchScopeMesh(renderer, mesh.Source, mesh.Basis, mesh.Mesh, view);
                    break;
                case Ff7BattlePrimaryScopeSpriteDraw sprite:
                    DrawSearchScopeSprite(renderer, sprite.Position, sprite.Stage, sprite.Frame, view);
                    break;
                case Ff7BattlePrimarySilkLineDraw line:
                    DrawSilkLine(renderer, line, view);
                    break;
                case Ff7BattlePrimarySilkSpriteDraw silkSprite:
                    DrawSilkSprite(renderer, silkSprite, view);
                    break;
                case Ff7BattlePrimaryCureDraw cure:
                    DrawCureParticle(renderer, cure.Kind, cure.Particle, view);
                    break;
                case Ff7BattlePrimaryBoltStrikeDraw boltStrike:
                    DrawBoltStrike(renderer, boltStrike.Strike, boltStrike.Frame, view);
                    break;
                case Ff7BattlePrimaryBoltSparkDraw boltSpark:
                    DrawBoltSpark(renderer, boltSpark.Spark, view);
                    break;
                case Ff7BattlePrimaryDestroyedSpriteDraw destroyedSprite:
                    DrawDestroyedSprite(renderer, destroyedSprite.Sprite, destroyedSprite.Frame, view);
                    break;
                case Ff7BattlePrimaryDestroyedPulseDraw pulse:
                    DrawDestroyedPulse(renderer, pulse.Blue, view);
                    break;
                case Ff7BattlePrimaryFireDraw fire:
                    DrawFireSprite(renderer, fire.Sprite, view);
                    break;
                case Ff7BattlePrimaryIceDraw ice:
                    DrawIceCrystal(renderer, ice.Crystal, ice.Frame, view);
                    break;
                default:
                    throw new NotSupportedException("FFVII primary packet has no admitted renderer.");
            }
        }
    }
}
