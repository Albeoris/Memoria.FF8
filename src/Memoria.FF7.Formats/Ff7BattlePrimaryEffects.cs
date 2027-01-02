using System.Numerics;
using System.Text.Json.Serialization;

namespace Memoria.FF7.Formats;

[JsonPolymorphic(TypeDiscriminatorPropertyName = "Callback")]
[JsonDerivedType(typeof(Ff7BattlePrimaryTargetReaction), "TargetReaction")]
[JsonDerivedType(typeof(Ff7BattlePrimaryResourceRelease), "ResourceRelease")]
[JsonDerivedType(typeof(Ff7BattlePrimaryKnightsShatter), "KnightsShatter")]
[JsonDerivedType(typeof(Ff7BattlePrimaryKnightsLift), "KnightsLift")]
[JsonDerivedType(typeof(Ff7BattlePrimaryChocobo), "Chocobo")]
[JsonDerivedType(typeof(Ff7BattlePrimaryChocoboSmoke), "ChocoboSmoke")]
[JsonDerivedType(typeof(Ff7BattlePrimaryKnightParticle), "KnightParticle")]
[JsonDerivedType(typeof(Ff7BattlePrimaryZeroRay), "ZeroRay")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBahamutZero), "BahamutZero")]
[JsonDerivedType(typeof(Ff7BattlePrimaryZeroRing), "ZeroRing")]
[JsonDerivedType(typeof(Ff7BattlePrimaryZeroGroup), "ZeroGroup")]
[JsonDerivedType(typeof(Ff7BattlePrimaryPhoenix), "Phoenix")]
[JsonDerivedType(typeof(Ff7BattlePrimaryTypoon), "Typoon")]
[JsonDerivedType(typeof(Ff7BattlePrimaryTypoonWind), "TypoonWind")]
[JsonDerivedType(typeof(Ff7BattlePrimaryTypoonSmoke), "TypoonSmoke")]
[JsonDerivedType(typeof(Ff7BattlePrimaryTypoonFunnel), "TypoonFunnel")]
[JsonDerivedType(typeof(Ff7BattlePrimaryTypoonRocks), "TypoonRocks")]
[JsonDerivedType(typeof(Ff7BattlePrimaryTypoonTarget), "TypoonTarget")]
[JsonDerivedType(typeof(Ff7BattlePrimaryLeviathanController), "LeviathanController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryLeviathanParticle), "LeviathanParticle")]
[JsonDerivedType(typeof(Ff7BattlePrimaryHades), "Hades")]
[JsonDerivedType(typeof(Ff7BattlePrimaryHadesLayer), "HadesLayer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryHadesSmoke), "HadesSmoke")]
[JsonDerivedType(typeof(Ff7BattlePrimaryHadesTrail), "HadesTrail")]
[JsonDerivedType(typeof(Ff7BattlePrimaryHadesTarget), "HadesTarget")]
[JsonDerivedType(typeof(Ff7BattlePrimaryAlexander), "Alexander")]
[JsonDerivedType(typeof(Ff7BattlePrimaryGungnirController), "GungnirController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryGungnirParticle), "GungnirParticle")]
[JsonDerivedType(typeof(Ff7BattlePrimaryNeoBahamut), "NeoBahamut")]
[JsonDerivedType(typeof(Ff7BattlePrimaryNeoBahamutParticle), "NeoBahamutParticle")]
[JsonDerivedType(typeof(Ff7BattlePrimaryRamuh), "Ramuh")]
[JsonDerivedType(typeof(Ff7BattlePrimaryRamuhLayer), "RamuhLayer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryRamuhFragment), "RamuhFragment")]
[JsonDerivedType(typeof(Ff7BattlePrimaryOdinController), "OdinController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryOdinParticle), "OdinParticle")]
[JsonDerivedType(typeof(Ff7BattlePrimaryKjata), "Kjata")]
[JsonDerivedType(typeof(Ff7BattlePrimaryKjataParticle), "KjataParticle")]
[JsonDerivedType(typeof(Ff7BattlePrimaryKjataBall), "KjataBall")]
[JsonDerivedType(typeof(Ff7BattlePrimaryTitanController), "TitanController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryTitanParticle), "TitanParticle")]
[JsonDerivedType(typeof(Ff7BattlePrimaryIfrit), "Ifrit")]
[JsonDerivedType(typeof(Ff7BattlePrimaryIfritLayer), "IfritLayer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryIfritEmber), "IfritEmber")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBahamutController), "BahamutController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBahamutLight), "BahamutLight")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBahamutBurst), "BahamutBurst")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBahamutStreaks), "BahamutStreaks")]
[JsonDerivedType(typeof(Ff7BattlePrimaryKnightsController), "KnightsController")]
[JsonDerivedType(typeof(Ff7BattlePrimarySlotActor), "SlotActor")]
[JsonDerivedType(typeof(Ff7BattlePrimarySlotMuzzle), "SlotMuzzle")]
[JsonDerivedType(typeof(Ff7BattlePrimaryShiva), "Shiva")]
[JsonDerivedType(typeof(Ff7BattlePrimaryShivaSnow), "ShivaSnow")]
[JsonDerivedType(typeof(Ff7BattlePrimaryShivaBloom), "ShivaBloom")]
[JsonDerivedType(typeof(Ff7BattlePrimaryShivaBurst), "ShivaBurst")]
[JsonDerivedType(typeof(Ff7BattlePrimaryShivaShot), "ShivaShot")]
[JsonDerivedType(typeof(Ff7BattlePrimaryShivaCrystal), "ShivaCrystal")]
[JsonDerivedType(typeof(Ff7BattlePrimaryShivaSmoke), "ShivaSmoke")]
[JsonDerivedType(typeof(Ff7BattlePrimaryLuckyGirlController), "LuckyGirlController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryLuckyGirlLayer), "LuckyGirlLayer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryCountdown), "Countdown")]
[JsonDerivedType(typeof(Ff7BattlePrimaryOmnislashController), "OmnislashController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryOmnislashBurst), "OmnislashBurst")]
[JsonDerivedType(typeof(Ff7BattlePrimaryOmnislashLayer), "OmnislashLayer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryOmnislashSpray), "OmnislashSpray")]
[JsonDerivedType(typeof(Ff7BattlePrimaryOmnislashStream), "OmnislashStream")]
[JsonDerivedType(typeof(Ff7BattlePrimaryToyBoxController), "ToyBoxController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryToyBoxLayer), "ToyBoxLayer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryCosmoMemoryController), "CosmoMemoryController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryCosmoMemoryLayer), "CosmoMemoryLayer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFinishingTouchController), "FinishingTouchController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFinishingTouchLift), "FinishingTouchLift")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFinishingTouchDust), "FinishingTouchDust")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFinishingTouchWind), "FinishingTouchWind")]
[JsonDerivedType(typeof(Ff7BattlePrimaryDiceController), "DiceController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryDie), "Die")]
[JsonDerivedType(typeof(Ff7BattlePrimaryEarthRaveController), "EarthRaveController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryEarthRaveBurst), "EarthRaveBurst")]
[JsonDerivedType(typeof(Ff7BattlePrimaryEarthRaveShard), "EarthRaveShard")]
[JsonDerivedType(typeof(Ff7BattlePrimaryEarthRaveModel), "EarthRaveModel")]
[JsonDerivedType(typeof(Ff7BattlePrimaryHowlingMoonController), "HowlingMoonController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryHowlingMoonLayer), "HowlingMoonLayer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryLunaticHighController), "LunaticHighController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryLunaticHighLayer), "LunaticHighLayer")]
[JsonDerivedType(typeof(Ff7BattlePrimarySledFangController), "SledFangController")]
[JsonDerivedType(typeof(Ff7BattlePrimarySledFangTrail), "SledFangTrail")]
[JsonDerivedType(typeof(Ff7BattlePrimarySledFangLayer), "SledFangLayer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryStardustRayController), "StardustRayController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryStardustRayPool), "StardustRayPool")]
[JsonDerivedType(typeof(Ff7BattlePrimaryStardustRayLayer), "StardustRayLayer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryTifaController), "TifaController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryTifaThrow), "TifaThrow")]
[JsonDerivedType(typeof(Ff7BattlePrimaryTifaDolphin), "TifaDolphin")]
[JsonDerivedType(typeof(Ff7BattlePrimaryTifaRock), "TifaRock")]
[JsonDerivedType(typeof(Ff7BattlePrimaryTifaStreak), "TifaStreak")]
[JsonDerivedType(typeof(Ff7BattlePrimaryTifaCharge), "TifaCharge")]
[JsonDerivedType(typeof(Ff7BattlePrimaryTifaTrail), "TifaTrail")]
[JsonDerivedType(typeof(Ff7BattlePrimaryTifaSparkField), "TifaSparkField")]
[JsonDerivedType(typeof(Ff7BattlePrimaryTifaArc), "TifaArc")]
[JsonDerivedType(typeof(Ff7BattlePrimaryTifaWave), "TifaWave")]
[JsonDerivedType(typeof(Ff7BattlePrimaryTifaSprite), "TifaSprite")]
[JsonDerivedType(typeof(Ff7BattlePrimaryTifaModel), "TifaModel")]
[JsonDerivedType(typeof(Ff7BattlePrimaryMeteorainController), "MeteorainController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryMeteorainStrike), "MeteorainStrike")]
[JsonDerivedType(typeof(Ff7BattlePrimaryMeteorainFlight), "MeteorainFlight")]
[JsonDerivedType(typeof(Ff7BattlePrimaryMeteorainLayer), "MeteorainLayer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryMeteorainBurst), "MeteorainBurst")]
[JsonDerivedType(typeof(Ff7BattlePrimaryHyperJumpController), "HyperJumpController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryHyperJumpModel), "HyperJumpModel")]
[JsonDerivedType(typeof(Ff7BattlePrimaryHyperJumpBurst), "HyperJumpBurst")]
[JsonDerivedType(typeof(Ff7BattlePrimaryCatastropheController), "CatastropheController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryCatastropheBeam), "CatastropheBeam")]
[JsonDerivedType(typeof(Ff7BattlePrimaryCatastropheLayer), "CatastropheLayer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryCatastropheSpark), "CatastropheSpark")]
[JsonDerivedType(typeof(Ff7BattlePrimaryGreatGospelController), "GreatGospelController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryGreatGospelLayer), "GreatGospelLayer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryDynamiteController), "DynamiteController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryDynamiteStick), "DynamiteStick")]
[JsonDerivedType(typeof(Ff7BattlePrimaryDynamiteFragment), "DynamiteFragment")]
[JsonDerivedType(typeof(Ff7BattlePrimaryPulseOfLifeController), "PulseOfLifeController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryPulseOfLifeLayer), "PulseOfLifeLayer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBladeBeamController), "BladeBeamController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBladeBeamFlight), "BladeBeamFlight")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBladeBeamWake), "BladeBeamWake")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBladeBeamBurst), "BladeBeamBurst")]
[JsonDerivedType(typeof(Ff7BattlePrimarySatelliteBeamController), "SatelliteBeamController")]
[JsonDerivedType(typeof(Ff7BattlePrimarySatelliteBeamLayer), "SatelliteBeamLayer")]
[JsonDerivedType(typeof(Ff7BattlePrimarySatelliteBeamRock), "SatelliteBeamRock")]
[JsonDerivedType(typeof(Ff7BattlePrimaryPlanetProtectorController), "PlanetProtectorController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryCidDragonController), "CidDragonController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryCidDragonFlight), "CidDragonFlight")]
[JsonDerivedType(typeof(Ff7BattlePrimaryCidDragonAura), "CidDragonAura")]
[JsonDerivedType(typeof(Ff7BattlePrimaryCidDragonSprite), "CidDragonSprite")]
[JsonDerivedType(typeof(Ff7BattlePrimaryUngarmaxController), "UngarmaxController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryUngarmaxLayer), "UngarmaxLayer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryUngarmaxSpark), "UngarmaxSpark")]
[JsonDerivedType(typeof(Ff7BattlePrimaryHighwindController), "HighwindController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryHighwindMissile), "HighwindMissile")]
[JsonDerivedType(typeof(Ff7BattlePrimaryHighwindSprite), "HighwindSprite")]
[JsonDerivedType(typeof(Ff7BattlePrimaryHighwindBurst), "HighwindBurst")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFuryBrandController), "FuryBrandController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFuryBrandLayer), "FuryBrandLayer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryDragonDiveController), "DragonDiveController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryDragonDiveStrike), "DragonDiveStrike")]
[JsonDerivedType(typeof(Ff7BattlePrimaryDragonDiveBurst), "DragonDiveBurst")]
[JsonDerivedType(typeof(Ff7BattlePrimaryDragonDiveSpark), "DragonDiveSpark")]
[JsonDerivedType(typeof(Ff7BattlePrimaryEarthBreathController), "EarthBreathController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryClimhazzardController), "ClimhazzardController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryClimhazzardSpark), "ClimhazzardSpark")]
[JsonDerivedType(typeof(Ff7BattlePrimaryClimhazzardTrail), "ClimhazzardTrail")]
[JsonDerivedType(typeof(Ff7BattlePrimaryClimhazzardSegment), "ClimhazzardSegment")]
[JsonDerivedType(typeof(Ff7BattlePrimarySealEvilController), "SealEvilController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryHammerblowGroup), "HammerblowGroup")]
[JsonDerivedType(typeof(Ff7BattlePrimaryHammerblowController), "HammerblowController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryHammerblowLayer), "HammerblowLayer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryHammerblowActor), "HammerblowActor")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBigBrawlController), "BigBrawlController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBigBrawlSmoke), "BigBrawlSmoke")]
[JsonDerivedType(typeof(Ff7BattlePrimaryGrenadeBombController), "GrenadeBombController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryGrenadeBombLayer), "GrenadeBombLayer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryGrenadeBombParticle), "GrenadeBombParticle")]
[JsonDerivedType(typeof(Ff7BattlePrimaryHealingWindController), "HealingWindController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryHealingWindLayer), "HealingWindLayer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBoostJumpController), "BoostJumpController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryCidJumpSprite), "CidJumpSprite")]
[JsonDerivedType(typeof(Ff7BattlePrimarySuperNovaRay), "SuperNovaRay")]
[JsonDerivedType(typeof(Ff7BattlePrimarySuperNovaController), "SuperNovaController")]
[JsonDerivedType(typeof(Ff7BattlePrimarySuperNovaEarth), "SuperNovaEarth")]
[JsonDerivedType(typeof(Ff7BattlePrimarySuperNovaBurst), "SuperNovaBurst")]
[JsonDerivedType(typeof(Ff7BattlePrimarySuperNovaPlanet), "SuperNovaPlanet")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFinalDissolveController), "FinalDissolveController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFinalDissolveParticle), "FinalDissolveParticle")]
[JsonDerivedType(typeof(Ff7BattlePrimarySuperNovaIntro), "SuperNovaIntro")]
[JsonDerivedType(typeof(Ff7BattlePrimaryAtomicRayController), "AtomicRayController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryAtomicRayLayer), "AtomicRayLayer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryGlassController), "GlassController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryGlassFlash), "GlassFlash")]
[JsonDerivedType(typeof(Ff7BattlePrimaryGlassBurst), "GlassBurst")]
[JsonDerivedType(typeof(Ff7BattlePrimaryTentaclesController), "TentaclesController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryTentaclesActor), "TentaclesActor")]
[JsonDerivedType(typeof(Ff7BattlePrimaryTentaclesSmoke), "TentaclesSmoke")]
[JsonDerivedType(typeof(Ff7BattlePrimaryStardustMarchController), "StardustMarchController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryStardustMarchLayer), "StardustMarchLayer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryRollingFireController), "RollingFireController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryWhirlsandCamera), "WhirlsandCamera")]
[JsonDerivedType(typeof(Ff7BattlePrimaryWhirlsandController), "WhirlsandController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryWhirlsandActor), "WhirlsandActor")]
[JsonDerivedType(typeof(Ff7BattlePrimaryWhirlsandDust), "WhirlsandDust")]
[JsonDerivedType(typeof(Ff7BattlePrimaryTimeDamageController), "TimeDamageController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBlasterController), "BlasterController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBlasterLayer), "BlasterLayer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryPeacockController), "PeacockController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryPeacockLayer), "PeacockLayer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryPeacockField), "PeacockField")]
[JsonDerivedType(typeof(Ff7BattlePrimaryDiamondFlashController), "DiamondFlashController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryDiamondFlashLayer), "DiamondFlashLayer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryDiamondFlashSmoke), "DiamondFlashSmoke")]
[JsonDerivedType(typeof(Ff7BattlePrimaryConfuMissileController), "ConfuMissileController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryConfuMissileFlight), "ConfuMissileFlight")]
[JsonDerivedType(typeof(Ff7BattlePrimaryConfuMissileBurst), "ConfuMissileBurst")]
[JsonDerivedType(typeof(Ff7BattlePrimaryShowerController), "ShowerController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryShowerLayer), "ShowerLayer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryAireTamStormInitializer), "AireTamStormInitializer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryAireTamStormController), "AireTamStormController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryAireTamStormParticles), "AireTamStormParticles")]
[JsonDerivedType(typeof(Ff7BattlePrimaryAireTamStormStrip), "AireTamStormStrip")]
[JsonDerivedType(typeof(Ff7BattlePrimaryAireTamStormModel), "AireTamStormModel")]
[JsonDerivedType(typeof(Ff7BattlePrimaryAireTamStormTarget), "AireTamStormTarget")]
[JsonDerivedType(typeof(Ff7BattlePrimaryAbnormalBreathController), "AbnormalBreathController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryAbnormalBreathLayer), "AbnormalBreathLayer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryEmeraldBeamInitializer), "EmeraldBeamInitializer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryEmeraldBeamController), "EmeraldBeamController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryEmeraldBeamLayer), "EmeraldBeamLayer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryEmeraldBeamShot), "EmeraldBeamShot")]
[JsonDerivedType(typeof(Ff7BattlePrimaryEmeraldBeamLine), "EmeraldBeamLine")]
[JsonDerivedType(typeof(Ff7BattlePrimaryCrawlerBreathController), "CrawlerBreathController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryCrawlerBreathLayer), "CrawlerBreathLayer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFallingRocksController), "FallingRocksController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFallingRocksLayer), "FallingRocksLayer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFallingRocksShake), "FallingRocksShake")]
[JsonDerivedType(typeof(Ff7BattlePrimaryEmeraldLaserInitializer), "EmeraldLaserInitializer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryEmeraldLaserController), "EmeraldLaserController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryEmeraldLaserLayer), "EmeraldLaserLayer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryEmeraldLaserParticle), "EmeraldLaserParticle")]
[JsonDerivedType(typeof(Ff7BattlePrimaryShotController), "ShotController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryShotSprite), "ShotSprite")]
[JsonDerivedType(typeof(Ff7BattlePrimaryShotWheel), "ShotWheel")]
[JsonDerivedType(typeof(Ff7BattlePrimaryShotSeed), "ShotSeed")]
[JsonDerivedType(typeof(Ff7BattlePrimaryIcicleDropController), "IcicleDropController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryIcicleDropLayer), "IcicleDropLayer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryShieldThrowController), "ShieldThrowController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryShieldThrowFlight), "ShieldThrowFlight")]
[JsonDerivedType(typeof(Ff7BattlePrimaryShieldThrowTrail), "ShieldThrowTrail")]
[JsonDerivedType(typeof(Ff7BattlePrimaryShieldThrowFlash), "ShieldThrowFlash")]
[JsonDerivedType(typeof(Ff7BattlePrimaryTarotStarController), "TarotStarController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryTarotStarLayer), "TarotStarLayer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryTarotStarStone), "TarotStarStone")]
[JsonDerivedType(typeof(Ff7BattlePrimaryTarotStarRay), "TarotStarRay")]
[JsonDerivedType(typeof(Ff7BattlePrimaryCardSuitController), "CardSuitController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryCardDiamondCoin), "CardDiamondCoin")]
[JsonDerivedType(typeof(Ff7BattlePrimaryCardDiamondBurst), "CardDiamondBurst")]
[JsonDerivedType(typeof(Ff7BattlePrimaryCardInitializer), "CardInitializer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryCardController), "CardController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryCardLaunch), "CardLaunch")]
[JsonDerivedType(typeof(Ff7BattlePrimaryCardReveal), "CardReveal")]
[JsonDerivedType(typeof(Ff7BattlePrimaryCardFlight), "CardFlight")]
[JsonDerivedType(typeof(Ff7BattlePrimaryCardOutcome), "CardOutcome")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBombBlastController), "BombBlastController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBombBlastFade), "BombBlastFade")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBombBlastLayer), "BombBlastLayer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryTriangleAttackController), "TriangleAttackController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryTriangleAttackLayer), "TriangleAttackLayer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryRefuseController), "RefuseController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryRefuseLayer), "RefuseLayer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryScatterBeamController), "ScatterBeamController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryScatterBeamLayer), "ScatterBeamLayer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryVacuumController), "VacuumController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryVacuumLayer), "VacuumLayer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryColdSnapController), "ColdSnapController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryAvalancheController), "AvalancheController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFrozenLayer), "FrozenLayer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFrozenSprite), "FrozenSprite")]
[JsonDerivedType(typeof(Ff7BattlePrimaryWaterballController), "WaterballController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryWaterballLayer), "WaterballLayer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryAero3Controller), "Aero3Controller")]
[JsonDerivedType(typeof(Ff7BattlePrimaryAero3Spiral), "Aero3Spiral")]
[JsonDerivedType(typeof(Ff7BattlePrimaryWLaserController), "WLaserController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryWLaserBeam), "WLaserBeam")]
[JsonDerivedType(typeof(Ff7BattlePrimaryWaterGunController), "WaterGunController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryWaterGunStream), "WaterGunStream")]
[JsonDerivedType(typeof(Ff7BattlePrimaryWaterGunSprite), "WaterGunSprite")]
[JsonDerivedType(typeof(Ff7BattlePrimaryOilPuddle), "OilPuddle")]
[JsonDerivedType(typeof(Ff7BattlePrimaryRockTossController), "RockTossController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryRockTossLayer), "RockTossLayer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryGeyserController), "GeyserController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryGoldCoin), "GoldCoin")]
[JsonDerivedType(typeof(Ff7BattlePrimaryStoneStareController), "StoneStareController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryStoneStareLayer), "StoneStareLayer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryStoneStareSprite), "StoneStareSprite")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBadMouthController), "BadMouthController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBadMouthLayer), "BadMouthLayer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryGrudgeInitializer), "GrudgeInitializer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryGrudgeController), "GrudgeController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryGrudgeSprite), "GrudgeSprite")]
[JsonDerivedType(typeof(Ff7BattlePrimaryEruptionController), "EruptionController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryEruptionField), "EruptionField")]
[JsonDerivedType(typeof(Ff7BattlePrimaryAutumnLeavesController), "AutumnLeavesController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryAutumnLeavesLeaf), "AutumnLeavesLeaf")]
[JsonDerivedType(typeof(Ff7BattlePrimaryHarrierController), "HarrierController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryHarrierLaunch), "HarrierLaunch")]
[JsonDerivedType(typeof(Ff7BattlePrimaryHarrierSprite), "HarrierSprite")]
[JsonDerivedType(typeof(Ff7BattlePrimaryHarrierMissile), "HarrierMissile")]
[JsonDerivedType(typeof(Ff7BattlePrimarySouthernCrossController), "SouthernCrossController")]
[JsonDerivedType(typeof(Ff7BattlePrimarySouthernCrossLayer), "SouthernCrossLayer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryPetrifiedFrogController), "PetrifiedFrogController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryPetrifiedFrogBeam), "PetrifiedFrogBeam")]
[JsonDerivedType(typeof(Ff7BattlePrimaryPetrifiedFrogGlow), "PetrifiedFrogGlow")]
[JsonDerivedType(typeof(Ff7BattlePrimaryPetrifiedFrogSprite), "PetrifiedFrogSprite")]
[JsonDerivedType(typeof(Ff7BattlePrimaryUltrasoundController), "UltrasoundController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryUltrasoundLayer), "UltrasoundLayer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryUltimaBeamController), "UltimaBeamController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryUltimaBeamLayer), "UltimaBeamLayer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryUltimaBeamParticle), "UltimaBeamParticle")]
[JsonDerivedType(typeof(Ff7BattlePrimarySmokeBulletController), "SmokeBulletController")]
[JsonDerivedType(typeof(Ff7BattlePrimarySmokeBulletTrail), "SmokeBulletTrail")]
[JsonDerivedType(typeof(Ff7BattlePrimarySmokeBulletSprite), "SmokeBulletSprite")]
[JsonDerivedType(typeof(Ff7BattlePrimarySmokeBulletCloud), "SmokeBulletCloud")]
[JsonDerivedType(typeof(Ff7BattlePrimarySandgunController), "SandgunController")]
[JsonDerivedType(typeof(Ff7BattlePrimarySandgunLayer), "SandgunLayer")]
[JsonDerivedType(typeof(Ff7BattlePrimarySandgunStrand), "SandgunStrand")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBoltBallCharge), "BoltBallCharge")]
[JsonDerivedType(typeof(Ff7BattlePrimaryPollenController), "PollenController")]
[JsonDerivedType(typeof(Ff7BattlePrimarySandstormController), "SandstormController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryPollenLayer), "PollenLayer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryGrandSparkController), "GrandSparkController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryGrandSparkTrail), "GrandSparkTrail")]
[JsonDerivedType(typeof(Ff7BattlePrimaryGrandSparkModel), "GrandSparkModel")]
[JsonDerivedType(typeof(Ff7BattlePrimaryGrandSparkShard), "GrandSparkShard")]
[JsonDerivedType(typeof(Ff7BattlePrimaryGrandSparkSmoke), "GrandSparkSmoke")]
[JsonDerivedType(typeof(Ff7BattlePrimaryJammerController), "JammerController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryJammerModel), "JammerModel")]
[JsonDerivedType(typeof(Ff7BattlePrimaryJammerParticle), "JammerParticle")]
[JsonDerivedType(typeof(Ff7BattlePrimaryEyeFlashController), "EyeFlashController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryEyeFlashLayer), "EyeFlashLayer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBigWaveController), "BigWaveController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBigWaveLayer), "BigWaveLayer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryThunderController), "ThunderController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryThunderSweep), "ThunderSweep")]
[JsonDerivedType(typeof(Ff7BattlePrimaryThunderBeam), "ThunderBeam")]
[JsonDerivedType(typeof(Ff7BattlePrimaryThunderBlast), "ThunderBlast")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFascinationFade), "FascinationFade")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFascinationController), "FascinationController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFascinationFlight), "FascinationFlight")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFascinationSprite), "FascinationSprite")]
[JsonDerivedType(typeof(Ff7BattlePrimaryPoisonBreathController), "PoisonBreathController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryPoisonBreathEmitter), "PoisonBreathEmitter")]
[JsonDerivedType(typeof(Ff7BattlePrimaryPoisonBreathSprite), "PoisonBreathSprite")]
[JsonDerivedType(typeof(Ff7BattlePrimaryColdBreathController), "ColdBreathController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryColdBreathLayer), "ColdBreathLayer")]
[JsonDerivedType(typeof(Ff7BattlePrimarySelfDestructController), "SelfDestructController")]
[JsonDerivedType(typeof(Ff7BattlePrimarySelfDestructBurst), "SelfDestructBurst")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFlyingSickleController), "FlyingSickleController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFlyingSickleFlight), "FlyingSickleFlight")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFlyingSickleSprite), "FlyingSickleSprite")]
[JsonDerivedType(typeof(Ff7BattlePrimaryStigmaController), "StigmaController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryStigmaCamera), "StigmaCamera")]
[JsonDerivedType(typeof(Ff7BattlePrimaryStigmaShake), "StigmaShake")]
[JsonDerivedType(typeof(Ff7BattlePrimaryStigmaParticle), "StigmaParticle")]
[JsonDerivedType(typeof(Ff7BattlePrimaryStigmaModel), "StigmaModel")]
[JsonDerivedType(typeof(Ff7BattlePrimaryGoblinPunchInitializer), "GoblinPunchInitializer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryGoblinPunchController), "GoblinPunchController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryGoblinPunchSprite), "GoblinPunchSprite")]
[JsonDerivedType(typeof(Ff7BattlePrimaryGoblinPunchLines), "GoblinPunchLines")]
[JsonDerivedType(typeof(Ff7BattlePrimaryGoblinPunchFlash), "GoblinPunchFlash")]
[JsonDerivedType(typeof(Ff7BattlePrimaryLightShellController), "LightShellController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryLightShellLayer), "LightShellLayer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFireballController), "FireballController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFireballFlight), "FireballFlight")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFireballFragment), "FireballFragment")]
[JsonDerivedType(typeof(Ff7BattlePrimaryPandoraController), "PandoraController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryPandoraStars), "PandoraStars")]
[JsonDerivedType(typeof(Ff7BattlePrimaryPandoraModel), "PandoraModel")]
[JsonDerivedType(typeof(Ff7BattlePrimaryPandoraShatter), "PandoraShatter")]
[JsonDerivedType(typeof(Ff7BattlePrimaryQuestionMarksInitializer), "QuestionMarksInitializer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryQuestionMarksController), "QuestionMarksController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryQuestionMarksEmitter), "QuestionMarksEmitter")]
[JsonDerivedType(typeof(Ff7BattlePrimaryQuestionMarksSpark), "QuestionMarksSpark")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBetaController), "BetaController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBetaLayer), "BetaLayer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryDragonFangController), "DragonFangController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryDragonFangLayer), "DragonFangLayer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryHomingController), "HomingController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryHomingFlight), "HomingFlight")]
[JsonDerivedType(typeof(Ff7BattlePrimaryHomingImpact), "HomingImpact")]
[JsonDerivedType(typeof(Ff7BattlePrimaryShadowFlareController), "ShadowFlareController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryShadowFlareEmitter), "ShadowFlareEmitter")]
[JsonDerivedType(typeof(Ff7BattlePrimaryShadowFlareParticle), "ShadowFlareParticle")]
[JsonDerivedType(typeof(Ff7BattlePrimaryShadowFlareBurst), "ShadowFlareBurst")]
[JsonDerivedType(typeof(Ff7BattlePrimaryMagicBreathInitializer), "MagicBreathInitializer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryMagicBreathController), "MagicBreathController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryMagicBreathBurst), "MagicBreathBurst")]
[JsonDerivedType(typeof(Ff7BattlePrimaryDragonForceController), "DragonForceController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryDragonForceLayer), "DragonForceLayer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryTrineController), "TrineController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryEscapeController), "EscapeController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryEscapeHide), "EscapeHide")]
[JsonDerivedType(typeof(Ff7BattlePrimaryNapalmController), "NapalmController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryNapalmTrail), "NapalmTrail")]
[JsonDerivedType(typeof(Ff7BattlePrimaryNapalmFlight), "NapalmFlight")]
[JsonDerivedType(typeof(Ff7BattlePrimaryNapalmSprite), "NapalmSprite")]
[JsonDerivedType(typeof(Ff7BattlePrimaryNapalmBlast), "NapalmBlast")]
[JsonDerivedType(typeof(Ff7BattlePrimaryTornadoController), "TornadoController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryTornadoLayer), "TornadoLayer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryRemoveController), "RemoveController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryRemoveFloor), "RemoveFloor")]
[JsonDerivedType(typeof(Ff7BattlePrimaryRemoveParticle), "RemoveParticle")]
[JsonDerivedType(typeof(Ff7BattlePrimaryRemoveVortex), "RemoveVortex")]
[JsonDerivedType(typeof(Ff7BattlePrimaryRemoveActor), "RemoveActor")]
[JsonDerivedType(typeof(Ff7BattlePrimaryCometShower), "CometShower")]
[JsonDerivedType(typeof(Ff7BattlePrimaryCometController), "CometController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryCometFlight), "CometFlight")]
[JsonDerivedType(typeof(Ff7BattlePrimaryCometSpark), "CometSpark")]
[JsonDerivedType(typeof(Ff7BattlePrimaryCometImpact), "CometImpact")]
[JsonDerivedType(typeof(Ff7BattlePrimaryCometStone), "CometStone")]
[JsonDerivedType(typeof(Ff7BattlePrimaryCometExplosion), "CometExplosion")]
[JsonDerivedType(typeof(Ff7BattlePrimaryCometFlash), "CometFlash")]
[JsonDerivedType(typeof(Ff7BattlePrimaryUltimaController), "UltimaController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryUltimaLayer), "UltimaLayer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFullCurePool), "FullCurePool")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFullCureController), "FullCureController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFullCureEmitter), "FullCureEmitter")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFullCureMesh), "FullCureMesh")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFlareController), "FlareController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFlareParticle), "FlareParticle")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFreezeController), "FreezeController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFreezeEmitter), "FreezeEmitter")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFreezeSnow), "FreezeSnow")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFreezeMesh), "FreezeMesh")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFreezeMist), "FreezeMist")]
[JsonDerivedType(typeof(Ff7BattlePrimaryLevel4SuicideController), "Level4SuicideController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryLevel4SuicideBurst), "Level4SuicideBurst")]
[JsonDerivedType(typeof(Ff7BattlePrimaryShieldController), "ShieldController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryShieldLayer), "ShieldLayer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFrogSongInitializer), "FrogSongInitializer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFrogSongController), "FrogSongController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFrogSongEmitter), "FrogSongEmitter")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFrogSongNote), "FrogSongNote")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFrogSongBurst), "FrogSongBurst")]
[JsonDerivedType(typeof(Ff7BattlePrimaryIce3Area), "Ice3Area")]
[JsonDerivedType(typeof(Ff7BattlePrimaryIce3Burst), "Ice3Burst")]
[JsonDerivedType(typeof(Ff7BattlePrimaryIce3Lens), "Ice3Lens")]
[JsonDerivedType(typeof(Ff7BattlePrimaryIce3Ring), "Ice3Ring")]
[JsonDerivedType(typeof(Ff7BattlePrimaryIce3Emitter), "Ice3Emitter")]
[JsonDerivedType(typeof(Ff7BattlePrimaryIce3Smoke), "Ice3Smoke")]
[JsonDerivedType(typeof(Ff7BattlePrimaryAreaDemiController), "AreaDemiController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryAreaDemiParticle), "AreaDemiParticle")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBarrageInitializer), "BarrageInitializer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBarrageController), "BarrageController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBarrageSprite), "BarrageSprite")]
[JsonDerivedType(typeof(Ff7BattlePrimaryMagicHammerController), "MagicHammerController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryMagicHammerEmitter), "MagicHammerEmitter")]
[JsonDerivedType(typeof(Ff7BattlePrimaryMagicHammerParticle), "MagicHammerParticle")]
[JsonDerivedType(typeof(Ff7BattlePrimaryIce3Initializer), "Ice3Initializer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryIce3Intro), "Ice3Intro")]
[JsonDerivedType(typeof(Ff7BattlePrimaryIce3Cloud), "Ice3Cloud")]
[JsonDerivedType(typeof(Ff7BattlePrimaryIce3Controller), "Ice3Controller")]
[JsonDerivedType(typeof(Ff7BattlePrimaryIce3Spire), "Ice3Spire")]
[JsonDerivedType(typeof(Ff7BattlePrimaryIce3Crystal), "Ice3Crystal")]
[JsonDerivedType(typeof(Ff7BattlePrimaryIce3Flash), "Ice3Flash")]
[JsonDerivedType(typeof(Ff7BattlePrimaryGravityController), "GravityController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryGravityProjectile), "GravityProjectile")]
[JsonDerivedType(typeof(Ff7BattlePrimaryGravityParticle), "GravityParticle")]
[JsonDerivedType(typeof(Ff7BattlePrimaryGravityStreaks), "GravityStreaks")]
[JsonDerivedType(typeof(Ff7BattlePrimaryLevel5DeathStage), "Level5DeathStage")]
[JsonDerivedType(typeof(Ff7BattlePrimaryLevel5DeathLayer), "Level5DeathLayer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryChocobuckleInitializer), "ChocobuckleInitializer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryChocobuckleController), "ChocobuckleController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryChocobuckleEmitter), "ChocobuckleEmitter")]
[JsonDerivedType(typeof(Ff7BattlePrimaryChocobuckleParticle), "ChocobuckleParticle")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFire3Initializer), "Fire3Initializer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFire3Controller), "Fire3Controller")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFire3Pulse), "Fire3Pulse")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFire3Emitter), "Fire3Emitter")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFire3Particle), "Fire3Particle")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFire3Mesh), "Fire3Mesh")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBreakController), "BreakController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBreakLayer), "BreakLayer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryDeathSentenceInitializer), "DeathSentenceInitializer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryDeathSentenceController), "DeathSentenceController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryRoulette), "Roulette")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBioController), "BioController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBioArea), "BioArea")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBioEmitter), "BioEmitter")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBioSprite), "BioSprite")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBioGrid), "BioGrid")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBioModel), "BioModel")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBolt3Controller), "Bolt3Controller")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBolt3Stone), "Bolt3Stone")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBolt3Lightning), "Bolt3Lightning")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBolt3Spark), "Bolt3Spark")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBolt3Ring), "Bolt3Ring")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBolt3Column), "Bolt3Column")]
[JsonDerivedType(typeof(Ff7BattlePrimaryDeathMagicInitializer), "DeathMagicInitializer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryDeathMagicEmitter), "DeathMagicEmitter")]
[JsonDerivedType(typeof(Ff7BattlePrimaryDeathMagicController), "DeathMagicController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryDeathMagicParticle), "DeathMagicParticle")]
[JsonDerivedType(typeof(Ff7BattlePrimaryItemMistController), "ItemMistController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryItemMistParticle), "ItemMistParticle")]
[JsonDerivedType(typeof(Ff7BattlePrimaryQuakeInitializer), "QuakeInitializer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryQuakeLauncher), "QuakeLauncher")]
[JsonDerivedType(typeof(Ff7BattlePrimaryQuakeRing), "QuakeRing")]
[JsonDerivedType(typeof(Ff7BattlePrimaryQuakeTerrain), "QuakeTerrain")]
[JsonDerivedType(typeof(Ff7BattlePrimaryQuakeDebris), "QuakeDebris")]
[JsonDerivedType(typeof(Ff7BattlePrimaryLife2Controller), "Life2Controller")]
[JsonDerivedType(typeof(Ff7BattlePrimaryLife2Fade), "Life2Fade")]
[JsonDerivedType(typeof(Ff7BattlePrimaryLife2Angel), "Life2Angel")]
[JsonDerivedType(typeof(Ff7BattlePrimaryLife2Mesh), "Life2Mesh")]
[JsonDerivedType(typeof(Ff7BattlePrimaryLife2Spark), "Life2Spark")]
[JsonDerivedType(typeof(Ff7BattlePrimaryConfusionInitializer), "ConfusionInitializer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryConfusionController), "ConfusionController")]
[JsonDerivedType(typeof(Ff7BattlePrimaryConfusionEmitter), "ConfusionEmitter")]
[JsonDerivedType(typeof(Ff7BattlePrimaryConfusionParticle), "ConfusionParticle")]
[JsonDerivedType(typeof(Ff7BattlePrimaryGreensController), "GreensController")]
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
[JsonDerivedType(typeof(Ff7BattlePrimaryTwinFlameController), "TwinFlameController")]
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
[JsonDerivedType(typeof(Ff7BattlePrimaryCoinVolley), "CoinVolley")]
[JsonDerivedType(typeof(Ff7BattlePrimaryCoin), "Coin")]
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
public sealed record Ff7BattlePrimaryResourceRelease : Ff7BattlePrimaryCallback
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public byte RestoreStageFrames { get; init; }
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "Packet")]
[JsonDerivedType(typeof(Ff7BattlePrimaryKnightsShatterDraw), "KnightsShatter")]
[JsonDerivedType(typeof(Ff7BattlePrimaryKnightsFloorDraw), "KnightsFloor")]
[JsonDerivedType(typeof(Ff7BattlePrimaryKnightsGateDraw), "KnightsGate")]
[JsonDerivedType(typeof(Ff7BattlePrimaryKnightsSkyDraw), "KnightsSky")]
[JsonDerivedType(typeof(Ff7BattlePrimaryChocoboDraw), "Chocobo")]
[JsonDerivedType(typeof(Ff7BattlePrimaryKnightDraw), "Knight")]
[JsonDerivedType(typeof(Ff7BattlePrimaryZeroModelDraw), "ZeroModel")]
[JsonDerivedType(typeof(Ff7BattlePrimaryZeroGroupDraw), "ZeroGroup")]
[JsonDerivedType(typeof(Ff7BattlePrimaryZeroSkyDraw), "ZeroSky")]
[JsonDerivedType(typeof(Ff7BattlePrimaryPhoenixDraw), "Phoenix")]
[JsonDerivedType(typeof(Ff7BattlePrimaryPhoenixGroundDraw), "PhoenixGround")]
[JsonDerivedType(typeof(Ff7BattlePrimaryPhoenixRibbonDraw), "PhoenixRibbon")]
[JsonDerivedType(typeof(Ff7BattlePrimaryTypoonDraw), "Typoon")]
[JsonDerivedType(typeof(Ff7BattlePrimaryTypoonFunnelDraw), "TypoonFunnel")]
[JsonDerivedType(typeof(Ff7BattlePrimaryTypoonDebrisDraw), "TypoonDebris")]
[JsonDerivedType(typeof(Ff7BattlePrimaryTypoonHolesDraw), "TypoonHoles")]
[JsonDerivedType(typeof(Ff7BattlePrimaryLeviathanDraw), "Leviathan")]
[JsonDerivedType(typeof(Ff7BattlePrimaryHadesDraw), "Hades")]
[JsonDerivedType(typeof(Ff7BattlePrimaryHadesSmokeDraw), "HadesSmoke")]
[JsonDerivedType(typeof(Ff7BattlePrimaryHadesTrailDraw), "HadesTrail")]
[JsonDerivedType(typeof(Ff7BattlePrimaryAlexanderDraw), "Alexander")]
[JsonDerivedType(typeof(Ff7BattlePrimaryAlexanderGroundDraw), "AlexanderGround")]
[JsonDerivedType(typeof(Ff7BattlePrimaryAlexanderBeamDraw), "AlexanderBeam")]
[JsonDerivedType(typeof(Ff7BattlePrimaryGungnirDraw), "Gungnir")]
[JsonDerivedType(typeof(Ff7BattlePrimaryNeoBahamutDraw), "NeoBahamut")]
[JsonDerivedType(typeof(Ff7BattlePrimaryNeoBahamutTerrainDraw), "NeoBahamutTerrain")]
[JsonDerivedType(typeof(Ff7BattlePrimaryRamuhDraw), "Ramuh")]
[JsonDerivedType(typeof(Ff7BattlePrimaryOdinDraw), "Odin")]
[JsonDerivedType(typeof(Ff7BattlePrimaryKjataDraw), "Kjata")]
[JsonDerivedType(typeof(Ff7BattlePrimaryKjataFieldDraw), "KjataField")]
[JsonDerivedType(typeof(Ff7BattlePrimaryKjataGroundDraw), "KjataGround")]
[JsonDerivedType(typeof(Ff7BattlePrimaryKjataTrailDraw), "KjataTrail")]
[JsonDerivedType(typeof(Ff7BattlePrimaryTitanDraw), "Titan")]
[JsonDerivedType(typeof(Ff7BattlePrimaryIfritDraw), "Ifrit")]
[JsonDerivedType(typeof(Ff7BattlePrimaryIfritMeshDraw), "IfritMesh")]
[JsonDerivedType(typeof(Ff7BattlePrimaryIfritEmberDraw), "IfritEmber")]
[JsonDerivedType(typeof(Ff7BattlePrimaryIfritCaptureDraw), "IfritCapture")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBahamutModelDraw), "BahamutModel")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBahamutSpriteDraw), "BahamutSprite")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBahamutRaysDraw), "BahamutRays")]
[JsonDerivedType(typeof(Ff7BattlePrimarySlotActorDraw), "SlotActor")]
[JsonDerivedType(typeof(Ff7BattlePrimaryShivaDraw), "Shiva")]
[JsonDerivedType(typeof(Ff7BattlePrimaryShivaFlakesDraw), "ShivaFlakes")]
[JsonDerivedType(typeof(Ff7BattlePrimaryShivaSparksDraw), "ShivaSparks")]
[JsonDerivedType(typeof(Ff7BattlePrimaryShivaShatterDraw), "ShivaShatter")]
[JsonDerivedType(typeof(Ff7BattlePrimaryLuckyGirlDraw), "LuckyGirl")]
[JsonDerivedType(typeof(Ff7BattlePrimaryOmnislashModelDraw), "OmnislashModel")]
[JsonDerivedType(typeof(Ff7BattlePrimaryOmnislashLinesDraw), "OmnislashLines")]
[JsonDerivedType(typeof(Ff7BattlePrimaryOmnislashSpriteDraw), "OmnislashSprite")]
[JsonDerivedType(typeof(Ff7BattlePrimaryOmnislashColumnDraw), "OmnislashColumn")]
[JsonDerivedType(typeof(Ff7BattlePrimaryToyBoxDraw), "ToyBox")]
[JsonDerivedType(typeof(Ff7BattlePrimaryCosmoMemoryDraw), "CosmoMemory")]
[JsonDerivedType(typeof(Ff7BattlePrimaryTifaChargeDraw), "TifaCharge")]
[JsonDerivedType(typeof(Ff7BattlePrimaryTifaStreakDraw), "TifaStreak")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFinishingTouchModelDraw), "FinishingTouchModel")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFinishingTouchWindDraw), "FinishingTouchWind")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFinishingTouchRocksDraw), "FinishingTouchRocks")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFinishingTouchDustDraw), "FinishingTouchDust")]
[JsonDerivedType(typeof(Ff7BattlePrimaryDiceDraw), "Dice")]
[JsonDerivedType(typeof(Ff7BattlePrimaryEarthRaveDraw), "EarthRave")]
[JsonDerivedType(typeof(Ff7BattlePrimaryTifaDolphinDraw), "TifaDolphin")]
[JsonDerivedType(typeof(Ff7BattlePrimaryHowlingMoonDraw), "HowlingMoon")]
[JsonDerivedType(typeof(Ff7BattlePrimaryLunaticHighDraw), "LunaticHigh")]
[JsonDerivedType(typeof(Ff7BattlePrimarySledFangDraw), "SledFang")]
[JsonDerivedType(typeof(Ff7BattlePrimaryStardustRayDraw), "StardustRay")]
[JsonDerivedType(typeof(Ff7BattlePrimaryTifaTrailDraw), "TifaTrail")]
[JsonDerivedType(typeof(Ff7BattlePrimaryTifaSparkFieldDraw), "TifaSparkField")]
[JsonDerivedType(typeof(Ff7BattlePrimaryTifaArcDraw), "TifaArc")]
[JsonDerivedType(typeof(Ff7BattlePrimaryTifaWaveDraw), "TifaWave")]
[JsonDerivedType(typeof(Ff7BattlePrimaryTifaSpriteDraw), "TifaSprite")]
[JsonDerivedType(typeof(Ff7BattlePrimaryTifaModelDraw), "TifaModel")]
[JsonDerivedType(typeof(Ff7BattlePrimaryMeteorainDraw), "Meteorain")]
[JsonDerivedType(typeof(Ff7BattlePrimaryHyperJumpModelDraw), "HyperJumpModel")]
[JsonDerivedType(typeof(Ff7BattlePrimaryHyperJumpBurstDraw), "HyperJumpBurst")]
[JsonDerivedType(typeof(Ff7BattlePrimaryCatastropheDraw), "Catastrophe")]
[JsonDerivedType(typeof(Ff7BattlePrimaryGreatGospelDraw), "GreatGospel")]
[JsonDerivedType(typeof(Ff7BattlePrimaryDynamiteModelDraw), "DynamiteModel")]
[JsonDerivedType(typeof(Ff7BattlePrimaryDynamiteFuseDraw), "DynamiteFuse")]
[JsonDerivedType(typeof(Ff7BattlePrimaryDynamiteFragmentDraw), "DynamiteFragment")]
[JsonDerivedType(typeof(Ff7BattlePrimaryPulseOfLifeDraw), "PulseOfLife")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBladeBeamDraw), "BladeBeam")]
[JsonDerivedType(typeof(Ff7BattlePrimarySatelliteBeamDraw), "SatelliteBeam")]
[JsonDerivedType(typeof(Ff7BattlePrimaryPlanetProtectorDraw), "PlanetProtector")]
[JsonDerivedType(typeof(Ff7BattlePrimaryCidDragonBodyDraw), "CidDragonBody")]
[JsonDerivedType(typeof(Ff7BattlePrimaryCidDragonLightDraw), "CidDragonLight")]
[JsonDerivedType(typeof(Ff7BattlePrimaryCidDragonSpriteDraw), "CidDragonSprite")]
[JsonDerivedType(typeof(Ff7BattlePrimaryHighwindModelDraw), "HighwindModel")]
[JsonDerivedType(typeof(Ff7BattlePrimaryHighwindSpriteDraw), "HighwindSprite")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFuryBrandDraw), "FuryBrand")]
[JsonDerivedType(typeof(Ff7BattlePrimaryDragonDiveModelDraw), "DragonDiveModel")]
[JsonDerivedType(typeof(Ff7BattlePrimaryDragonDiveSparkDraw), "DragonDiveSpark")]
[JsonDerivedType(typeof(Ff7BattlePrimaryEarthBreathDraw), "EarthBreath")]
[JsonDerivedType(typeof(Ff7BattlePrimaryClimhazzardSparkDraw), "ClimhazzardSpark")]
[JsonDerivedType(typeof(Ff7BattlePrimaryClimhazzardSegmentDraw), "ClimhazzardSegment")]
[JsonDerivedType(typeof(Ff7BattlePrimarySealEvilDraw), "SealEvil")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBigBrawlDraw), "BigBrawl")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBarretDraw), "Barret")]
[JsonDerivedType(typeof(Ff7BattlePrimaryHealingWindDraw), "HealingWind")]
[JsonDerivedType(typeof(Ff7BattlePrimaryCidJumpSpriteDraw), "CidJumpSprite")]
[JsonDerivedType(typeof(Ff7BattlePrimarySuperNovaSunDraw), "SuperNovaSun")]
[JsonDerivedType(typeof(Ff7BattlePrimarySuperNovaEarthDraw), "SuperNovaEarth")]
[JsonDerivedType(typeof(Ff7BattlePrimarySuperNovaBurstDraw), "SuperNovaBurst")]
[JsonDerivedType(typeof(Ff7BattlePrimarySuperNovaPlanetDraw), "SuperNovaPlanet")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFinalDissolveModelDraw), "FinalDissolveModel")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFinalDissolveFragmentsDraw), "FinalDissolveFragments")]
[JsonDerivedType(typeof(Ff7BattlePrimarySuperNovaIntroDraw), "SuperNovaIntro")]
[JsonDerivedType(typeof(Ff7BattlePrimaryAtomicRayDraw), "AtomicRay")]
[JsonDerivedType(typeof(Ff7BattlePrimaryTentaclesTerrainDraw), "TentaclesTerrain")]
[JsonDerivedType(typeof(Ff7BattlePrimaryGlassFlashDraw), "GlassFlash")]
[JsonDerivedType(typeof(Ff7BattlePrimaryGlassFanDraw), "GlassFan")]
[JsonDerivedType(typeof(Ff7BattlePrimaryGlassBurstDraw), "GlassBurst")]
[JsonDerivedType(typeof(Ff7BattlePrimaryTentaclesActorDraw), "TentaclesActor")]
[JsonDerivedType(typeof(Ff7BattlePrimaryTentaclesSmokeDraw), "TentaclesSmoke")]
[JsonDerivedType(typeof(Ff7BattlePrimaryStardustMarchDraw), "StardustMarch")]
[JsonDerivedType(typeof(Ff7BattlePrimaryWhirlsandSurfaceDraw), "WhirlsandSurface")]
[JsonDerivedType(typeof(Ff7BattlePrimaryWhirlsandDustDraw), "WhirlsandDust")]
[JsonDerivedType(typeof(Ff7BattlePrimaryWhirlsandShadowDraw), "WhirlsandShadow")]
[JsonDerivedType(typeof(Ff7BattlePrimaryTimeDamageDraw), "TimeDamage")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBlasterDraw), "Blaster")]
[JsonDerivedType(typeof(Ff7BattlePrimaryPeacockDraw), "Peacock")]
[JsonDerivedType(typeof(Ff7BattlePrimaryDiamondFlashModelDraw), "DiamondFlashModel")]
[JsonDerivedType(typeof(Ff7BattlePrimaryDiamondFlashSpriteDraw), "DiamondFlashSprite")]
[JsonDerivedType(typeof(Ff7BattlePrimaryConfuMissileModelDraw), "ConfuMissileModel")]
[JsonDerivedType(typeof(Ff7BattlePrimaryConfuMissileSpriteDraw), "ConfuMissileSprite")]
[JsonDerivedType(typeof(Ff7BattlePrimaryConfuMissileSparkDraw), "ConfuMissileSpark")]
[JsonDerivedType(typeof(Ff7BattlePrimaryShowerDraw), "Shower")]
[JsonDerivedType(typeof(Ff7BattlePrimaryAireTamStormParticlesDraw), "AireTamStormParticles")]
[JsonDerivedType(typeof(Ff7BattlePrimaryAireTamStormStripDraw), "AireTamStormStrip")]
[JsonDerivedType(typeof(Ff7BattlePrimaryAireTamStormModelDraw), "AireTamStormModel")]
[JsonDerivedType(typeof(Ff7BattlePrimaryAbnormalBreathDraw), "AbnormalBreath")]
[JsonDerivedType(typeof(Ff7BattlePrimaryEmeraldBeamModelDraw), "EmeraldBeamModel")]
[JsonDerivedType(typeof(Ff7BattlePrimaryEmeraldBeamSpriteDraw), "EmeraldBeamSprite")]
[JsonDerivedType(typeof(Ff7BattlePrimaryCrawlerBreathDraw), "CrawlerBreath")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFallingRocksDraw), "FallingRocks")]
[JsonDerivedType(typeof(Ff7BattlePrimaryEmeraldLaserModelDraw), "EmeraldLaserModel")]
[JsonDerivedType(typeof(Ff7BattlePrimaryEmeraldLaserSpriteDraw), "EmeraldLaserSprite")]
[JsonDerivedType(typeof(Ff7BattlePrimaryShotSpriteDraw), "ShotSprite")]
[JsonDerivedType(typeof(Ff7BattlePrimaryShotModelDraw), "ShotModel")]
[JsonDerivedType(typeof(Ff7BattlePrimaryIcicleDropDraw), "IcicleDrop")]
[JsonDerivedType(typeof(Ff7BattlePrimaryShieldThrowDraw), "ShieldThrow")]
[JsonDerivedType(typeof(Ff7BattlePrimaryTarotStarModelDraw), "TarotStarModel")]
[JsonDerivedType(typeof(Ff7BattlePrimaryTarotStarSpriteDraw), "TarotStarSprite")]
[JsonDerivedType(typeof(Ff7BattlePrimaryCardSuitModelDraw), "CardSuitModel")]
[JsonDerivedType(typeof(Ff7BattlePrimaryCardSuitSpriteDraw), "CardSuitSprite")]
[JsonDerivedType(typeof(Ff7BattlePrimaryCardModelDraw), "CardModel")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBombBlastDraw), "BombBlast")]
[JsonDerivedType(typeof(Ff7BattlePrimaryTriangleAttackModelDraw), "TriangleAttackModel")]
[JsonDerivedType(typeof(Ff7BattlePrimaryTriangleAttackSpriteDraw), "TriangleAttackSprite")]
[JsonDerivedType(typeof(Ff7BattlePrimaryRefuseModelDraw), "RefuseModel")]
[JsonDerivedType(typeof(Ff7BattlePrimaryRefuseSpriteDraw), "RefuseSprite")]
[JsonDerivedType(typeof(Ff7BattlePrimaryScatterBeamModelDraw), "ScatterBeamModel")]
[JsonDerivedType(typeof(Ff7BattlePrimaryScatterBeamSpriteDraw), "ScatterBeamSprite")]
[JsonDerivedType(typeof(Ff7BattlePrimaryVacuumDraw), "Vacuum")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFrozenModelDraw), "FrozenModel")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFrozenSpriteDraw), "FrozenSprite")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFrozenShellDraw), "FrozenShell")]
[JsonDerivedType(typeof(Ff7BattlePrimaryWaterballDraw), "Waterball")]
[JsonDerivedType(typeof(Ff7BattlePrimaryAero3Draw), "Aero3")]
[JsonDerivedType(typeof(Ff7BattlePrimaryWLaserDraw), "WLaser")]
[JsonDerivedType(typeof(Ff7BattlePrimaryWaterGunModelDraw), "WaterGunModel")]
[JsonDerivedType(typeof(Ff7BattlePrimaryWaterGunSpriteDraw), "WaterGunSprite")]
[JsonDerivedType(typeof(Ff7BattlePrimaryRockTossDraw), "RockToss")]
[JsonDerivedType(typeof(Ff7BattlePrimaryGoldCoinDraw), "GoldCoin")]
[JsonDerivedType(typeof(Ff7BattlePrimaryGeyserFlashDraw), "GeyserFlash")]
[JsonDerivedType(typeof(Ff7BattlePrimaryStoneStareModelDraw), "StoneStareModel")]
[JsonDerivedType(typeof(Ff7BattlePrimaryStoneStareSpriteDraw), "StoneStareSprite")]
[JsonDerivedType(typeof(Ff7BattlePrimaryStoneStareFractureDraw), "StoneStareFracture")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBadMouthDraw), "BadMouth")]
[JsonDerivedType(typeof(Ff7BattlePrimaryGrudgeDraw), "Grudge")]
[JsonDerivedType(typeof(Ff7BattlePrimaryEruptionDraw), "Eruption")]
[JsonDerivedType(typeof(Ff7BattlePrimaryAutumnLeavesDraw), "AutumnLeaves")]
[JsonDerivedType(typeof(Ff7BattlePrimaryHarrierModelDraw), "HarrierModel")]
[JsonDerivedType(typeof(Ff7BattlePrimaryHarrierSpriteDraw), "HarrierSprite")]
[JsonDerivedType(typeof(Ff7BattlePrimaryHarrierLaunchDraw), "HarrierLaunch")]
[JsonDerivedType(typeof(Ff7BattlePrimarySouthernCrossDraw), "SouthernCross")]
[JsonDerivedType(typeof(Ff7BattlePrimaryPetrifiedFrogModelDraw), "PetrifiedFrogModel")]
[JsonDerivedType(typeof(Ff7BattlePrimaryPetrifiedFrogSpriteDraw), "PetrifiedFrogSprite")]
[JsonDerivedType(typeof(Ff7BattlePrimaryUltrasoundDraw), "Ultrasound")]
[JsonDerivedType(typeof(Ff7BattlePrimaryUltimaBeamModelDraw), "UltimaBeamModel")]
[JsonDerivedType(typeof(Ff7BattlePrimaryUltimaBeamSpriteDraw), "UltimaBeamSprite")]
[JsonDerivedType(typeof(Ff7BattlePrimaryUltimaBeamFlashDraw), "UltimaBeamFlash")]
[JsonDerivedType(typeof(Ff7BattlePrimarySmokeBulletSpriteDraw), "SmokeBulletSprite")]
[JsonDerivedType(typeof(Ff7BattlePrimarySmokeBulletCloudDraw), "SmokeBulletCloud")]
[JsonDerivedType(typeof(Ff7BattlePrimarySandgunDraw), "Sandgun")]
[JsonDerivedType(typeof(Ff7BattlePrimaryPollenDraw), "Pollen")]
[JsonDerivedType(typeof(Ff7BattlePrimaryGrandSparkModelDraw), "GrandSparkModel")]
[JsonDerivedType(typeof(Ff7BattlePrimaryGrandSparkSpriteDraw), "GrandSparkSprite")]
[JsonDerivedType(typeof(Ff7BattlePrimaryGrandSparkFlashDraw), "GrandSparkFlash")]
[JsonDerivedType(typeof(Ff7BattlePrimaryJammerModelDraw), "JammerModel")]
[JsonDerivedType(typeof(Ff7BattlePrimaryJammerSpriteDraw), "JammerSprite")]
[JsonDerivedType(typeof(Ff7BattlePrimaryEyeFlashDraw), "EyeFlash")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBigWaveDraw), "BigWave")]
[JsonDerivedType(typeof(Ff7BattlePrimaryThunderModelDraw), "ThunderModel")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFascinationModelDraw), "FascinationModel")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFascinationSpriteDraw), "FascinationSprite")]
[JsonDerivedType(typeof(Ff7BattlePrimaryPoisonBreathDraw), "PoisonBreath")]
[JsonDerivedType(typeof(Ff7BattlePrimaryColdBreathDraw), "ColdBreath")]
[JsonDerivedType(typeof(Ff7BattlePrimarySelfDestructDraw), "SelfDestruct")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFlyingSickleModelDraw), "FlyingSickleModel")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFlyingSickleSpriteDraw), "FlyingSickleSprite")]
[JsonDerivedType(typeof(Ff7BattlePrimaryStigmaSpriteDraw), "StigmaSprite")]
[JsonDerivedType(typeof(Ff7BattlePrimaryStigmaModelDraw), "StigmaModel")]
[JsonDerivedType(typeof(Ff7BattlePrimaryGoblinPunchSpriteDraw), "GoblinPunchSprite")]
[JsonDerivedType(typeof(Ff7BattlePrimaryGoblinPunchLinesDraw), "GoblinPunchLines")]
[JsonDerivedType(typeof(Ff7BattlePrimaryLightShellDraw), "LightShell")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFireballMeshDraw), "FireballMesh")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFireballSpriteDraw), "FireballSprite")]
[JsonDerivedType(typeof(Ff7BattlePrimaryPandoraModelDraw), "PandoraModel")]
[JsonDerivedType(typeof(Ff7BattlePrimaryPandoraLinesDraw), "PandoraLines")]
[JsonDerivedType(typeof(Ff7BattlePrimaryPandoraShatterDraw), "PandoraShatter")]
[JsonDerivedType(typeof(Ff7BattlePrimaryQuestionMarksModelDraw), "QuestionMarksModel")]
[JsonDerivedType(typeof(Ff7BattlePrimaryQuestionMarksSparkDraw), "QuestionMarksSpark")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBetaDraw), "Beta")]
[JsonDerivedType(typeof(Ff7BattlePrimaryDragonFangMeshDraw), "DragonFangMesh")]
[JsonDerivedType(typeof(Ff7BattlePrimaryDragonFangSpriteDraw), "DragonFangSprite")]
[JsonDerivedType(typeof(Ff7BattlePrimaryHomingDraw), "Homing")]
[JsonDerivedType(typeof(Ff7BattlePrimaryShadowFlareDraw), "ShadowFlare")]
[JsonDerivedType(typeof(Ff7BattlePrimaryMagicBreathDraw), "MagicBreath")]
[JsonDerivedType(typeof(Ff7BattlePrimaryDragonForceDraw), "DragonForce")]
[JsonDerivedType(typeof(Ff7BattlePrimaryTrineDraw), "Trine")]
[JsonDerivedType(typeof(Ff7BattlePrimaryEscapeDraw), "Escape")]
[JsonDerivedType(typeof(Ff7BattlePrimaryNapalmMeshDraw), "NapalmMesh")]
[JsonDerivedType(typeof(Ff7BattlePrimaryNapalmSpriteDraw), "NapalmSprite")]
[JsonDerivedType(typeof(Ff7BattlePrimaryTornadoDraw), "Tornado")]
[JsonDerivedType(typeof(Ff7BattlePrimaryRemoveDraw), "Remove")]
[JsonDerivedType(typeof(Ff7BattlePrimaryCometMeshDraw), "CometMesh")]
[JsonDerivedType(typeof(Ff7BattlePrimaryCometSparkDraw), "CometSpark")]
[JsonDerivedType(typeof(Ff7BattlePrimaryCometExplosionDraw), "CometExplosion")]
[JsonDerivedType(typeof(Ff7BattlePrimaryUltimaDraw), "Ultima")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFullCureModelDraw), "FullCureModel")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFullCureLightDraw), "FullCureLight")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFlareDraw), "Flare")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFreezeMeshDraw), "FreezeMesh")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFreezeSpriteDraw), "FreezeSprite")]
[JsonDerivedType(typeof(Ff7BattlePrimaryLevel4SuicideDraw), "Level4Suicide")]
[JsonDerivedType(typeof(Ff7BattlePrimaryShieldDraw), "Shield")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFrogSongDraw), "FrogSong")]
[JsonDerivedType(typeof(Ff7BattlePrimaryIce3LensDraw), "Ice3Lens")]
[JsonDerivedType(typeof(Ff7BattlePrimaryIce3BurstDraw), "Ice3Burst")]
[JsonDerivedType(typeof(Ff7BattlePrimaryIce3SmokeDraw), "Ice3Smoke")]
[JsonDerivedType(typeof(Ff7BattlePrimaryAreaDemiDraw), "AreaDemi")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBarrageDraw), "Barrage")]
[JsonDerivedType(typeof(Ff7BattlePrimaryMagicHammerDraw), "MagicHammer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryIce3ModelDraw), "Ice3Model")]
[JsonDerivedType(typeof(Ff7BattlePrimaryIce3ShardsDraw), "Ice3Shards")]
[JsonDerivedType(typeof(Ff7BattlePrimaryIce3CloudDraw), "Ice3Cloud")]
[JsonDerivedType(typeof(Ff7BattlePrimaryGravityDraw), "Gravity")]
[JsonDerivedType(typeof(Ff7BattlePrimaryLevel5DeathDraw), "Level5Death")]
[JsonDerivedType(typeof(Ff7BattlePrimaryChocobuckleDraw), "Chocobuckle")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFire3MeshDraw), "Fire3Mesh")]
[JsonDerivedType(typeof(Ff7BattlePrimaryFire3LightDraw), "Fire3Light")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBreakDraw), "Break")]
[JsonDerivedType(typeof(Ff7BattlePrimaryDeathSentenceDraw), "DeathSentence")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBioSpriteDraw), "BioSprite")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBioGridDraw), "BioGrid")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBioModelDraw), "BioModel")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBolt3MeshDraw), "Bolt3Mesh")]
[JsonDerivedType(typeof(Ff7BattlePrimaryBolt3SpriteDraw), "Bolt3Sprite")]
[JsonDerivedType(typeof(Ff7BattlePrimaryDeathMagicDraw), "DeathMagic")]
[JsonDerivedType(typeof(Ff7BattlePrimaryItemMistDraw), "ItemMist")]
[JsonDerivedType(typeof(Ff7BattlePrimaryQuakeLayerDraw), "QuakeLayer")]
[JsonDerivedType(typeof(Ff7BattlePrimaryLife2MeshDraw), "Life2Mesh")]
[JsonDerivedType(typeof(Ff7BattlePrimaryLife2SparkDraw), "Life2Spark")]
[JsonDerivedType(typeof(Ff7BattlePrimaryConfusionDraw), "Confusion")]
[JsonDerivedType(typeof(Ff7BattlePrimaryGreensDraw), "Greens")]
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
[JsonDerivedType(typeof(Ff7BattlePrimaryLaserCannonFlareDraw), "LaserCannonFlareSprite")]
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
[JsonDerivedType(typeof(Ff7BattlePrimaryThrowSpearTrailDraw), "ThrowSpearTrail")]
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


public sealed record Ff7BattlePrimaryContext(Func<int, int, Vector3, Vector3> ActorPoint, Func<int, BattleRotationWords> ActorRotation, Func<int, int> CollisionRadius, Func<int> NextCrt, Func<int, int>? BoneCount = null, Func<int, int, Vector3>? JointPoint = null, Func<int, int, int>? JointSelector = null, Func<int, Vector3, Vector3>? WeaponPoint = null, Func<int, Ff7BattleActorModelModifiers>? ActorModel = null, Func<int, short>? ActorRootZ = null, Func<int, short>? ActorHomeZ = null)
{
    public Ff7BattleActorDeathResources? ActorDeathResources { get; init; }
    public IReadOnlyList<Ff7BattleHitmarkDefinition>? Hitmarks { get; init; }
    public ushort? ModelMask { get; init; }
    public Func<Ff7BattleQuakeEmissionTables>? QuakeEmissionTables { get; init; }
    public Func<Ff7BattleIce3Tables>? Ice3Tables { get; init; }
    public Func<Ff7BattleBetaField>? BetaField { get; init; }
    public Func<Ff7BattleShadowFlareTables>? ShadowFlareTables { get; init; }
    public Func<ushort, Vector3>? TargetMaskCenter { get; init; }
    public Func<int, BattleShadowParameters>? ShadowParameters { get; init; }
    public Ff7BattleEffectPose? EffectPose { get; init; }
    public Func<IReadOnlyList<short>>? FinalDissolveFlashes { get; init; }
    public Func<Ff7BattleTentacleGround>? TentacleGround { get; init; }
    public Func<IReadOnlyList<Ff7BattleParticlePoint>>? IfritFlight { get; init; }
    public Func<Ff7BattleSummonTerrain>? RamuhRock { get; init; }
    public Func<Ff7BattleHadesField>? HadesField { get; init; }
    public Func<Ff7BattleTypoonLayout>? TypoonLayout { get; init; }
    public Func<IReadOnlyList<Ff7BattleParticlePoint>>? NeoBahamutRim { get; init; }
    public Func<(Ff7BattleParticlePoint Orbit, Ff7BattleParticlePoint Focus)>? SuperNovaProjection { get; init; }
    public Func<int, int>? BaseCollisionRadius { get; init; }
    public Func<int, int>? ActorScale { get; init; }
    public Func<int, (ushort X, ushort Z)>? ShadowScale { get; init; }
    public Func<int, Vector3>? ActorRoot { get; init; }
    public Func<int, short>? ActorHomeYaw { get; init; }
    public Func<int, int, Vector3>? BonePosition { get; init; }
    public Func<int, int, BattleRotationWords>? JointRotation { get; init; }
    public Func<int, BattleRotationWords>? WeaponRotation { get; init; }
    public Func<int, Vector3, Vector3>? SummonPoint { get; init; }
    public Func<int, Matrix4x4>? SummonJoint { get; init; }
    public Func<int, int, int, Vector3, Vector3>? KnightPoint { get; init; }
    public Func<int, int, (int Scale, int Transparency, Vector3 Position)?>? KnightPose { get; init; }
    public Func<Vector3>? SummonRoot { get; init; }
    public Func<SceneCameraPlacement>? CurrentCamera { get; init; }
    public Func<SceneCameraPlacement>? ScriptCamera { get; init; }
    public Func<Vector3, byte>? PointPan { get; init; }

    public int UnscaledRadius(int slot) => (BaseCollisionRadius ?? CollisionRadius)(slot);
}
public sealed record Ff7BattlePrimarySoundRelease(ushort Sound, int QueueBank);
public sealed record Ff7BattlePrimaryHitmark(int Target, int Style, int Scale = 4096);
public sealed record Ff7BattlePrimaryReactionReceipt(int Target, bool RespectDeathMask)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ushort? AttackId { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public byte? Row { get; init; }
}

public sealed record Ff7BattlePrimaryState
{
    private static readonly IReadOnlyList<Ff7BattlePrimaryCallback?> EmptySlots = Array.AsReadOnly(new Ff7BattlePrimaryCallback?[Ff7BattlePrimaryEffects.Capacity]);
    public IReadOnlyList<Ff7BattlePrimaryCallback?> Slots { get; init; } = EmptySlots;
    public IReadOnlyList<Ff7BattlePrimaryDraw> Draws { get; init; } = [];
    public IReadOnlyList<ushort> SoundIds { get; init; } = [];
    public IReadOnlyList<Ff7BattlePrimarySoundRelease> SoundReleases { get; init; } = [];
    public IReadOnlyList<Ff7BattlePrimaryHitmark> Hitmarks { get; init; } = [];
    public IReadOnlyList<Ff7BattlePrimaryReactionReceipt> TargetReactions { get; init; } = [];
    public Ff7BattleSearchScopeBasis? BeamGunBasis { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public short BreakYaw { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int KnightsStagesCompleted { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int PhoenixRayAngle { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ulong? SlotMuzzles { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public short TifaLandingHeight { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public Ff7BattleVortexField? FinishingVortex { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public Ff7BattleSearchScopeBasis? GreatGospelSky { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public Ff7BattleHammerblowOrigin? HammerblowOrigin { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public byte BigBrawlRow { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool SuperNovaRockDrag { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public Ff7BattleFinalStage FinalStage { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public Ff7BattleAtomicRayState? AtomicRay { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool GlassBroken { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public short StardustMarchFrame { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public Ff7BattleBlasterState? Blaster { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public short SearchCounter { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public short OilAlpha { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public Ff7BattleWaterGunState? Oil { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public Ff7BattleCrawlerBreathState? CrawlerBreath { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool FallingRocksAlternate { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public short WheelFade { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public Ff7BattleShieldThrowGlobals ShieldThrow { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public Ff7BattleTriangleLevels TriangleLevels { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public Ff7BattleVacuumField? Vacuum { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public Ff7BattleUltimaBeamState? BigBreath { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public Ff7BattleColdSnapState? ColdSnap { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public Ff7BattleWaterballField? Waterball { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public Ff7BattleAeroField? Aero { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public short TornadeWaveYaw { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public Ff7BattleWaterGunState? WaterGun { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public Ff7BattleRockTossField? RockToss { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public Ff7BattleGeyserLevels GeyserLevels { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public Ff7BattleBadMouthField? BadMouth { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public Ff7BattleStoneStareState? StoneStare { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public short EruptionRed { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public Ff7BattleHarrierAim? HarrierAim { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public short BigSoundIntensity { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public short PetrifiedFrogCounter { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public Ff7BattleUltimaBeamState? UltimaBeam { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public Ff7BattleSearchScopeBasis? PetrifiedFrogAim { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public Ff7BattlePollenField? Pollen { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public Ff7BattleGrandSparkState? GrandSpark { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public short JammerIntensity { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public Ff7BattleColdBreathState? ColdBreath { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public Ff7BattleBraverPoint? BetaOffset { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public short DragonFangDecay { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public short TornadoYaw { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool FlareDimmed { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool HideScene { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ushort SceneActorMask { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public Ff7BattleCometSpin CometSpin { get; init; }
    public byte FrogSongBrightness { get; init; } = 128;
    public short ChocobuckleFacingX { get; init; }
    public short ChocobuckleFacingZ { get; init; } = -4096;
    public Ff7BattleBubblePool Bubbles { get; init; } = new();
    public Ff7BattleWaveGlobals WaveGlobals { get; init; } = new();
    public Ff7BattleEnergyBallGlobals EnergyBallGlobals { get; init; } = new();
    public IReadOnlyList<Ff7BattlePrimaryPositionedSound> PositionedSounds { get; init; } = [];
    public IReadOnlyList<Ff7BattleBraverPoint> WaveSparks { get; init; } = [];
    [JsonPropertyName("TailLaserSecondaries")]
    public IReadOnlyList<Ff7BattleSecondaryCallback> SecondaryCallbacks { get; init; } = [];
    public short CameraFocusYDelta { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ClearCameraActiveAction { get; init; }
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
    public Ff7BattleSilkLinePool SilkLines { get; init; } = EmptySilkLines;
    public Ff7BattleSandgunField Sandgun { get; init; } = EmptySandgun;
    private static readonly Ff7BattleSilkLinePool EmptySilkLines = new();
    private static readonly Ff7BattleSandgunField EmptySandgun = new();
    [JsonIgnore]
    public Ff7BattleStageFadeState StageFade => ResolveStageFade(null);

    public Ff7BattleStageFadeState ResolveStageFade(Ff7BattleStageFadeState? previous)
    {
        Ff7BattleStageFadeRamp? ramp = null;
        for (int index = 0; index < Slots.Count; index++)
        {
            if (Slots[index] is Ff7BattlePrimaryStageFade fade)
            {
                ramp = fade.Ramp;
                break;
            }
        }
        if (previous is not null && previous.Red == StageRed && previous.Green == StageGreen && previous.Blue == StageBlue && previous.Transparency == StageTransparency && previous.Ramp == ramp)
        {
            return previous;
        }
        return new(StageRed, StageGreen, StageBlue, StageTransparency, ramp);
    }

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

    private static Ff7BattlePrimaryState ScheduleWithRelease(Ff7BattlePrimaryState state, Ff7BattlePrimaryCallback callback)
    {
        PrimaryPass pass = new(state, null);
        pass.Allocate(new Ff7BattlePrimaryResourceRelease { Owner = callback.Owner });
        pass.Allocate(callback);
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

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
                FinalStage = state.FinalStage.Advance(),
                Draws = [],
                SoundIds = [],
                SoundReleases = [],
                Hitmarks = [],
                TargetReactions = [],
                PositionedSounds = [],
                WaveSparks = [],
                SecondaryCallbacks = [],
                CameraFocusYDelta = 0,
                ClearCameraActiveAction = false,
                ActorWrites = [],
                ActorSounds = [],
                BossDeathShakes = [],
                ActionTitle = null,
                ImpactTargets = 0
            };
        }
        PrimaryPass pass = new(state, context) { FinalStage = state.FinalStage.Advance() };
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

    private static Ff7BattlePrimaryCallback? ReleaseWhenIdle(Ff7BattlePrimaryCallback callback, PrimaryPass pass, byte restoreStageFrames)
    {
        // The native packet buffer occupies one slot until the other callbacks drain.
        for (int index = 0; index < pass.Slots.Length; index++)
        {
            if (index != pass.Cursor && pass.Slots[index] is not null and not Ff7BattlePrimaryResourceRelease)
            {
                return callback;
            }
        }
        if (restoreStageFrames > 0)
        {
            pass.FadeTo(0, restoreStageFrames);
        }
        return null;
    }

    private static Ff7BattlePrimaryCallback? Execute(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        switch (callback)
        {
            case Ff7BattlePrimaryResourceRelease release:
                return ReleaseWhenIdle(release, pass, release.RestoreStageFrames);
            case Ff7BattlePrimaryAqualungInitializer:
            case Ff7BattlePrimaryAqualungController:
            case Ff7BattlePrimaryAqualungPair:
                return ExecuteAqualung(callback, pass);
            case Ff7BattlePrimaryBadBreathInitializer:
            case Ff7BattlePrimaryBadBreathController:
            case Ff7BattlePrimaryBadBreathCloud:
                return ExecuteBadBreath(callback, pass);
            case Ff7BattlePrimaryFlameThrowerController:
            case Ff7BattlePrimaryRollingFireController:
            case Ff7BattlePrimaryTwinFlameController:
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
            case Ff7BattlePrimaryLife2Controller:
            case Ff7BattlePrimaryLife2Fade:
            case Ff7BattlePrimaryLife2Angel:
            case Ff7BattlePrimaryLife2Mesh:
            case Ff7BattlePrimaryLife2Spark:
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
            case Ff7BattlePrimaryGreensController:
                return ExecuteGreens(callback, pass);
            case Ff7BattlePrimaryConfusionInitializer:
            case Ff7BattlePrimaryConfusionController:
            case Ff7BattlePrimaryConfusionEmitter:
            case Ff7BattlePrimaryConfusionParticle:
                return ExecuteConfusion(callback, pass);
            case Ff7BattlePrimaryQuakeInitializer:
            case Ff7BattlePrimaryQuakeLauncher:
            case Ff7BattlePrimaryQuakeRing:
            case Ff7BattlePrimaryQuakeTerrain:
            case Ff7BattlePrimaryQuakeDebris:
                return ExecuteGreaterQuake(callback, pass);
            case Ff7BattlePrimaryItemMistController:
            case Ff7BattlePrimaryItemMistParticle:
                return ExecuteItemMist(callback, pass);
            case Ff7BattlePrimaryDeathMagicInitializer:
            case Ff7BattlePrimaryDeathMagicEmitter:
            case Ff7BattlePrimaryDeathMagicController:
            case Ff7BattlePrimaryDeathMagicParticle:
                return ExecuteDeathMagic(callback, pass);
            case Ff7BattlePrimaryBolt3Controller:
            case Ff7BattlePrimaryBolt3Stone:
            case Ff7BattlePrimaryBolt3Lightning:
            case Ff7BattlePrimaryBolt3Spark:
            case Ff7BattlePrimaryBolt3Ring:
            case Ff7BattlePrimaryBolt3Column:
                return ExecuteBolt3(callback, pass);
            case Ff7BattlePrimaryBioController:
            case Ff7BattlePrimaryBioArea:
            case Ff7BattlePrimaryBioEmitter:
            case Ff7BattlePrimaryBioSprite:
            case Ff7BattlePrimaryBioGrid:
            case Ff7BattlePrimaryBioModel:
                return ExecuteBio(callback, pass);
            case Ff7BattlePrimaryDeathSentenceInitializer:
            case Ff7BattlePrimaryDeathSentenceController:
            case Ff7BattlePrimaryRoulette:
                return ExecuteDeathSentence(callback, pass);
            case Ff7BattlePrimaryBreakController:
            case Ff7BattlePrimaryBreakLayer:
                return ExecuteBreak(callback, pass);
            case Ff7BattlePrimaryFire3Initializer:
            case Ff7BattlePrimaryFire3Controller:
            case Ff7BattlePrimaryFire3Pulse:
            case Ff7BattlePrimaryFire3Emitter:
            case Ff7BattlePrimaryFire3Particle:
            case Ff7BattlePrimaryFire3Mesh:
                return ExecuteFire3(callback, pass);
            case Ff7BattlePrimaryChocobuckleInitializer:
            case Ff7BattlePrimaryChocobuckleController:
            case Ff7BattlePrimaryChocobuckleEmitter:
            case Ff7BattlePrimaryChocobuckleParticle:
                return ExecuteChocobuckle(callback, pass);
            case Ff7BattlePrimaryLevel5DeathStage:
            case Ff7BattlePrimaryLevel5DeathLayer:
                return ExecuteLevel5Death(callback, pass);
            case Ff7BattlePrimaryGravityController:
            case Ff7BattlePrimaryGravityProjectile:
            case Ff7BattlePrimaryGravityParticle:
            case Ff7BattlePrimaryGravityStreaks:
                return ExecuteGreaterDemi(callback, pass);
            case Ff7BattlePrimaryIce3Initializer:
            case Ff7BattlePrimaryIce3Intro:
            case Ff7BattlePrimaryIce3Cloud:
            case Ff7BattlePrimaryIce3Controller:
            case Ff7BattlePrimaryIce3Spire:
            case Ff7BattlePrimaryIce3Crystal:
            case Ff7BattlePrimaryIce3Flash:
                return ExecuteIce3(callback, pass);
            case Ff7BattlePrimaryMagicHammerController:
            case Ff7BattlePrimaryMagicHammerEmitter:
            case Ff7BattlePrimaryMagicHammerParticle:
                return ExecuteMagicHammer(callback, pass);
            case Ff7BattlePrimaryBarrageInitializer:
            case Ff7BattlePrimaryBarrageController:
            case Ff7BattlePrimaryBarrageSprite:
                return ExecuteBarrage(callback, pass);
            case Ff7BattlePrimaryAreaDemiController:
            case Ff7BattlePrimaryAreaDemiParticle:
                return ExecuteAreaDemi(callback, pass);
            case Ff7BattlePrimaryIce3Area:
            case Ff7BattlePrimaryIce3Burst:
            case Ff7BattlePrimaryIce3Lens:
            case Ff7BattlePrimaryIce3Ring:
            case Ff7BattlePrimaryIce3Emitter:
            case Ff7BattlePrimaryIce3Smoke:
                return ExecuteAreaIce3(callback, pass);
            case Ff7BattlePrimaryFrogSongInitializer:
            case Ff7BattlePrimaryFrogSongController:
            case Ff7BattlePrimaryFrogSongEmitter:
            case Ff7BattlePrimaryFrogSongNote:
            case Ff7BattlePrimaryFrogSongBurst:
                return ExecuteFrogSong(callback, pass);
            case Ff7BattlePrimaryShieldController:
            case Ff7BattlePrimaryShieldLayer:
                return ExecuteShield(callback, pass);
            case Ff7BattlePrimaryLevel4SuicideController:
            case Ff7BattlePrimaryLevel4SuicideBurst:
                return ExecuteLevel4Suicide(callback, pass);
            case Ff7BattlePrimaryFreezeController:
            case Ff7BattlePrimaryFreezeEmitter:
            case Ff7BattlePrimaryFreezeSnow:
            case Ff7BattlePrimaryFreezeMesh:
            case Ff7BattlePrimaryFreezeMist:
                return ExecuteFreeze(callback, pass);
            case Ff7BattlePrimaryFlareController:
            case Ff7BattlePrimaryFlareParticle:
                return ExecuteFlare(callback, pass);
            case Ff7BattlePrimaryFullCurePool:
            case Ff7BattlePrimaryFullCureController:
            case Ff7BattlePrimaryFullCureEmitter:
            case Ff7BattlePrimaryFullCureMesh:
                return ExecuteFullCure(callback, pass);
            case Ff7BattlePrimaryUltimaController:
            case Ff7BattlePrimaryUltimaLayer:
                return ExecuteUltima(callback, pass);
            case Ff7BattlePrimaryCometShower:
            case Ff7BattlePrimaryCometController:
            case Ff7BattlePrimaryCometFlight:
            case Ff7BattlePrimaryCometSpark:
            case Ff7BattlePrimaryCometImpact:
            case Ff7BattlePrimaryCometStone:
            case Ff7BattlePrimaryCometExplosion:
            case Ff7BattlePrimaryCometFlash:
                return ExecuteComet(callback, pass);
            case Ff7BattlePrimaryRemoveController:
            case Ff7BattlePrimaryRemoveFloor:
            case Ff7BattlePrimaryRemoveParticle:
            case Ff7BattlePrimaryRemoveVortex:
            case Ff7BattlePrimaryRemoveActor:
                return ExecuteRemove(callback, pass);
            case Ff7BattlePrimaryTornadoController:
            case Ff7BattlePrimaryTornadoLayer:
                return ExecuteTornado(callback, pass);
            case Ff7BattlePrimaryNapalmController:
            case Ff7BattlePrimaryNapalmTrail:
            case Ff7BattlePrimaryNapalmFlight:
            case Ff7BattlePrimaryNapalmSprite:
            case Ff7BattlePrimaryNapalmBlast:
                return ExecuteNapalm(callback, pass);
            case Ff7BattlePrimaryEscapeController:
            case Ff7BattlePrimaryEscapeHide:
                return ExecuteEscape(callback, pass);
            case Ff7BattlePrimaryTrineController effect:
                return ExecuteTrine(effect, pass);
            case Ff7BattlePrimaryDragonForceController:
            case Ff7BattlePrimaryDragonForceLayer:
                return ExecuteDragonForce(callback, pass);
            case Ff7BattlePrimaryMagicBreathInitializer:
            case Ff7BattlePrimaryMagicBreathController:
            case Ff7BattlePrimaryMagicBreathBurst:
                return ExecuteMagicBreath(callback, pass);
            case Ff7BattlePrimaryShadowFlareController:
            case Ff7BattlePrimaryShadowFlareEmitter:
            case Ff7BattlePrimaryShadowFlareParticle:
            case Ff7BattlePrimaryShadowFlareBurst:
                return ExecuteShadowFlare(callback, pass);
            case Ff7BattlePrimaryHomingController:
            case Ff7BattlePrimaryHomingFlight:
            case Ff7BattlePrimaryHomingImpact:
                return ExecuteHoming(callback, pass);
            case Ff7BattlePrimaryDragonFangController:
            case Ff7BattlePrimaryDragonFangLayer:
                return ExecuteDragonFang(callback, pass);
            case Ff7BattlePrimaryBetaController:
            case Ff7BattlePrimaryBetaLayer:
                return ExecuteBeta(callback, pass);
            case Ff7BattlePrimaryQuestionMarksInitializer:
            case Ff7BattlePrimaryQuestionMarksController:
            case Ff7BattlePrimaryQuestionMarksEmitter:
            case Ff7BattlePrimaryQuestionMarksSpark:
                return ExecuteQuestionMarks(callback, pass);
            case Ff7BattlePrimaryPandoraController:
            case Ff7BattlePrimaryPandoraStars:
            case Ff7BattlePrimaryPandoraModel:
            case Ff7BattlePrimaryPandoraShatter:
                return ExecutePandora(callback, pass);
            case Ff7BattlePrimaryFireballController:
            case Ff7BattlePrimaryFireballFlight:
            case Ff7BattlePrimaryFireballFragment:
                return ExecuteFireball(callback, pass);
            case Ff7BattlePrimaryLightShellController:
            case Ff7BattlePrimaryLightShellLayer:
                return ExecuteLightShell(callback, pass);
            case Ff7BattlePrimaryGoblinPunchInitializer:
            case Ff7BattlePrimaryGoblinPunchController:
            case Ff7BattlePrimaryGoblinPunchSprite:
            case Ff7BattlePrimaryGoblinPunchLines:
            case Ff7BattlePrimaryGoblinPunchFlash:
                return ExecuteGoblinPunch(callback, pass);
            case Ff7BattlePrimaryStigmaController:
            case Ff7BattlePrimaryStigmaCamera:
            case Ff7BattlePrimaryStigmaShake:
            case Ff7BattlePrimaryStigmaParticle:
            case Ff7BattlePrimaryStigmaModel:
                return ExecuteStigma(callback, pass);
            case Ff7BattlePrimaryFlyingSickleController:
            case Ff7BattlePrimaryFlyingSickleFlight:
            case Ff7BattlePrimaryFlyingSickleSprite:
                return ExecuteFlyingSickle(callback, pass);
            case Ff7BattlePrimarySelfDestructController:
            case Ff7BattlePrimarySelfDestructBurst:
                return ExecuteSelfDestruct(callback, pass);
            case Ff7BattlePrimaryColdBreathController:
            case Ff7BattlePrimaryColdBreathLayer:
                return ExecuteColdBreath(callback, pass);
            case Ff7BattlePrimaryPoisonBreathController:
            case Ff7BattlePrimaryPoisonBreathEmitter:
            case Ff7BattlePrimaryPoisonBreathSprite:
                return ExecutePoisonBreath(callback, pass);
            case Ff7BattlePrimaryFascinationFade:
            case Ff7BattlePrimaryFascinationController:
            case Ff7BattlePrimaryFascinationFlight:
            case Ff7BattlePrimaryFascinationSprite:
                return ExecuteFascination(callback, pass);
            case Ff7BattlePrimaryThunderController:
            case Ff7BattlePrimaryThunderSweep:
            case Ff7BattlePrimaryThunderBeam:
            case Ff7BattlePrimaryThunderBlast:
                return ExecuteThunder(callback, pass);
            case Ff7BattlePrimaryBigWaveController:
            case Ff7BattlePrimaryBigWaveLayer:
                return ExecuteBigWave(callback, pass);
            case Ff7BattlePrimaryEyeFlashController:
            case Ff7BattlePrimaryEyeFlashLayer:
                return ExecuteEyeFlash(callback, pass);
            case Ff7BattlePrimaryJammerController:
            case Ff7BattlePrimaryJammerModel:
            case Ff7BattlePrimaryJammerParticle:
                return ExecuteJammer(callback, pass);
            case Ff7BattlePrimaryGrandSparkController:
            case Ff7BattlePrimaryGrandSparkTrail:
            case Ff7BattlePrimaryGrandSparkModel:
            case Ff7BattlePrimaryGrandSparkShard:
            case Ff7BattlePrimaryGrandSparkSmoke:
                return ExecuteGrandSpark(callback, pass);
            case Ff7BattlePrimaryPollenController:
            case Ff7BattlePrimarySandstormController:
            case Ff7BattlePrimaryPollenLayer:
                return ExecutePollen(callback, pass);
            case Ff7BattlePrimaryBoltBallCharge:
                return ExecuteBoltBall(callback, pass);
            case Ff7BattlePrimarySandgunController:
            case Ff7BattlePrimarySandgunLayer:
            case Ff7BattlePrimarySandgunStrand:
                return ExecuteSandgun(callback, pass);
            case Ff7BattlePrimarySmokeBulletController:
            case Ff7BattlePrimarySmokeBulletTrail:
            case Ff7BattlePrimarySmokeBulletSprite:
            case Ff7BattlePrimarySmokeBulletCloud:
                return ExecuteSmokeBullet(callback, pass);
            case Ff7BattlePrimaryUltimaBeamController:
            case Ff7BattlePrimaryUltimaBeamLayer:
            case Ff7BattlePrimaryUltimaBeamParticle:
                return ExecuteUltimaBeam(callback, pass, pass.Context!);
            case Ff7BattlePrimaryUltrasoundController:
            case Ff7BattlePrimaryUltrasoundLayer:
                return ExecuteUltrasound(callback, pass);
            case Ff7BattlePrimaryPetrifiedFrogController:
            case Ff7BattlePrimaryPetrifiedFrogBeam:
            case Ff7BattlePrimaryPetrifiedFrogGlow:
            case Ff7BattlePrimaryPetrifiedFrogSprite:
                return ExecutePetrifiedFrog(callback, pass);
            case Ff7BattlePrimarySouthernCrossController:
            case Ff7BattlePrimarySouthernCrossLayer:
                return ExecuteSouthernCross(callback, pass);
            case Ff7BattlePrimaryHarrierController:
            case Ff7BattlePrimaryHarrierLaunch:
            case Ff7BattlePrimaryHarrierSprite:
            case Ff7BattlePrimaryHarrierMissile:
                return ExecuteHarrier(callback, pass);
            case Ff7BattlePrimaryAutumnLeavesController:
            case Ff7BattlePrimaryAutumnLeavesLeaf:
                return ExecuteAutumnLeaves(callback, pass);
            case Ff7BattlePrimaryEruptionController:
            case Ff7BattlePrimaryEruptionField:
                return ExecuteEruption(callback, pass);
            case Ff7BattlePrimaryGrudgeInitializer:
            case Ff7BattlePrimaryGrudgeController:
            case Ff7BattlePrimaryGrudgeSprite:
                return ExecuteGrudge(callback, pass);
            case Ff7BattlePrimaryBadMouthController:
            case Ff7BattlePrimaryBadMouthLayer:
                return ExecuteBadMouth(callback, pass);
            case Ff7BattlePrimaryStoneStareController:
            case Ff7BattlePrimaryStoneStareLayer:
            case Ff7BattlePrimaryStoneStareSprite:
                return ExecuteStoneStare(callback, pass);
            case Ff7BattlePrimaryGeyserController:
            case Ff7BattlePrimaryGoldCoin:
                return ExecuteGeyser(callback, pass);
            case Ff7BattlePrimaryRockTossController:
            case Ff7BattlePrimaryRockTossLayer:
                return ExecuteRockToss(callback, pass);
            case Ff7BattlePrimaryWaterGunController:
            case Ff7BattlePrimaryWaterGunStream:
            case Ff7BattlePrimaryWaterGunSprite:
            case Ff7BattlePrimaryOilPuddle:
                return ExecuteWaterGun(callback, pass, pass.Context!);
            case Ff7BattlePrimaryWLaserController:
            case Ff7BattlePrimaryWLaserBeam:
                return ExecuteWLaser(callback, pass);
            case Ff7BattlePrimaryAero3Controller:
            case Ff7BattlePrimaryAero3Spiral:
                return ExecuteAero3(callback, pass);
            case Ff7BattlePrimaryWaterballController:
            case Ff7BattlePrimaryWaterballLayer:
                return ExecuteWaterball(callback, pass);
            case Ff7BattlePrimaryColdSnapController:
            case Ff7BattlePrimaryAvalancheController:
            case Ff7BattlePrimaryFrozenLayer:
            case Ff7BattlePrimaryFrozenSprite:
                return ExecuteFrozenShell(callback, pass, pass.Context!);
            case Ff7BattlePrimaryVacuumController:
            case Ff7BattlePrimaryVacuumLayer:
                return ExecuteVacuum(callback, pass);
            case Ff7BattlePrimaryScatterBeamController:
            case Ff7BattlePrimaryScatterBeamLayer:
                return ExecuteScatterBeam(callback, pass, pass.Context!);
            case Ff7BattlePrimaryRefuseController:
            case Ff7BattlePrimaryRefuseLayer:
                return ExecuteRefuse(callback, pass, pass.Context!);
            case Ff7BattlePrimaryTriangleAttackController:
            case Ff7BattlePrimaryTriangleAttackLayer:
                return ExecuteTriangleAttack(callback, pass);
            case Ff7BattlePrimaryBombBlastController:
            case Ff7BattlePrimaryBombBlastFade:
            case Ff7BattlePrimaryBombBlastLayer:
                return ExecuteBombBlast(callback, pass);
            case Ff7BattlePrimaryCardInitializer:
            case Ff7BattlePrimaryCardController:
            case Ff7BattlePrimaryCardLaunch:
            case Ff7BattlePrimaryCardReveal:
            case Ff7BattlePrimaryCardFlight:
            case Ff7BattlePrimaryCardOutcome:
                return ExecuteCard(callback, pass, pass.Context!);
            case Ff7BattlePrimaryCardSuitController:
            case Ff7BattlePrimaryCardDiamondCoin:
            case Ff7BattlePrimaryCardDiamondBurst:
                return ExecuteCardSuit(callback, pass, pass.Context!);
            case Ff7BattlePrimaryTarotStarController:
            case Ff7BattlePrimaryTarotStarLayer:
            case Ff7BattlePrimaryTarotStarStone:
            case Ff7BattlePrimaryTarotStarRay:
                return ExecuteTarotStar(callback, pass, pass.Context!);
            case Ff7BattlePrimaryShieldThrowController:
            case Ff7BattlePrimaryShieldThrowFlight:
            case Ff7BattlePrimaryShieldThrowTrail:
            case Ff7BattlePrimaryShieldThrowFlash:
                return ExecuteShieldThrow(callback, pass, pass.Context!);
            case Ff7BattlePrimaryIcicleDropController:
            case Ff7BattlePrimaryIcicleDropLayer:
                return ExecuteIcicleDrop(callback, pass);
            case Ff7BattlePrimaryShotController:
            case Ff7BattlePrimaryShotSprite:
            case Ff7BattlePrimaryShotWheel:
            case Ff7BattlePrimaryShotSeed:
                return ExecuteShot(callback, pass, pass.Context!);
            case Ff7BattlePrimaryEmeraldLaserInitializer:
            case Ff7BattlePrimaryEmeraldLaserController:
            case Ff7BattlePrimaryEmeraldLaserLayer:
            case Ff7BattlePrimaryEmeraldLaserParticle:
                return ExecuteEmeraldLaser(callback, pass, pass.Context!);
            case Ff7BattlePrimaryFallingRocksController:
            case Ff7BattlePrimaryFallingRocksLayer:
            case Ff7BattlePrimaryFallingRocksShake:
                return ExecuteFallingRocks(callback, pass);
            case Ff7BattlePrimaryCrawlerBreathController:
            case Ff7BattlePrimaryCrawlerBreathLayer:
                return ExecuteCrawlerBreath(callback, pass, pass.Context!);
            case Ff7BattlePrimaryEmeraldBeamInitializer:
            case Ff7BattlePrimaryEmeraldBeamController:
            case Ff7BattlePrimaryEmeraldBeamLayer:
            case Ff7BattlePrimaryEmeraldBeamShot:
            case Ff7BattlePrimaryEmeraldBeamLine:
                return ExecuteEmeraldBeam(callback, pass, pass.Context!);
            case Ff7BattlePrimaryAbnormalBreathController:
            case Ff7BattlePrimaryAbnormalBreathLayer:
                return ExecuteAbnormalBreath(callback, pass, pass.Context!);
            case Ff7BattlePrimaryAireTamStormInitializer:
            case Ff7BattlePrimaryAireTamStormController:
            case Ff7BattlePrimaryAireTamStormParticles:
            case Ff7BattlePrimaryAireTamStormStrip:
            case Ff7BattlePrimaryAireTamStormModel:
            case Ff7BattlePrimaryAireTamStormTarget:
                return ExecuteAireTamStorm(callback, pass, pass.Context!);
            case Ff7BattlePrimaryShowerController:
            case Ff7BattlePrimaryShowerLayer:
                return ExecuteShower(callback, pass, pass.Context!);
            case Ff7BattlePrimaryConfuMissileController:
            case Ff7BattlePrimaryConfuMissileFlight:
            case Ff7BattlePrimaryConfuMissileBurst:
                return ExecuteConfuMissile(callback, pass);
            case Ff7BattlePrimaryDiamondFlashController:
            case Ff7BattlePrimaryDiamondFlashLayer:
            case Ff7BattlePrimaryDiamondFlashSmoke:
                return ExecuteDiamondFlash(callback, pass, pass.Context!);
            case Ff7BattlePrimaryPeacockController:
            case Ff7BattlePrimaryPeacockLayer:
            case Ff7BattlePrimaryPeacockField:
                return ExecutePeacock(callback, pass, pass.Context!);
            case Ff7BattlePrimaryBlasterController:
            case Ff7BattlePrimaryBlasterLayer:
                return ExecuteBlaster(callback, pass);
            case Ff7BattlePrimaryTimeDamageController:
                return ExecuteTimeDamage(callback, pass);
            case Ff7BattlePrimaryWhirlsandCamera:
            case Ff7BattlePrimaryWhirlsandController:
            case Ff7BattlePrimaryWhirlsandActor:
            case Ff7BattlePrimaryWhirlsandDust:
                return ExecuteWhirlsand(callback, pass, pass.Context!);
            case Ff7BattlePrimaryStardustMarchController:
            case Ff7BattlePrimaryStardustMarchLayer:
                return ExecuteStardustMarch(callback, pass);
            case Ff7BattlePrimaryTentaclesController:
            case Ff7BattlePrimaryTentaclesActor:
            case Ff7BattlePrimaryTentaclesSmoke:
                return ExecuteTentacles(callback, pass, pass.Context!);
            case Ff7BattlePrimaryGlassController:
            case Ff7BattlePrimaryGlassFlash:
            case Ff7BattlePrimaryGlassBurst:
                return ExecuteGlass(callback, pass);
            case Ff7BattlePrimaryAtomicRayController:
            case Ff7BattlePrimaryAtomicRayLayer:
                return ExecuteAtomicRay(callback, pass);
            case Ff7BattlePrimarySuperNovaIntro:
                return ExecuteSuperNovaIntro(callback, pass);
            case Ff7BattlePrimaryFinalDissolveController:
            case Ff7BattlePrimaryFinalDissolveParticle:
                return ExecuteFinalDissolve(callback, pass, pass.Context!);
            case Ff7BattlePrimarySuperNovaPlanet:
                return ExecuteSuperNovaPlanet(callback, pass);
            case Ff7BattlePrimarySuperNovaBurst:
                return ExecuteSuperNovaBurst(callback, pass);
            case Ff7BattlePrimarySuperNovaEarth:
                return ExecuteSuperNovaEarth(callback, pass);
            case Ff7BattlePrimarySuperNovaController:
                return ExecuteSuperNova(callback, pass);
            case Ff7BattlePrimarySuperNovaRay:
                return ExecuteSuperNovaRay(callback, pass);
            case Ff7BattlePrimaryBoostJumpController:
            case Ff7BattlePrimaryCidJumpSprite:
                return ExecuteCidJump(callback, pass);
            case Ff7BattlePrimaryHealingWindController:
            case Ff7BattlePrimaryHealingWindLayer:
                return ExecuteHealingWind(callback, pass);
            case Ff7BattlePrimaryGrenadeBombController:
            case Ff7BattlePrimaryGrenadeBombLayer:
            case Ff7BattlePrimaryGrenadeBombParticle:
                return ExecuteGrenadeBomb(callback, pass);
            case Ff7BattlePrimaryBigBrawlController:
            case Ff7BattlePrimaryBigBrawlSmoke:
                return ExecuteBigBrawl(callback, pass);
            case Ff7BattlePrimaryHammerblowGroup:
            case Ff7BattlePrimaryHammerblowController:
            case Ff7BattlePrimaryHammerblowLayer:
            case Ff7BattlePrimaryHammerblowActor:
                return ExecuteHammerblow(callback, pass);
            case Ff7BattlePrimarySealEvilController:
                return ExecuteSealEvil(callback, pass);
            case Ff7BattlePrimaryClimhazzardController:
            case Ff7BattlePrimaryClimhazzardSpark:
            case Ff7BattlePrimaryClimhazzardTrail:
            case Ff7BattlePrimaryClimhazzardSegment:
                return ExecuteClimhazzard(callback, pass);
            case Ff7BattlePrimaryEarthBreathController:
                return ExecuteEarthBreath(callback, pass);
            case Ff7BattlePrimaryDragonDiveController:
            case Ff7BattlePrimaryDragonDiveStrike:
            case Ff7BattlePrimaryDragonDiveBurst:
            case Ff7BattlePrimaryDragonDiveSpark:
                return ExecuteDragonDive(callback, pass);
            case Ff7BattlePrimaryFuryBrandController:
            case Ff7BattlePrimaryFuryBrandLayer:
                return ExecuteFuryBrand(callback, pass);
            case Ff7BattlePrimaryHighwindController:
            case Ff7BattlePrimaryHighwindMissile:
            case Ff7BattlePrimaryHighwindSprite:
            case Ff7BattlePrimaryHighwindBurst:
                return ExecuteHighwind(callback, pass);
            case Ff7BattlePrimaryUngarmaxController:
            case Ff7BattlePrimaryUngarmaxLayer:
            case Ff7BattlePrimaryUngarmaxSpark:
                return ExecuteUngarmax(callback, pass);
            case Ff7BattlePrimaryCidDragonController:
            case Ff7BattlePrimaryCidDragonFlight:
            case Ff7BattlePrimaryCidDragonAura:
            case Ff7BattlePrimaryCidDragonSprite:
                return ExecuteCidDragon(callback, pass);
            case Ff7BattlePrimaryPlanetProtectorController:
                return ExecutePlanetProtector(callback, pass);
            case Ff7BattlePrimarySatelliteBeamController:
            case Ff7BattlePrimarySatelliteBeamLayer:
            case Ff7BattlePrimarySatelliteBeamRock:
                return ExecuteSatelliteBeam(callback, pass);
            case Ff7BattlePrimaryBladeBeamController:
            case Ff7BattlePrimaryBladeBeamFlight:
            case Ff7BattlePrimaryBladeBeamWake:
            case Ff7BattlePrimaryBladeBeamBurst:
                return ExecuteBladeBeam(callback, pass);
            case Ff7BattlePrimaryPulseOfLifeController:
            case Ff7BattlePrimaryPulseOfLifeLayer:
                return ExecutePulseOfLife(callback, pass);
            case Ff7BattlePrimaryDynamiteController:
            case Ff7BattlePrimaryDynamiteStick:
            case Ff7BattlePrimaryDynamiteFragment:
                return ExecuteDynamite(callback, pass);
            case Ff7BattlePrimaryGreatGospelController:
            case Ff7BattlePrimaryGreatGospelLayer:
                return ExecuteGreatGospel(callback, pass);
            case Ff7BattlePrimaryCatastropheController:
            case Ff7BattlePrimaryCatastropheBeam:
            case Ff7BattlePrimaryCatastropheLayer:
            case Ff7BattlePrimaryCatastropheSpark:
                return ExecuteCatastrophe(callback, pass);
            case Ff7BattlePrimaryHyperJumpController:
            case Ff7BattlePrimaryHyperJumpModel:
            case Ff7BattlePrimaryHyperJumpBurst:
                return ExecuteHyperJump(callback, pass);
            case Ff7BattlePrimaryMeteorainController:
            case Ff7BattlePrimaryMeteorainStrike:
            case Ff7BattlePrimaryMeteorainFlight:
            case Ff7BattlePrimaryMeteorainLayer:
            case Ff7BattlePrimaryMeteorainBurst:
                return ExecuteMeteorain(callback, pass);
            case Ff7BattlePrimaryTifaController:
            case Ff7BattlePrimaryTifaThrow:
            case Ff7BattlePrimaryTifaDolphin:
            case Ff7BattlePrimaryTifaRock:
            case Ff7BattlePrimaryTifaStreak:
            case Ff7BattlePrimaryTifaCharge:
            case Ff7BattlePrimaryTifaTrail:
            case Ff7BattlePrimaryTifaSparkField:
            case Ff7BattlePrimaryTifaArc:
            case Ff7BattlePrimaryTifaWave:
            case Ff7BattlePrimaryTifaSprite:
            case Ff7BattlePrimaryTifaModel:
                return ExecuteTifa(callback, pass);
            case Ff7BattlePrimaryStardustRayController:
            case Ff7BattlePrimaryStardustRayPool:
            case Ff7BattlePrimaryStardustRayLayer:
                return ExecuteStardustRay(callback, pass);
            case Ff7BattlePrimarySledFangController:
            case Ff7BattlePrimarySledFangTrail:
            case Ff7BattlePrimarySledFangLayer:
                return ExecuteSledFang(callback, pass);
            case Ff7BattlePrimaryLunaticHighController:
            case Ff7BattlePrimaryLunaticHighLayer:
                return ExecuteLunaticHigh(callback, pass);
            case Ff7BattlePrimaryHowlingMoonController:
            case Ff7BattlePrimaryHowlingMoonLayer:
                return ExecuteHowlingMoon(callback, pass);
            case Ff7BattlePrimaryEarthRaveController:
            case Ff7BattlePrimaryEarthRaveBurst:
            case Ff7BattlePrimaryEarthRaveShard:
            case Ff7BattlePrimaryEarthRaveModel:
                return ExecuteEarthRave(callback, pass);
            case Ff7BattlePrimaryDiceController:
            case Ff7BattlePrimaryDie:
                return ExecuteDice(callback, pass);
            case Ff7BattlePrimaryFinishingTouchController:
            case Ff7BattlePrimaryFinishingTouchLift:
            case Ff7BattlePrimaryFinishingTouchDust:
            case Ff7BattlePrimaryFinishingTouchWind:
                return ExecuteFinishingTouch(callback, pass);
            case Ff7BattlePrimaryCosmoMemoryController:
            case Ff7BattlePrimaryCosmoMemoryLayer:
                return ExecuteCosmoMemory(callback, pass);
            case Ff7BattlePrimaryToyBoxController:
            case Ff7BattlePrimaryToyBoxLayer:
                return ExecuteToyBox(callback, pass);
            case Ff7BattlePrimaryOmnislashController:
            case Ff7BattlePrimaryOmnislashBurst:
            case Ff7BattlePrimaryOmnislashLayer:
            case Ff7BattlePrimaryOmnislashSpray:
            case Ff7BattlePrimaryOmnislashStream:
                return ExecuteOmnislash(callback, pass);
            case Ff7BattlePrimaryCountdown countdown:
                return ExecuteCountdown(countdown);
            case Ff7BattlePrimaryLuckyGirlController:
            case Ff7BattlePrimaryLuckyGirlLayer:
                return ExecuteLuckyGirl(callback, pass);
            case Ff7BattlePrimaryShiva:
            case Ff7BattlePrimaryShivaSnow:
            case Ff7BattlePrimaryShivaBloom:
            case Ff7BattlePrimaryShivaBurst:
            case Ff7BattlePrimaryShivaShot:
            case Ff7BattlePrimaryShivaCrystal:
            case Ff7BattlePrimaryShivaSmoke:
                return ExecuteShiva(callback, pass);
            case Ff7BattlePrimarySlotActor:
            case Ff7BattlePrimarySlotMuzzle:
                return ExecuteSlotActor(callback, pass);
            case Ff7BattlePrimaryKnightsController knights:
                return ExecuteKnights(knights, pass);
            case Ff7BattlePrimaryBahamutController:
            case Ff7BattlePrimaryBahamutLight:
            case Ff7BattlePrimaryBahamutBurst:
            case Ff7BattlePrimaryBahamutStreaks:
                return ExecuteBahamut(callback, pass);
            case Ff7BattlePrimaryIfrit:
            case Ff7BattlePrimaryIfritLayer:
            case Ff7BattlePrimaryIfritEmber:
                return ExecuteIfrit(callback, pass);
            case Ff7BattlePrimaryTitanController:
            case Ff7BattlePrimaryTitanParticle:
                return ExecuteTitan(callback, pass);
            case Ff7BattlePrimaryKjata:
            case Ff7BattlePrimaryKjataParticle:
            case Ff7BattlePrimaryKjataBall:
                return ExecuteKjata(callback, pass);
            case Ff7BattlePrimaryOdinController:
            case Ff7BattlePrimaryOdinParticle:
                return ExecuteOdin(callback, pass);
            case Ff7BattlePrimaryRamuh:
            case Ff7BattlePrimaryRamuhLayer:
            case Ff7BattlePrimaryRamuhFragment:
                return ExecuteRamuh(callback, pass);
            case Ff7BattlePrimaryNeoBahamut:
            case Ff7BattlePrimaryNeoBahamutParticle:
                return ExecuteNeoBahamut(callback, pass);
            case Ff7BattlePrimaryGungnirController:
            case Ff7BattlePrimaryGungnirParticle:
                return ExecuteGungnir(callback, pass);
            case Ff7BattlePrimaryAlexander:
                return ExecuteAlexander(callback, pass);
            case Ff7BattlePrimaryHades:
            case Ff7BattlePrimaryHadesLayer:
            case Ff7BattlePrimaryHadesSmoke:
            case Ff7BattlePrimaryHadesTrail:
            case Ff7BattlePrimaryHadesTarget:
                return ExecuteHades(callback, pass);
            case Ff7BattlePrimaryLeviathanController:
            case Ff7BattlePrimaryLeviathanParticle:
                return ExecuteLeviathan(callback, pass);
            case Ff7BattlePrimaryTypoon:
            case Ff7BattlePrimaryTypoonWind:
            case Ff7BattlePrimaryTypoonSmoke:
            case Ff7BattlePrimaryTypoonFunnel:
            case Ff7BattlePrimaryTypoonRocks:
            case Ff7BattlePrimaryTypoonTarget:
                return ExecuteTypoon(callback, pass);
            case Ff7BattlePrimaryPhoenix:
                return ExecutePhoenix(callback, pass);
            case Ff7BattlePrimaryZeroRay:
            case Ff7BattlePrimaryBahamutZero:
            case Ff7BattlePrimaryZeroRing:
            case Ff7BattlePrimaryZeroGroup:
                return ExecuteBahamutZero(callback, pass);
            case Ff7BattlePrimaryKnightParticle knightParticle:
                return ExecuteKnightParticle(knightParticle, pass);
            case Ff7BattlePrimaryChocobo:
            case Ff7BattlePrimaryChocoboSmoke:
                return ExecuteChocobo(callback, pass);
            case Ff7BattlePrimaryKnightsLift lift:
                return ExecuteKnightsLift(lift, pass);
            case Ff7BattlePrimaryKnightsShatter shatter:
                return ExecuteKnightsShatter(shatter, pass);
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
            case Ff7BattlePrimaryCoinVolley volley:
                return AdvanceCoinVolley(volley, pass);
            case Ff7BattlePrimaryCoin coin:
                return AdvanceCoin(coin, pass);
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
            case Ff7BattlePrimaryScopeController:
            case Ff7BattlePrimaryScopeEmitter:
            case Ff7BattlePrimaryScopeSprite:
                return ExecuteScope(callback, pass);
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
        public short BreakYaw;
        public int KnightsStagesCompleted;
        public int PhoenixRayAngle;
        public ulong? SlotMuzzles;
        public short TifaLandingHeight;
        public Ff7BattleVortexField? FinishingVortex;
        public Ff7BattleSearchScopeBasis? GreatGospelSky;
        public Ff7BattleHammerblowOrigin? HammerblowOrigin;
        public byte BigBrawlRow;
        public bool SuperNovaRockDrag;
        public Ff7BattleFinalStage FinalStage;
        public Ff7BattleAtomicRayState? AtomicRay;
        public bool GlassBroken;
        public short StardustMarchFrame;
        public Ff7BattleBlasterState? Blaster;
        public short SearchCounter;
        public short OilAlpha;
        public Ff7BattleWaterGunState? Oil;
        public Ff7BattleCrawlerBreathState? CrawlerBreath;
        public bool FallingRocksAlternate;
        public short WheelFade;
        public Ff7BattleShieldThrowGlobals ShieldThrow;
        public Ff7BattleTriangleLevels TriangleLevels;
        public Ff7BattleVacuumField? Vacuum;
        public Ff7BattleUltimaBeamState? BigBreath;
        public Ff7BattleColdSnapState? ColdSnap;
        public Ff7BattleWaterballField? Waterball;
        public Ff7BattleAeroField? Aero;
        public short TornadeWaveYaw;
        public Ff7BattleWaterGunState? WaterGun;
        public Ff7BattleRockTossField? RockToss;
        public Ff7BattleGeyserLevels GeyserLevels;
        public Ff7BattleBadMouthField? BadMouth;
        public Ff7BattleStoneStareState? StoneStare;
        public short EruptionRed;
        public Ff7BattleHarrierAim? HarrierAim;
        public short BigSoundIntensity;
        public short PetrifiedFrogCounter;
        public Ff7BattleUltimaBeamState? UltimaBeam;
        public Ff7BattleSearchScopeBasis? PetrifiedFrogAim;
        public Ff7BattlePollenField? Pollen;
        public Ff7BattleGrandSparkState? GrandSpark;
        public short JammerIntensity;
        public Ff7BattleColdBreathState? ColdBreath;
        public Ff7BattleBraverPoint? BetaOffset;
        public short DragonFangDecay;
        public short TornadoYaw;
        public bool FlareDimmed;
        public bool HideScene;
        public ushort SceneActorMask;
        public Ff7BattleCometSpin CometSpin;
        public byte FrogSongBrightness;
        public short ChocobuckleFacingX;
        public short ChocobuckleFacingZ;
        public readonly WavePass Wave;
        public Ff7BattleEnergyBallGlobals EnergyBallGlobals;
        public Ff7BattleOutputBuffer<Ff7BattlePrimaryPositionedSound> PositionedSounds;
        public Ff7BattleOutputBuffer<Ff7BattleSecondaryCallback> SecondaryCallbacks;
        public Ff7BattleOutputBuffer<Ff7BattlePrimarySoundRelease> SoundReleases;
        public short CameraFocusYDelta;
        public bool ClearCameraActiveAction;
        public ushort ImpactTargets;
        public short SearchScopeCounter;
        public byte StageRed;
        public byte StageGreen;
        public byte StageBlue;
        public short StageTransparency;
        public Ff7BattleSilkLinePool SilkLines;
        public Ff7BattleSandgunField Sandgun;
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
            Sandgun = state.Sandgun;
            Wave = new(state.WaveGlobals);
            EnergyBallGlobals = state.EnergyBallGlobals;
            Bubbles = state.Bubbles;
            BeamGunBasis = state.BeamGunBasis;
            BreakYaw = state.BreakYaw;
            KnightsStagesCompleted = state.KnightsStagesCompleted;
            PhoenixRayAngle = state.PhoenixRayAngle;
            SlotMuzzles = state.SlotMuzzles;
            TifaLandingHeight = state.TifaLandingHeight;
            FinishingVortex = state.FinishingVortex;
            GreatGospelSky = state.GreatGospelSky;
            HammerblowOrigin = state.HammerblowOrigin;
            BigBrawlRow = state.BigBrawlRow;
            SuperNovaRockDrag = state.SuperNovaRockDrag;
            FinalStage = state.FinalStage;
            AtomicRay = state.AtomicRay;
            GlassBroken = state.GlassBroken;
            StardustMarchFrame = state.StardustMarchFrame;
            Blaster = state.Blaster;
            SearchCounter = state.SearchCounter;
            OilAlpha = state.OilAlpha;
            Oil = state.Oil;
            CrawlerBreath = state.CrawlerBreath;
            FallingRocksAlternate = state.FallingRocksAlternate;
            WheelFade = state.WheelFade;
            ShieldThrow = state.ShieldThrow;
            TriangleLevels = state.TriangleLevels;
            Vacuum = state.Vacuum;
            BigBreath = state.BigBreath;
            ColdSnap = state.ColdSnap;
            Waterball = state.Waterball;
            Aero = state.Aero;
            TornadeWaveYaw = state.TornadeWaveYaw;
            WaterGun = state.WaterGun;
            RockToss = state.RockToss;
            GeyserLevels = state.GeyserLevels;
            BadMouth = state.BadMouth;
            StoneStare = state.StoneStare;
            EruptionRed = state.EruptionRed;
            HarrierAim = state.HarrierAim;
            BigSoundIntensity = state.BigSoundIntensity;
            PetrifiedFrogCounter = state.PetrifiedFrogCounter;
            UltimaBeam = state.UltimaBeam;
            PetrifiedFrogAim = state.PetrifiedFrogAim;
            Pollen = state.Pollen;
            GrandSpark = state.GrandSpark;
            JammerIntensity = state.JammerIntensity;
            ColdBreath = state.ColdBreath;
            BetaOffset = state.BetaOffset;
            DragonFangDecay = state.DragonFangDecay;
            TornadoYaw = state.TornadoYaw;
            FlareDimmed = state.FlareDimmed;
            HideScene = state.HideScene;
            CometSpin = state.CometSpin;
            FrogSongBrightness = state.FrogSongBrightness;
            ChocobuckleFacingX = state.ChocobuckleFacingX;
            ChocobuckleFacingZ = state.ChocobuckleFacingZ;
        }

        public int Allocate(Ff7BattlePrimaryCallback callback)
        {
            int index = TryAllocate(callback);
            return index >= 0 ? index : throw new InvalidOperationException("FFVII primary callback pool exhausted its remaining native slots.");
        }

        public int TryAllocate(Ff7BattlePrimaryCallback callback, int reservedSlots = 0)
        {
            for (int index = Cursor; index < Capacity - reservedSlots; index++)
            {
                if (Slots[index] is null)
                {
                    Slots[index] = callback;
                    return index;
                }
            }
            return -1;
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
            foreach (Ff7BattlePrimaryCallback? slot in Slots)
            {
                if (slot is Ff7BattlePrimaryStageFade)
                {
                    return;
                }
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
                BreakYaw = BreakYaw,
                KnightsStagesCompleted = KnightsStagesCompleted,
                PhoenixRayAngle = PhoenixRayAngle,
                SlotMuzzles = SlotMuzzles,
                TifaLandingHeight = TifaLandingHeight,
                FinishingVortex = FinishingVortex,
                GreatGospelSky = GreatGospelSky,
                HammerblowOrigin = HammerblowOrigin,
                BigBrawlRow = BigBrawlRow,
                SuperNovaRockDrag = SuperNovaRockDrag,
                FinalStage = FinalStage,
                AtomicRay = AtomicRay,
                GlassBroken = GlassBroken,
                StardustMarchFrame = StardustMarchFrame,
                Blaster = Blaster,
                SearchCounter = SearchCounter,
                OilAlpha = OilAlpha,
                Oil = Oil,
                CrawlerBreath = CrawlerBreath,
                FallingRocksAlternate = FallingRocksAlternate,
                WheelFade = WheelFade,
                ShieldThrow = ShieldThrow,
                TriangleLevels = TriangleLevels,
                Vacuum = Vacuum,
                BigBreath = BigBreath,
                ColdSnap = ColdSnap,
                Waterball = Waterball,
                Aero = Aero,
                TornadeWaveYaw = TornadeWaveYaw,
                WaterGun = WaterGun,
                RockToss = RockToss,
                GeyserLevels = GeyserLevels,
                BadMouth = BadMouth,
                StoneStare = StoneStare,
                EruptionRed = EruptionRed,
                HarrierAim = HarrierAim,
                BigSoundIntensity = BigSoundIntensity,
                PetrifiedFrogCounter = PetrifiedFrogCounter,
                UltimaBeam = UltimaBeam,
                PetrifiedFrogAim = PetrifiedFrogAim,
                Pollen = Pollen,
                GrandSpark = GrandSpark,
                JammerIntensity = JammerIntensity,
                ColdBreath = ColdBreath,
                BetaOffset = BetaOffset,
                DragonFangDecay = DragonFangDecay,
                TornadoYaw = TornadoYaw,
                FlareDimmed = FlareDimmed,
                HideScene = HideScene,
                SceneActorMask = SceneActorMask,
                CometSpin = CometSpin,
                FrogSongBrightness = FrogSongBrightness,
                ChocobuckleFacingX = ChocobuckleFacingX,
                ChocobuckleFacingZ = ChocobuckleFacingZ,
                Bubbles = Bubbles,
                WaveGlobals = Wave.Globals,
                EnergyBallGlobals = EnergyBallGlobals,
                PositionedSounds = PositionedSounds.Finish(previous.PositionedSounds, preserveReceipts),
                WaveSparks = Wave.Sparks.Finish(previous.WaveSparks, preserveReceipts),
                SecondaryCallbacks = SecondaryCallbacks.Finish(previous.SecondaryCallbacks, preserveReceipts),
                CameraFocusYDelta = preserveReceipts ? previous.CameraFocusYDelta : CameraFocusYDelta,
                ClearCameraActiveAction = preserveReceipts ? previous.ClearCameraActiveAction : ClearCameraActiveAction,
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
                Sandgun = Sandgun,
                ActorWrites = ActorWrites.Finish(previous.ActorWrites, preserveReceipts),
                ActorSounds = ActorSounds.Finish(previous.ActorSounds, preserveReceipts),
                BossDeathShakes = BossDeathShakes.Finish(previous.BossDeathShakes, preserveReceipts)
            };
        }
    }
}
