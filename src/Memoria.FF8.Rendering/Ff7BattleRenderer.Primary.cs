using System.Numerics;
using Memoria.FF7.Formats;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private static TriangleVertex ProjectLineVertex(CameraView view, Vector3 point, Vector4 color)
    {
        CameraSpaceScreenVertex projected = CameraSpaceTriangleSubmission.Project(new(point, Vector2.Zero, color), view.Width, view.Height, view.Focal);
        return new(projected.Position, projected.ReciprocalZ, projected.ReciprocalZ, Vector2.Zero, color);
    }

    private static Ff7BattleBillboardRenderer.Axes SpriteAxes(CameraView view, in Matrix4x4 matrix)
    {
        return new(view.TransformDirection(new(matrix.M11, matrix.M12, matrix.M13)), view.TransformDirection(new(matrix.M21, matrix.M22, matrix.M23)));
    }

    private static Ff7BattleBillboardRenderer.Axes? SpriteRoll(int roll)
    {
        if (roll == 0)
        {
            return null;
        }
        (short cosine, short sine) = Ff7BattlePrimaryEffects.LimitSpriteTilt((short)roll);
        return new(new Vector3(cosine, -sine, 0) / 4096, new Vector3(-sine, -cosine, 0) / 4096);
    }

    private static Matrix4x4 CameraFacingBasis(CameraView view)
    {
        return new(view.Right.X, view.Right.Y, view.Right.Z, 0, -view.Up.X, -view.Up.Y, -view.Up.Z, 0, view.Forward.X, view.Forward.Y, view.Forward.Z, 0, 0, 0, 0, 1);
    }

    // P state carries across groups of one mesh. A new effect starts from clean defaults.
    private readonly Ff7ModelMaterialState effectMaterial = new();

    private Ff7ModelMaterialState BeginEffectMaterial(bool cull = true)
    {
        effectMaterial.Reset(cull);
        return effectMaterial;
    }

    private void DrawPrimaryEffects(ITriangleRenderer renderer, Ff7BattlePrimaryState state, CameraView view, Ff7BattleProjectileBlend? projectileBlend)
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
                case Ff7BattlePrimaryGreensDraw greens:
                    DrawGreens(renderer, greens, view);
                    break;
                case Ff7BattlePrimaryConfusionDraw confusion:
                    DrawConfusion(renderer, confusion, view);
                    break;
                case Ff7BattlePrimaryLife2MeshDraw life2Mesh:
                    DrawLife2Mesh(renderer, life2Mesh, view);
                    break;
                case Ff7BattlePrimaryLife2SparkDraw life2Spark:
                    DrawLife2Spark(renderer, life2Spark, view);
                    break;
                case Ff7BattlePrimaryQuakeLayerDraw quakeLayer:
                    DrawQuakeLayer(renderer, quakeLayer, view);
                    break;
                case Ff7BattlePrimaryItemMistDraw itemMist:
                    DrawItemMist(renderer, itemMist, view);
                    break;
                case Ff7BattlePrimaryDeathMagicDraw deathMagic:
                    DrawDeathMagic(renderer, deathMagic, view);
                    break;
                case Ff7BattlePrimaryBolt3MeshDraw bolt3Mesh:
                    DrawBolt3Mesh(renderer, bolt3Mesh, view);
                    break;
                case Ff7BattlePrimaryBolt3SpriteDraw bolt3Sprite:
                    DrawBolt3Sprite(renderer, bolt3Sprite, view);
                    break;
                case Ff7BattlePrimaryBioSpriteDraw bioSprite:
                    DrawBioSprite(renderer, bioSprite, view);
                    break;
                case Ff7BattlePrimaryBioGridDraw bioGrid:
                    DrawBioGrid(renderer, bioGrid, view);
                    break;
                case Ff7BattlePrimaryBioModelDraw bioModel:
                    DrawBioModel(renderer, bioModel, view);
                    break;
                case Ff7BattlePrimaryDeathSentenceDraw deathSentence:
                    DrawDeathSentence(renderer, deathSentence, view);
                    break;
                case Ff7BattlePrimaryBreakDraw petrification:
                    DrawBreak(renderer, petrification, view);
                    break;
                case Ff7BattlePrimaryFire3MeshDraw fire3Mesh:
                    DrawFire3Mesh(renderer, fire3Mesh, view);
                    break;
                case Ff7BattlePrimaryFire3LightDraw fire3Light:
                    DrawFire3Light(renderer, fire3Light, view);
                    break;
                case Ff7BattlePrimaryChocobuckleDraw chocobuckle:
                    DrawChocobuckle(renderer, chocobuckle, view);
                    break;
                case Ff7BattlePrimaryLevel5DeathDraw level5Death:
                    DrawLevel5Death(renderer, level5Death, view);
                    break;
                case Ff7BattlePrimaryGravityDraw gravity:
                    DrawGreaterDemi(renderer, gravity, view);
                    break;
                case Ff7BattlePrimaryIce3ModelDraw ice3Model:
                    DrawIce3Model(renderer, ice3Model, view);
                    break;
                case Ff7BattlePrimaryIce3ShardsDraw ice3Shards:
                    DrawIce3Shards(renderer, ice3Shards, view);
                    break;
                case Ff7BattlePrimaryIce3CloudDraw ice3Cloud:
                    DrawIce3Cloud(renderer, ice3Cloud, view);
                    break;
                case Ff7BattlePrimaryMagicHammerDraw magicHammer:
                    DrawMagicHammer(renderer, magicHammer, view);
                    break;
                case Ff7BattlePrimaryBarrageDraw barrage:
                    DrawBarrage(renderer, barrage, view);
                    break;
                case Ff7BattlePrimaryAreaDemiDraw areaDemi:
                    DrawAreaDemi(renderer, areaDemi, view);
                    break;
                case Ff7BattlePrimaryFrogSongDraw frogSong:
                    DrawFrogSong(renderer, frogSong, view);
                    break;
                case Ff7BattlePrimaryIce3LensDraw ice3Lens:
                    DrawIce3Lens(renderer, ice3Lens, view);
                    break;
                case Ff7BattlePrimaryIce3BurstDraw ice3Burst:
                    DrawIce3Burst(renderer, ice3Burst, view);
                    break;
                case Ff7BattlePrimaryIce3SmokeDraw ice3Smoke:
                    DrawIce3Smoke(renderer, ice3Smoke, view);
                    break;
                case Ff7BattlePrimaryShieldDraw shield:
                    DrawShield(renderer, shield, view);
                    break;
                case Ff7BattlePrimaryLevel4SuicideDraw level4Suicide:
                    DrawLevel4Suicide(renderer, level4Suicide, view);
                    break;
                case Ff7BattlePrimaryFreezeMeshDraw freezeMesh:
                    DrawFreezeMesh(renderer, freezeMesh, view);
                    break;
                case Ff7BattlePrimaryFreezeSpriteDraw freezeSprite:
                    DrawFreezeSprite(renderer, freezeSprite, view);
                    break;
                case Ff7BattlePrimaryFlareDraw flare:
                    DrawFlare(renderer, flare, view);
                    break;
                case Ff7BattlePrimaryFullCureModelDraw fullCureModel:
                    DrawFullCureModel(renderer, fullCureModel, view);
                    break;
                case Ff7BattlePrimaryFullCureLightDraw fullCureLight:
                    DrawFullCureLight(renderer, fullCureLight, view);
                    break;
                case Ff7BattlePrimaryUltimaDraw ultima:
                    DrawUltima(renderer, ultima, view);
                    break;
                case Ff7BattlePrimaryRemoveDraw remove:
                    DrawRemove(renderer, remove, view);
                    break;
                case Ff7BattlePrimaryCometMeshDraw cometMesh:
                    DrawCometMesh(renderer, cometMesh, view);
                    break;
                case Ff7BattlePrimaryCometSparkDraw cometSpark:
                    DrawCometSpark(renderer, cometSpark, view);
                    break;
                case Ff7BattlePrimaryCometExplosionDraw cometExplosion:
                    DrawCometExplosion(renderer, cometExplosion, view);
                    break;
                case Ff7BattlePrimaryTornadoDraw tornado:
                    DrawTornado(renderer, tornado, view);
                    break;
                case Ff7BattlePrimaryEscapeDraw escape:
                    DrawEscape(renderer, escape, view);
                    break;
                case Ff7BattlePrimaryNapalmMeshDraw napalmMesh:
                    DrawNapalmMesh(renderer, napalmMesh, view);
                    break;
                case Ff7BattlePrimaryNapalmSpriteDraw napalmSprite:
                    DrawNapalmSprite(renderer, napalmSprite, view);
                    break;
                case Ff7BattlePrimaryTrineDraw trine:
                    DrawTrine(renderer, trine, view);
                    break;
                case Ff7BattlePrimaryDragonForceDraw dragonForce:
                    DrawDragonForce(renderer, dragonForce, view);
                    break;
                case Ff7BattlePrimaryMagicBreathDraw magicBreath:
                    DrawMagicBreath(renderer, magicBreath, view);
                    break;
                case Ff7BattlePrimaryShadowFlareDraw shadowFlare:
                    DrawShadowFlare(renderer, shadowFlare, view);
                    break;
                case Ff7BattlePrimaryDragonFangMeshDraw dragonFangMesh:
                    DrawDragonFangMesh(renderer, dragonFangMesh, view);
                    break;
                case Ff7BattlePrimaryDragonFangSpriteDraw dragonFangSprite:
                    DrawDragonFangSprite(renderer, dragonFangSprite, view);
                    break;
                case Ff7BattlePrimaryHomingDraw homing:
                    DrawHoming(renderer, homing, view);
                    break;
                case Ff7BattlePrimaryQuestionMarksModelDraw questionMarksModel:
                    DrawQuestionMarks(renderer, questionMarksModel, view);
                    break;
                case Ff7BattlePrimaryQuestionMarksSparkDraw questionMarksSpark:
                    DrawQuestionMarks(renderer, questionMarksSpark, view);
                    break;
                case Ff7BattlePrimaryBetaDraw beta:
                    DrawBeta(renderer, beta, view);
                    break;
                case Ff7BattlePrimaryPandoraModelDraw pandoraModel:
                    DrawPandoraModel(renderer, pandoraModel, view);
                    break;
                case Ff7BattlePrimaryPandoraLinesDraw pandoraLines:
                    DrawPandoraLines(renderer, pandoraLines, view);
                    break;
                case Ff7BattlePrimaryPandoraShatterDraw pandoraShatter:
                    DrawPandoraShatter(renderer, pandoraShatter, view);
                    break;
                case Ff7BattlePrimaryFireballMeshDraw fireballMesh:
                    DrawFireballMesh(renderer, fireballMesh, view);
                    break;
                case Ff7BattlePrimaryFireballSpriteDraw fireballSprite:
                    DrawFireballSprite(renderer, fireballSprite, view);
                    break;
                case Ff7BattlePrimaryLightShellDraw lightShell:
                    DrawLightShell(renderer, lightShell, view);
                    break;
                case Ff7BattlePrimaryGoblinPunchSpriteDraw goblinSprite:
                    DrawGoblinPunch(renderer, goblinSprite, view);
                    break;
                case Ff7BattlePrimaryGoblinPunchLinesDraw goblinLines:
                    DrawGoblinPunch(renderer, goblinLines, view);
                    break;
                case Ff7BattlePrimaryStigmaSpriteDraw stigmaSprite:
                    DrawStigmaSprite(renderer, stigmaSprite, view);
                    break;
                case Ff7BattlePrimaryStigmaModelDraw stigmaModel:
                    DrawStigmaModel(renderer, stigmaModel, view);
                    break;
                case Ff7BattlePrimaryFlyingSickleModelDraw flyingSickleModel:
                    DrawFlyingSickle(renderer, flyingSickleModel, view);
                    break;
                case Ff7BattlePrimaryFlyingSickleSpriteDraw flyingSickleSprite:
                    DrawFlyingSickle(renderer, flyingSickleSprite, view);
                    break;
                case Ff7BattlePrimarySelfDestructDraw selfDestruct:
                    DrawSelfDestruct(renderer, selfDestruct, view);
                    break;
                case Ff7BattlePrimaryColdBreathDraw coldBreath:
                    DrawColdBreath(renderer, coldBreath, view);
                    break;
                case Ff7BattlePrimaryPoisonBreathDraw poisonBreath:
                    DrawPoisonBreath(renderer, poisonBreath, view);
                    break;
                case Ff7BattlePrimaryFascinationModelDraw fascinationModel:
                    DrawFascination(renderer, fascinationModel, view);
                    break;
                case Ff7BattlePrimaryFascinationSpriteDraw fascinationSprite:
                    DrawFascination(renderer, fascinationSprite, view);
                    break;
                case Ff7BattlePrimaryThunderModelDraw thunderModel:
                    DrawThunderModel(renderer, thunderModel, view);
                    break;
                case Ff7BattlePrimaryBigWaveDraw bigWave:
                    DrawBigWave(renderer, bigWave, view);
                    break;
                case Ff7BattlePrimaryEyeFlashDraw eyeFlash:
                    DrawEyeFlash(renderer, eyeFlash, view);
                    break;
                case Ff7BattlePrimaryJammerModelDraw jammerModel:
                    DrawJammerModel(renderer, jammerModel, view);
                    break;
                case Ff7BattlePrimaryJammerSpriteDraw jammerSprite:
                    DrawJammerSprite(renderer, jammerSprite, view);
                    break;
                case Ff7BattlePrimaryGrandSparkModelDraw grandSparkModel:
                    DrawGrandSpark(renderer, grandSparkModel, view);
                    break;
                case Ff7BattlePrimaryGrandSparkSpriteDraw grandSparkSprite:
                    DrawGrandSpark(renderer, grandSparkSprite, view);
                    break;
                case Ff7BattlePrimaryGrandSparkFlashDraw grandSparkFlash:
                    DrawGrandSpark(renderer, grandSparkFlash, view);
                    break;
                case Ff7BattlePrimaryPollenDraw pollen:
                    DrawPollen(renderer, pollen, view);
                    break;
                case Ff7BattlePrimarySandgunDraw sandgun:
                    DrawSandgun(renderer, sandgun, view);
                    break;
                case Ff7BattlePrimarySmokeBulletSpriteDraw smokeBulletSprite:
                    DrawSmokeBullet(renderer, smokeBulletSprite, view);
                    break;
                case Ff7BattlePrimarySmokeBulletCloudDraw smokeBulletCloud:
                    DrawSmokeBullet(renderer, smokeBulletCloud, view);
                    break;
                case Ff7BattlePrimaryUltrasoundDraw ultrasound:
                    DrawUltrasound(renderer, ultrasound, view);
                    break;
                case Ff7BattlePrimaryUltimaBeamModelDraw ultimaBeamModel:
                    DrawUltimaBeamModel(renderer, ultimaBeamModel, view);
                    break;
                case Ff7BattlePrimaryUltimaBeamSpriteDraw ultimaBeamSprite:
                    DrawUltimaBeamSprite(renderer, ultimaBeamSprite, view);
                    break;
                case Ff7BattlePrimaryUltimaBeamFlashDraw ultimaBeamFlash:
                    DrawUltimaBeamFlash(renderer, ultimaBeamFlash, view);
                    break;
                case Ff7BattlePrimaryPetrifiedFrogModelDraw petrifiedFrogModel:
                    DrawPetrifiedFrog(renderer, petrifiedFrogModel, view);
                    break;
                case Ff7BattlePrimaryPetrifiedFrogSpriteDraw petrifiedFrogSprite:
                    DrawPetrifiedFrog(renderer, petrifiedFrogSprite, view);
                    break;
                case Ff7BattlePrimarySouthernCrossDraw southernCross:
                    DrawSouthernCross(renderer, southernCross, view);
                    break;
                case Ff7BattlePrimaryHarrierModelDraw harrierModel:
                    DrawHarrier(renderer, harrierModel, view);
                    break;
                case Ff7BattlePrimaryHarrierSpriteDraw harrierSprite:
                    DrawHarrier(renderer, harrierSprite, view);
                    break;
                case Ff7BattlePrimaryHarrierLaunchDraw harrierLaunch:
                    DrawHarrier(renderer, harrierLaunch, view);
                    break;
                case Ff7BattlePrimaryAutumnLeavesDraw autumnLeaves:
                    DrawAutumnLeaves(renderer, autumnLeaves, view);
                    break;
                case Ff7BattlePrimaryEruptionDraw eruption:
                    DrawEruption(renderer, eruption, view);
                    break;
                case Ff7BattlePrimaryGrudgeDraw grudge:
                    DrawGrudge(renderer, grudge, view);
                    break;
                case Ff7BattlePrimaryBadMouthDraw badMouth:
                    DrawBadMouth(renderer, badMouth, view);
                    break;
                case Ff7BattlePrimaryStoneStareModelDraw stoneStareModel:
                    DrawStoneStareModel(renderer, stoneStareModel, view);
                    break;
                case Ff7BattlePrimaryStoneStareSpriteDraw stoneStareSprite:
                    DrawStoneStareSprite(renderer, stoneStareSprite, view);
                    break;
                case Ff7BattlePrimaryStoneStareFractureDraw stoneStareFracture:
                    DrawStoneStareFracture(renderer, stoneStareFracture, view);
                    break;
                case Ff7BattlePrimaryGoldCoinDraw goldCoin:
                    DrawGeyser(renderer, goldCoin, view);
                    break;
                case Ff7BattlePrimaryGeyserFlashDraw geyserFlash:
                    DrawGeyser(renderer, geyserFlash, view);
                    break;
                case Ff7BattlePrimaryRockTossDraw rockToss:
                    DrawRockToss(renderer, rockToss, view);
                    break;
                case Ff7BattlePrimaryWaterGunModelDraw waterGunModel:
                    DrawWaterGunModel(renderer, waterGunModel, view);
                    break;
                case Ff7BattlePrimaryWaterGunSpriteDraw waterGunSprite:
                    DrawWaterGunSprite(renderer, waterGunSprite, view);
                    break;
                case Ff7BattlePrimaryWLaserDraw wLaser:
                    DrawWLaser(renderer, wLaser, view);
                    break;
                case Ff7BattlePrimaryAero3Draw aero3:
                    DrawAero3(renderer, aero3, view);
                    break;
                case Ff7BattlePrimaryWaterballDraw waterball:
                    DrawWaterball(renderer, waterball, view);
                    break;
                case Ff7BattlePrimaryFrozenModelDraw frozenModel:
                    DrawFrozenModel(renderer, frozenModel, view);
                    break;
                case Ff7BattlePrimaryFrozenSpriteDraw frozenSprite:
                    DrawFrozenSprite(renderer, frozenSprite, view);
                    break;
                case Ff7BattlePrimaryFrozenShellDraw frozenShell:
                    DrawFrozenShell(renderer, frozenShell, view);
                    break;
                case Ff7BattlePrimaryVacuumDraw vacuum:
                    DrawVacuum(renderer, vacuum, view);
                    break;
                case Ff7BattlePrimaryScatterBeamModelDraw scatterBeamModel:
                    DrawScatterBeamModel(renderer, scatterBeamModel, view);
                    break;
                case Ff7BattlePrimaryScatterBeamSpriteDraw scatterBeamSprite:
                    DrawScatterBeamSprite(renderer, scatterBeamSprite, view);
                    break;
                case Ff7BattlePrimaryRefuseModelDraw refuseModel:
                    DrawRefuseModel(renderer, refuseModel, view);
                    break;
                case Ff7BattlePrimaryRefuseSpriteDraw refuseSprite:
                    DrawRefuseSprite(renderer, refuseSprite, view);
                    break;
                case Ff7BattlePrimaryTriangleAttackModelDraw triangleAttackModel:
                    DrawTriangleAttack(renderer, triangleAttackModel, view);
                    break;
                case Ff7BattlePrimaryTriangleAttackSpriteDraw triangleAttackSprite:
                    DrawTriangleAttack(renderer, triangleAttackSprite, view);
                    break;
                case Ff7BattlePrimaryBombBlastDraw bombBlast:
                    DrawBombBlast(renderer, bombBlast, view);
                    break;
                case Ff7BattlePrimaryCardSuitModelDraw cardSuitModel:
                    DrawCardSuit(renderer, cardSuitModel, view);
                    break;
                case Ff7BattlePrimaryCardSuitSpriteDraw cardSuitSprite:
                    DrawCardSuit(renderer, cardSuitSprite, view);
                    break;
                case Ff7BattlePrimaryCardModelDraw cardModel:
                    DrawCardModel(renderer, cardModel, view);
                    break;
                case Ff7BattlePrimaryTarotStarModelDraw tarotStarModel:
                    DrawTarotStarModel(renderer, tarotStarModel, view);
                    break;
                case Ff7BattlePrimaryTarotStarSpriteDraw tarotStarSprite:
                    DrawTarotStarSprite(renderer, tarotStarSprite, view);
                    break;
                case Ff7BattlePrimaryShieldThrowDraw shieldThrow:
                    DrawShieldThrow(renderer, shieldThrow, view);
                    break;
                case Ff7BattlePrimaryIcicleDropDraw icicleDrop:
                    DrawIcicleDrop(renderer, icicleDrop, view);
                    break;
                case Ff7BattlePrimaryEmeraldLaserModelDraw emeraldLaserModel:
                    DrawEmeraldLaserModel(renderer, emeraldLaserModel, view);
                    break;
                case Ff7BattlePrimaryEmeraldLaserSpriteDraw emeraldLaserSprite:
                    DrawEmeraldLaserSprite(renderer, emeraldLaserSprite, view);
                    break;
                case Ff7BattlePrimaryShotSpriteDraw shotSprite:
                    DrawShot(renderer, shotSprite, view);
                    break;
                case Ff7BattlePrimaryShotModelDraw shotModel:
                    DrawShot(renderer, shotModel, view);
                    break;
                case Ff7BattlePrimaryFallingRocksDraw fallingRocks:
                    DrawFallingRocks(renderer, fallingRocks, view);
                    break;
                case Ff7BattlePrimaryCrawlerBreathDraw crawlerBreath:
                    DrawCrawlerBreath(renderer, crawlerBreath, view);
                    break;
                case Ff7BattlePrimaryEmeraldBeamModelDraw emeraldBeamModel:
                    DrawEmeraldBeamModel(renderer, emeraldBeamModel, view);
                    break;
                case Ff7BattlePrimaryEmeraldBeamSpriteDraw emeraldBeamSprite:
                    DrawEmeraldBeamSprite(renderer, emeraldBeamSprite, view);
                    break;
                case Ff7BattlePrimaryAbnormalBreathDraw abnormalBreath:
                    DrawAbnormalBreath(renderer, abnormalBreath, view);
                    break;
                case Ff7BattlePrimaryShowerDraw shower:
                    DrawShower(renderer, shower, view);
                    break;
                case Ff7BattlePrimaryAireTamStormParticlesDraw aireTamStormParticles:
                    DrawAireTamStormParticles(renderer, aireTamStormParticles, view);
                    break;
                case Ff7BattlePrimaryAireTamStormStripDraw aireTamStormStrip:
                    DrawAireTamStormStrip(renderer, aireTamStormStrip, view);
                    break;
                case Ff7BattlePrimaryAireTamStormModelDraw aireTamStormModel:
                    DrawAireTamStormModel(renderer, aireTamStormModel, view);
                    break;
                case Ff7BattlePrimaryConfuMissileModelDraw confuMissileModel:
                    DrawConfuMissile(renderer, confuMissileModel, view);
                    break;
                case Ff7BattlePrimaryConfuMissileSpriteDraw confuMissileSprite:
                    DrawConfuMissile(renderer, confuMissileSprite, view);
                    break;
                case Ff7BattlePrimaryConfuMissileSparkDraw confuMissileSpark:
                    DrawConfuMissile(renderer, confuMissileSpark, view);
                    break;
                case Ff7BattlePrimaryDiamondFlashModelDraw diamondFlashModel:
                    DrawDiamondFlashModel(renderer, diamondFlashModel, view);
                    break;
                case Ff7BattlePrimaryDiamondFlashSpriteDraw diamondFlashSprite:
                    DrawDiamondFlashSprite(renderer, diamondFlashSprite, view);
                    break;
                case Ff7BattlePrimaryPeacockDraw peacock:
                    DrawPeacock(renderer, peacock, view);
                    break;
                case Ff7BattlePrimaryBlasterDraw blaster:
                    DrawBlaster(renderer, blaster, view);
                    break;
                case Ff7BattlePrimaryTimeDamageDraw timeDamage:
                    DrawTimeDamage(renderer, timeDamage, view);
                    break;
                case Ff7BattlePrimaryZeroSkyDraw:
                case Ff7BattlePrimaryKnightsSkyDraw:
                case Ff7BattlePrimaryKnightsFloorDraw:
                case Ff7BattlePrimaryPhoenixGroundDraw:
                case Ff7BattlePrimaryNeoBahamutTerrainDraw:
                    // Submitted with the arena below the actors.
                    break;
                case Ff7BattlePrimaryKjataGroundDraw:
                    // This surface replaces the floor beneath the actors.
                    break;
                case Ff7BattlePrimaryWhirlsandSurfaceDraw whirlsandSurface:
                    if (whirlsandSurface.Layer != 0)
                    {
                        DrawWhirlsandSurface(renderer, whirlsandSurface, view);
                    }
                    break;
                case Ff7BattlePrimaryWhirlsandDustDraw whirlsandDust:
                    DrawWhirlsandDust(renderer, whirlsandDust, view);
                    break;
                case Ff7BattlePrimaryWhirlsandShadowDraw whirlsandShadow:
                    DrawWhirlsandShadow(renderer, whirlsandShadow, view);
                    break;
                case Ff7BattlePrimaryStardustMarchDraw stardustMarch:
                    DrawStardustMarch(renderer, stardustMarch, view);
                    break;
                case Ff7BattlePrimaryTentaclesTerrainDraw:
                    // The deformed ground is submitted with the arena, before the actors.
                    break;
                case Ff7BattlePrimaryTentaclesActorDraw tentaclesActor:
                    DrawTentaclesActor(renderer, tentaclesActor, view);
                    break;
                case Ff7BattlePrimaryTentaclesSmokeDraw tentaclesSmoke:
                    DrawTentaclesSmoke(renderer, tentaclesSmoke, view);
                    break;
                case Ff7BattlePrimaryGlassFlashDraw glassFlash:
                    DrawGlassFlash(renderer, glassFlash, view);
                    break;
                case Ff7BattlePrimaryGlassFanDraw glassFan:
                    DrawGlassFan(renderer, glassFan, view);
                    break;
                case Ff7BattlePrimaryGlassBurstDraw glassBurst:
                    DrawGlassBurst(renderer, glassBurst, view);
                    break;
                case Ff7BattlePrimaryAtomicRayDraw atomicRay:
                    DrawAtomicRay(renderer, atomicRay, view);
                    break;
                case Ff7BattlePrimaryFinalDissolveModelDraw finalDissolveModel:
                    DrawFinalDissolveModel(renderer, finalDissolveModel, view);
                    break;
                case Ff7BattlePrimaryFinalDissolveFragmentsDraw finalDissolveFragments:
                    DrawFinalDissolveFragments(renderer, finalDissolveFragments, view);
                    break;
                case Ff7BattlePrimarySuperNovaIntroDraw superNovaIntro:
                    DrawSuperNovaIntro(renderer, superNovaIntro, view);
                    break;
                case Ff7BattlePrimarySuperNovaEarthDraw superNovaEarth:
                    DrawSuperNovaEarth(renderer, superNovaEarth, view);
                    break;
                case Ff7BattlePrimarySuperNovaPlanetDraw superNovaPlanet:
                    DrawSuperNovaPlanet(renderer, superNovaPlanet, view);
                    break;
                case Ff7BattlePrimarySuperNovaBurstDraw superNovaBurst:
                    DrawSuperNovaBurst(renderer, superNovaBurst, view);
                    break;
                case Ff7BattlePrimarySuperNovaSunDraw superNovaSun:
                    DrawSuperNovaSun(renderer, superNovaSun, view);
                    break;
                case Ff7BattlePrimaryCidJumpSpriteDraw cidJumpSprite:
                    DrawCidJumpSprite(renderer, cidJumpSprite, view);
                    break;
                case Ff7BattlePrimaryHealingWindDraw healingWind:
                    DrawHealingWind(renderer, healingWind, view);
                    break;
                case Ff7BattlePrimaryBarretDraw barret:
                    DrawBarret(renderer, barret, view);
                    break;
                case Ff7BattlePrimaryBigBrawlDraw bigBrawl:
                    DrawBigBrawl(renderer, bigBrawl, view);
                    break;
                case Ff7BattlePrimarySealEvilDraw sealEvil:
                    DrawSealEvil(renderer, sealEvil, view);
                    break;
                case Ff7BattlePrimaryClimhazzardSparkDraw climhazzardSpark:
                    DrawClimhazzardSpark(renderer, climhazzardSpark, view);
                    break;
                case Ff7BattlePrimaryClimhazzardSegmentDraw climhazzardSegment:
                    DrawClimhazzardSegment(renderer, climhazzardSegment, view);
                    break;
                case Ff7BattlePrimaryEarthBreathDraw earthBreath:
                    DrawEarthBreath(renderer, earthBreath, view);
                    break;
                case Ff7BattlePrimaryDragonDiveModelDraw dragonDiveModel:
                    DrawDragonDive(renderer, dragonDiveModel, view);
                    break;
                case Ff7BattlePrimaryDragonDiveSparkDraw dragonDiveSpark:
                    DrawDragonDive(renderer, dragonDiveSpark, view);
                    break;
                case Ff7BattlePrimaryFuryBrandDraw furyBrand:
                    DrawFuryBrand(renderer, furyBrand, view);
                    break;
                case Ff7BattlePrimaryHighwindModelDraw highwindModel:
                    DrawHighwind(renderer, highwindModel, view);
                    break;
                case Ff7BattlePrimaryHighwindSpriteDraw highwindSprite:
                    DrawHighwind(renderer, highwindSprite, view);
                    break;
                case Ff7BattlePrimaryPlanetProtectorDraw planetProtector:
                    DrawPlanetProtector(renderer, planetProtector, view);
                    break;
                case Ff7BattlePrimaryCidDragonBodyDraw cidDragonBody:
                    DrawCidDragon(renderer, cidDragonBody, view);
                    break;
                case Ff7BattlePrimaryCidDragonLightDraw cidDragonLight:
                    DrawCidDragon(renderer, cidDragonLight, view);
                    break;
                case Ff7BattlePrimaryCidDragonSpriteDraw cidDragonSprite:
                    DrawCidDragon(renderer, cidDragonSprite, view);
                    break;
                case Ff7BattlePrimaryBladeBeamDraw bladeBeam:
                    DrawBladeBeam(renderer, bladeBeam, view);
                    break;
                case Ff7BattlePrimarySatelliteBeamDraw satelliteBeam:
                    DrawSatelliteBeam(renderer, satelliteBeam, view);
                    break;
                case Ff7BattlePrimaryPulseOfLifeDraw pulseOfLife:
                    DrawPulseOfLife(renderer, pulseOfLife, view);
                    break;
                case Ff7BattlePrimaryDynamiteModelDraw dynamiteModel:
                    DrawDynamite(renderer, dynamiteModel, view);
                    break;
                case Ff7BattlePrimaryDynamiteFuseDraw dynamiteFuse:
                    DrawDynamite(renderer, dynamiteFuse, view);
                    break;
                case Ff7BattlePrimaryDynamiteFragmentDraw dynamiteFragment:
                    DrawDynamite(renderer, dynamiteFragment, view);
                    break;
                case Ff7BattlePrimaryHyperJumpModelDraw hyperJumpModel:
                    DrawHyperJump(renderer, hyperJumpModel, view);
                    break;
                case Ff7BattlePrimaryHyperJumpBurstDraw hyperJumpBurst:
                    DrawHyperJump(renderer, hyperJumpBurst, view);
                    break;
                case Ff7BattlePrimaryGreatGospelDraw greatGospel:
                    DrawGreatGospel(renderer, greatGospel, view);
                    break;
                case Ff7BattlePrimaryMeteorainDraw meteorain:
                    DrawMeteorain(renderer, meteorain, view);
                    break;
                case Ff7BattlePrimaryCatastropheDraw catastrophe:
                    DrawCatastrophe(renderer, catastrophe, view);
                    break;
                case Ff7BattlePrimaryTifaTrailDraw tifaTrail:
                    DrawTifa(renderer, tifaTrail, view);
                    break;
                case Ff7BattlePrimaryTifaSparkFieldDraw tifaSparkField:
                    DrawTifa(renderer, tifaSparkField, view);
                    break;
                case Ff7BattlePrimaryTifaArcDraw tifaArc:
                    DrawTifa(renderer, tifaArc, view);
                    break;
                case Ff7BattlePrimaryTifaWaveDraw tifaWave:
                    DrawTifa(renderer, tifaWave, view);
                    break;
                case Ff7BattlePrimaryTifaSpriteDraw tifaSprite:
                    DrawTifa(renderer, tifaSprite, view);
                    break;
                case Ff7BattlePrimaryTifaModelDraw tifaModel:
                    DrawTifa(renderer, tifaModel, view);
                    break;
                case Ff7BattlePrimaryStardustRayDraw stardustRay:
                    DrawStardustRay(renderer, stardustRay, view);
                    break;
                case Ff7BattlePrimarySledFangDraw sledFang:
                    DrawSledFang(renderer, sledFang, view);
                    break;
                case Ff7BattlePrimaryLunaticHighDraw lunaticHigh:
                    DrawLunaticHigh(renderer, lunaticHigh, view);
                    break;
                case Ff7BattlePrimaryHowlingMoonDraw howlingMoon:
                    DrawHowlingMoon(renderer, howlingMoon, view);
                    break;
                case Ff7BattlePrimaryTifaDolphinDraw tifaDolphin:
                    DrawTifa(renderer, tifaDolphin, view);
                    break;
                case Ff7BattlePrimaryEarthRaveDraw earthRave:
                    DrawEarthRave(renderer, earthRave, view);
                    break;
                case Ff7BattlePrimaryDiceDraw dice:
                    DrawDice(renderer, dice, view);
                    break;
                case Ff7BattlePrimaryFinishingTouchModelDraw finishingTouchModel:
                    DrawFinishingTouch(renderer, finishingTouchModel, view);
                    break;
                case Ff7BattlePrimaryFinishingTouchWindDraw finishingTouchWind:
                    DrawFinishingTouch(renderer, finishingTouchWind, view);
                    break;
                case Ff7BattlePrimaryFinishingTouchRocksDraw finishingTouchRocks:
                    DrawFinishingTouch(renderer, finishingTouchRocks, view);
                    break;
                case Ff7BattlePrimaryFinishingTouchDustDraw finishingTouchDust:
                    DrawFinishingTouch(renderer, finishingTouchDust, view);
                    break;
                case Ff7BattlePrimaryCosmoMemoryDraw cosmoMemory:
                    DrawCosmoMemory(renderer, cosmoMemory, view);
                    break;
                case Ff7BattlePrimaryToyBoxDraw toyBox:
                    DrawToyBox(renderer, toyBox, view);
                    break;
                case Ff7BattlePrimaryTifaChargeDraw tifaCharge:
                    DrawTifa(renderer, tifaCharge, view);
                    break;
                case Ff7BattlePrimaryTifaStreakDraw tifaStreak:
                    DrawTifa(renderer, tifaStreak, view);
                    break;
                case Ff7BattlePrimaryOmnislashModelDraw omnislashModel:
                    DrawOmnislash(renderer, omnislashModel, view);
                    break;
                case Ff7BattlePrimaryOmnislashLinesDraw omnislashLines:
                    DrawOmnislash(renderer, omnislashLines, view);
                    break;
                case Ff7BattlePrimaryOmnislashSpriteDraw omnislashSprite:
                    DrawOmnislash(renderer, omnislashSprite, view);
                    break;
                case Ff7BattlePrimaryOmnislashColumnDraw omnislashColumn:
                    DrawOmnislash(renderer, omnislashColumn, view);
                    break;
                case Ff7BattlePrimaryLuckyGirlDraw luckyGirl:
                    DrawLuckyGirl(renderer, luckyGirl, view);
                    break;
                case Ff7BattlePrimarySlotActorDraw slotActor:
                    DrawSlotActor(renderer, slotActor, view);
                    break;
                case Ff7BattlePrimaryShivaDraw shiva:
                    DrawShiva(renderer, shiva, view);
                    break;
                case Ff7BattlePrimaryShivaFlakesDraw shivaFlakes:
                    DrawShiva(renderer, shivaFlakes, view);
                    break;
                case Ff7BattlePrimaryShivaSparksDraw shivaSparks:
                    DrawShiva(renderer, shivaSparks, view);
                    break;
                case Ff7BattlePrimaryShivaShatterDraw shivaShatter:
                    DrawShiva(renderer, shivaShatter, view);
                    break;
                case Ff7BattlePrimaryBahamutModelDraw bahamutModel:
                    DrawBahamut(renderer, bahamutModel, view);
                    break;
                case Ff7BattlePrimaryBahamutSpriteDraw bahamutSprite:
                    DrawBahamut(renderer, bahamutSprite, view);
                    break;
                case Ff7BattlePrimaryBahamutRaysDraw bahamutRays:
                    DrawBahamut(renderer, bahamutRays, view);
                    break;
                case Ff7BattlePrimaryIfritDraw ifrit:
                    DrawIfrit(renderer, ifrit, view);
                    break;
                case Ff7BattlePrimaryIfritMeshDraw ifritMesh:
                    DrawIfrit(renderer, ifritMesh, view);
                    break;
                case Ff7BattlePrimaryIfritEmberDraw ifritEmber:
                    DrawIfrit(renderer, ifritEmber, view);
                    break;
                case Ff7BattlePrimaryIfritCaptureDraw ifritCapture:
                    DrawIfrit(renderer, ifritCapture, view);
                    break;
                case Ff7BattlePrimaryTitanDraw titan:
                    DrawTitan(renderer, titan, view);
                    break;
                case Ff7BattlePrimaryKjataDraw kjata:
                    DrawKjata(renderer, kjata, view);
                    break;
                case Ff7BattlePrimaryKjataFieldDraw kjataField:
                    DrawKjata(renderer, kjataField, view);
                    break;
                case Ff7BattlePrimaryRamuhDraw ramuh:
                    DrawRamuh(renderer, ramuh, view);
                    break;
                case Ff7BattlePrimaryOdinDraw odin:
                    DrawOdin(renderer, odin, view);
                    break;
                case Ff7BattlePrimaryKjataTrailDraw kjataTrail:
                    DrawKjata(renderer, kjataTrail, view);
                    break;
                case Ff7BattlePrimaryNeoBahamutDraw neoBahamut:
                    DrawNeoBahamut(renderer, neoBahamut, view);
                    break;
                case Ff7BattlePrimaryAlexanderDraw alexander:
                    DrawAlexander(renderer, alexander, view);
                    break;
                case Ff7BattlePrimaryAlexanderGroundDraw alexanderGround:
                    DrawAlexander(renderer, alexanderGround, view);
                    break;
                case Ff7BattlePrimaryAlexanderBeamDraw alexanderBeam:
                    DrawAlexander(renderer, alexanderBeam, view);
                    break;
                case Ff7BattlePrimaryGungnirDraw gungnir:
                    DrawGungnir(renderer, gungnir, view);
                    break;
                case Ff7BattlePrimaryHadesDraw hades:
                    DrawHades(renderer, hades, view);
                    break;
                case Ff7BattlePrimaryHadesSmokeDraw hadesSmoke:
                    DrawHades(renderer, hadesSmoke, view);
                    break;
                case Ff7BattlePrimaryHadesTrailDraw hadesTrail:
                    DrawHades(renderer, hadesTrail, view);
                    break;
                case Ff7BattlePrimaryPhoenixDraw phoenix:
                    DrawPhoenix(renderer, phoenix, view);
                    break;
                case Ff7BattlePrimaryPhoenixRibbonDraw phoenixRibbon:
                    DrawPhoenix(renderer, phoenixRibbon, view);
                    break;
                case Ff7BattlePrimaryLeviathanDraw leviathan:
                    DrawLeviathan(renderer, leviathan, view);
                    break;
                case Ff7BattlePrimaryTypoonDraw typoon:
                    DrawTypoon(renderer, typoon, view);
                    break;
                case Ff7BattlePrimaryTypoonFunnelDraw typoonFunnel:
                    DrawTypoon(renderer, typoonFunnel, view);
                    break;
                case Ff7BattlePrimaryTypoonDebrisDraw typoonDebris:
                    DrawTypoon(renderer, typoonDebris, view);
                    break;
                case Ff7BattlePrimaryTypoonHolesDraw typoonHoles:
                    DrawTypoon(renderer, typoonHoles, view);
                    break;
                case Ff7BattlePrimaryKnightDraw knight:
                    DrawKnight(renderer, knight, view);
                    break;
                case Ff7BattlePrimaryZeroModelDraw zeroModel:
                    DrawZero(renderer, zeroModel, view);
                    break;
                case Ff7BattlePrimaryZeroGroupDraw zeroGroup:
                    DrawZero(renderer, zeroGroup, view);
                    break;
                case Ff7BattlePrimaryChocoboDraw chocobo:
                    DrawChocobo(renderer, chocobo, view);
                    break;
                case Ff7BattlePrimaryKnightsGateDraw knightsGate:
                    DrawKnightsGate(renderer, knightsGate, view);
                    break;
                case Ff7BattlePrimaryKnightsShatterDraw knightsShatter:
                    DrawKnightsShatter(renderer, knightsShatter, view);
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
                case Ff7BattlePrimaryLaserCannonFlareDraw flare:
                    laserCannonFlare ??= LoadBillboard(LaserCannonPath + "maru.s", ["laser01.tex"], 3, _ => 0, TriangleBlend.Add);
                    DrawLaserCannonSprite(renderer, laserCannonFlare, flare.Position, flare.Frame, view);
                    break;
                case Ff7BattlePrimaryLaserCannonImpactDraw laserHit:
                    laserCannonImpact ??= LoadBillboard(LaserCannonPath + "hit1.s", ["laser00.tex"], 8, _ => 0, TriangleBlend.Add);
                    DrawLaserCannonSprite(renderer, laserCannonImpact, laserHit.Position, laserHit.Frame, view);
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
                case Ff7BattlePrimaryThrowSpearTrailDraw spearTrail:
                    DrawThrowSpearTrail(renderer, spearTrail, view);
                    break;
                case Ff7BattlePrimaryResourceProjectileDraw projectile:
                    DrawResourceProjectile(renderer, projectile, view, projectileBlend);
                    break;
                case Ff7BattlePrimaryRocketDraw rocket:
                    DrawRockets(renderer, rocket.State, view);
                    break;
                case Ff7BattlePrimarySmogSpriteDraw smogSprite:
                    DrawSmogSprite(renderer, smogSprite.Sprite, smogSprite.Frame, view);
                    break;
                case Ff7BattlePrimarySmogCloudDraw smogCloud:
                    DrawSmogCloud(renderer, smogCloud.Position, smogCloud.Frame, view);
                    break;
                case Ff7BattlePrimarySmokeShotDraw smokeShot:
                    DrawSmokeShot(renderer, smokeShot.Sprite, smokeShot.Frame, view);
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
                    DrawSearchScopeMesh(renderer, mesh.Source, mesh.Basis, mesh.Mesh, view, mesh.Search);
                    break;
                case Ff7BattlePrimaryScopeSpriteDraw sprite:
                    DrawSearchScopeSprite(renderer, sprite.Position, sprite.Stage, sprite.Frame, view, sprite.Search);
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
