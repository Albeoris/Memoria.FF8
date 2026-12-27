namespace Memoria.FF8.Mods;

internal static partial class Ff9BattleVoiceAdapter
{
    // The exported expression vocabulary is indexed by the source tables, independent of the installed text language.
    private static readonly Dictionary<string, long> Symbols = ReadSymbols();

    private static Dictionary<string, long> ReadSymbols()
    {
        Dictionary<string, long> result = new(StringComparer.Ordinal)
        {
            ["CharacterId_NONE"] = byte.MaxValue,
            ["CalcFlag_HpAlteration"] = 1,
            ["CalcFlag_HpRecovery"] = 2,
            ["CalcFlag_HpDamageOrHeal"] = 3,
            ["CalcFlag_Critical"] = 4,
            ["BattleCalcFlags_Miss"] = 1,
            ["BattleCalcFlags_Guard"] = 64
        };

        Add("CharacterId", """
            Zidane Vivi Garnet Steiner Freya Quina Eiko Amarant
            Cinna Marcus Blank Beatrix
            """);
        Add("BattleAbilityId", """
            Void Cure Cura Curaga Regen Life FullLife Scan
            Panacea Stona Esuna Shell Protect Haste Silence Mini
            Reflect Confuse Berserk Blind Float Dispel Might Jewel
            Holy Fire Fira Firaga Sleep Blizzard Blizzara Blizzaga
            Slow Thunder Thundara Thundaga Stop Poison Bio Osmose
            Drain Demi Comet Death Break Water Meteor Flare
            Doomsday Shiva FireSword Ifrit FiraSword Ramuh FiragaSword Atomos
            BlizzardSword BlizzaraSword Odin BlizzagaSword Leviathan ThunderSword Bahamut ThundaraSword
            Ark ThundagaSword Fenrir1 Fenrir2 Carbuncle1 Carbuncle2 Carbuncle3 Carbuncle4
            Phoenix RebirthFlame Madeen BioSword WaterSword GoblinPunch Lv5Death Lv4Holy
            Lv3DefLess Doom Roulette AquaBreath MightyGuard MatraMagic BadBreath LimitGlove
            ThousandNeedles PumpkinHead Night Twister EarthShake AngelSnack FrogDrop WhiteWind
            Vanish Freeze MustardBomb MagicHammer AutoLife Flee1 Detect WhatIsThat
            SoulBlade Annoy Sacrifice LuckySeven Thievery FreeEnergy TidalFlame ScoopArt
            ShiftBreak StellarCircle5 MeoTwister Solution9 GrandLethal Lancer ReisWind DragonBreath
            WhiteDraw Luna SixDragons CherryBlossom DragonCrest Chakra1 SpareChange1 NoMercy1
            Aura1 Curse1 Revive1 DemiShock1 Countdown1 Chakra2 SpareChange2 NoMercy2
            Aura2 Curse2 Revive2 DemiShock2 Countdown2 Darkside MinusStrike IaiStrike
            PowerBreak ArmourBreak MentalBreak MagicBreak Charge ThunderSlash StockBreak Climhazzard
            Shock DiamondDust FlamesofHell JudgementBolt WormHole Zantetsuken Tsunami MegaFlare
            EternalDarkness None1 None2 None3 None4 None5 None6 None7
            None8 None9 None10 None11 Jump1 Pyro Medeo Poly
            Attack Steal Jump2 Defend Flee2 Mug Change Eat
            Cook Spear1 Spear2 TerraHoming Focus FlareSword Throw DoomsdaySword
            """);
        Add("RegularItem", """
            Hammer Dagger MageMasher MythrilDagger Gladius ZorlinShape Orichalcon ButterflySword
            TheOgre Exploda RuneTooth AngelBless Sargatanas Masamune TheTower UltimaWeapon
            Broadsword IronSword MythrilSword BloodSword IceBrand CoralSword DiamondSword FlameSaber
            RuneBlade Defender SaveTheQueen UltimaSword Excalibur Ragnarok ExcaliburII Javelin
            MythrilSpear Partisan IceLance Trident HeavyLance Obelisk HolyLance KainLance
            DragonHair CatClaws PoisonKnuckles MythrilClaws ScissorFangs DragonClaws TigerFangs Avenger
            KaiserKnuckles DuelClaws RuneClaws AirRacket MultinaRacket MagicRacket MythrilRacket PriestRacket
            TigerRacket Rod MythrilRod StardustRod HealingRod AsuraRod WizardRod WhaleWhisker
            GolemFlute LamiaFlute FairyFlute Hamelin SirenFlute AngelFlute MageStaff FlameStaff
            IceStaff LightningStaff OakStaff CypressPile OctagonRod HighMageStaff MaceOfZeus Fork
            NeedleFork MythrilFork SilverFork BistroFork GastroFork Pinwheel RisingSun WingEdge
            Wrist LeatherWrist GlassArmlet BoneWrist MythrilArmlet MagicArmlet ChimeraArmlet EgoistArmlet
            NKaiArmlet JadeArmlet ThiefGloves DragonWrist PowerWrist Bracer BronzeGloves SilverGloves
            MythrilGloves ThunderGloves DiamondGloves VenetiaShield DefenseGloves GenjiGloves AegisGloves Gauntlets
            LeatherHat StrawHat FeatherHat SteepledHat Headgear MagusHat Bandana MageHat
            LamiaTiara RitualHat TwistHeadband MantraBand DarkHat GreenBeret BlackHood RedHat
            GoldenHairpin Coronet FlashHat AdamanHat ThiefHat HolyMiter GoldenSkullcap Circlet
            RubberHelm BronzeHelm IronHelm Barbut MythrilHelm GoldHelm CrossHelm DiamondHelm
            PlatinumHelm KaiserHelm GenjiHelmet GrandHelm AlohaTshirt LeatherShirt SilkShirt LeatherPlate
            BronzeVest ChainPlate MythrilVest AdamanVest MagicianCloak SurvivalVest Brigandine JudoUniform
            PowerVest GaiaGear DemonVest MinervaPlate NinjaGear DarkGear RubberSuit BraveSuit
            CottonRobe SilkRobe MagicianRobe GluttonRobe WhiteRobe BlackRobe LightRobe RobeOfLords
            TinArmor BronzeArmor LinenCuirass ChainMail MythrilArmor PlateMail GoldArmor ShieldArmor
            DemonMail DiamondArmor PlatinaArmor CarabiniMail DragonMail GenjiArmor Maximillian GrandArmor
            DesertBoots MagicianShoes GerminasBoots Sandals FeatherBoots BattleBoots RunningShoes Anklet
            PowerBelt BlackBelt GlassBuckle MadainRing RosettaRing ReflectRing CoralRing PromistRing
            RebirthRing ProtectRing PumicePiece Pumice YellowScarf GoldChoker FairyEarrings AngelEarrings
            PearlRouge PearlArmlet Cachusha Barette Extension Ribbon MaidenPrayer AncientAroma
            Garnet Amethyst Aquamarine Diamond Emerald Moonstone Ruby Peridot
            Sapphire Opal Topaz LapisLazuli Potion HiPotion Ether Elixir
            PhoenixDown EchoScreen Soft Antidote EyeDrops MagicTag Vaccine Remedy
            Annoyntment PhoenixPinion DarkMatter GysahlGreens DeadPepper Tent Ore NoItem
            """);
        Add("BattleStatus", """
            Petrify Venom Virus Silence Blind Trouble Zombie EasyKill
            Death LowHP Confuse Berserk Stop AutoLife Trance Defend
            Poison Sleep Regen Haste Slow Float Shell Protect
            Heat Freeze Vanish Doom Mini Reflect Jump GradualPetrify
            """, flags: true);
        Add("BattleCommandId", """
            None Attack Steal Jump Defend Escape FinishBlow Change
            Eat Cook Spear SpearInTrance JumpInTrance Accumulate Item Throw
            SummonGarnet WhiteMagicGarnet Phantom WhiteMagicEiko SummonEiko DoubleWhiteMagic BlackMagic DoubleBlackMagic
            BlueMagic SecretTrick InsideTrick DragonAct MasterTrick SuperTrick SwordAct MagicSword
            HolySword1 HolySword2 HolyWhiteMagic RedMagic1 RedMagic2 YellowMagic1 YellowMagic2 WhiteMagicCinna1
            WhiteMagicCinna2 StageMagicZidane StageMagicBlank StageMagicMarcus StageMagicCinna AccessMenu Reserve4 EnemyAtk
            BoundaryCheck Counter MagicCounter AutoPotion RushAttack EnemyCounter EnemyDying EnemyReaction
            SysEscape SysPhantom SysLastPhoenix SysTrans SysDead SysReraise SysStone ScriptCounter1
            ScriptCounter2 ScriptCounter3 - - - - - -
            - - - - - - - -
            - - - - - - - -
            - - - - - - - -
            - - - BoundaryUpperCheck
            """);
        return result;

        void Add(string group, string names, bool flags = false)
        {
            int index = 0;
            foreach (string name in names.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            {
                if (name != "-")
                {
                    result.Add($"{group}_{name}", flags ? 1L << index : index);
                }
                index++;
            }
        }
    }
}
