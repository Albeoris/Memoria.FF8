namespace Memoria.FF8.Runtime;

internal enum NativeBattleCinematicContactPublication
{
    Required,
    ContextOnly
}

/// <summary>The physical directories and entry points of the cinematic effect families.</summary>
public sealed record NativeBattleCinematicProfile(int Effect, uint Entry, uint Initializer, uint InitializationAddress, uint OwnerDirectoryAddress, uint QueueAddress, uint BankAddress, uint Callback, uint LoadCallback, uint File0Publication, uint File1Publication, uint InstructionTable, int TextureCount, int SourceBase, int LastSource, string InitialFile, bool Lit)
{
    internal NativeBattleCinematicContactPublication ContactPublication { get; init; } = NativeBattleCinematicContactPublication.Required;

    public bool SupportsPairedAlias => LastSource < SourceBase && ContactPublication == NativeBattleCinematicContactPublication.Required;

    public static bool IsSupported(int effect) => effect is 6 or 18 or 75 or 77 or 248 or 201 or 202 or 203 or 204 or 205 or 206 or 208 or 211 or 219 or 220 or 221 or 223 or 228 or 229 or 230 or 231 or 232 or 233 or 234 or 235 or 236 or 238 or 239 or 240 or 241 or 242 or 249 or 250 or 252 or 253 or 254 or 255 or 256 or 257 or 258 or 261 or 262 or 263 or 264 or 265 or 266 or 267 or 268 or 270 or 243 or 244 or 245 or 246 or 247 or 237 or 331 or 269;

    public static NativeBattleCinematicProfile ForInitializationAddress(uint address)
    {
        return ForEffect(address switch
        {
            0x1876870 => 18,
            0x1875EAC => 75,
            0x1875448 => 77,
            0x186FBEC => 208,
            0x186F1B0 => 211,
            0x186E6D0 => 219,
            0x186DCEC => 220,
            0x185EEFC => 248,
            0x1874894 => 201,
            0x187726C => 6,
            0x1873A60 => 202,
            0x1872EF8 => 203,
            0x1872384 => 204,
            0x1871878 => 205,
            0x1870640 => 206,
            0x1867954 => 234,
            0x1866F60 => 235,
            0x1866564 => 236,
            0x186B438 => 228,
            0x186AA40 => 229,
            0x186A02C => 230,
            0x1868C88 => 232,
            0x18682F8 => 233,
            0x1869650 => 231,
            0x186BE34 => 223,
            0x186D234 => 221,
            0x1865154 => 238,
            0x1864760 => 239,
            0x1863D68 => 240,
            0x1863388 => 241,
            0x18629A4 => 242,
            0x185E51C => 249,
            0x185DB38 => 250,
            0x185D1C0 => 252,
            0x185C7D0 => 253,
            0x185BDF0 => 254,
            0x185B410 => 255,
            0x185AA9C => 256,
            0x185A064 => 257,
            0x18596D4 => 258,
            0x1858BD8 => 261,
            0x18581A8 => 262,
            0x185777C => 263,
            0x1856D48 => 264,
            0x1856304 => 265,
            0x18558C8 => 266,
            0x1854E84 => 267,
            0x1854440 => 268,
            0x1852FD0 => 270,
            0x1853A0C => 269,
            0x185260C => 331,
            0x1861FE0 => 243,
            0x186161C => 244,
            0x1860C58 => 245,
            0x1860294 => 246,
            0x185F89C => 247,
            0x1865B68 => 237,
            _ => throw new NotSupportedException("The selected initialization directory has no cinematic profile.")
        });
    }

    public static NativeBattleCinematicProfile ForEffect(int effect)
    {
        return effect switch
        {
            18 => new(18, 0xB4A530, 0xB4A500, 0x1876870, 0x187697C, 0x2796EC0, 0x2796ED8, 0xB4ABA0, 0xB53850, 0x2796ED4, 0x2796ED0, 0x1876D34, 6, 0x16D, 0x17E, "mag017_b.00", true),
            75 => new(75, 0xB3E8E0, 0xB3E8B0, 0x1875EAC, 0x1875F80, 0x2796E88, 0x2796E98, 0xB3EF50, 0xB45FB0, 0x2796EBC, 0x2796EB8, 0x1876338, 4, 0x233, 0x232, "mag074_b.00", false),
            77 => new(77, 0xB302F0, 0xB302C0, 0x1875448, 0x18755BC, 0x2796E50, 0x2796E60, 0xB30990, 0xB3A150, 0x2796E84, 0x2796E80, 0x1875974, 9, 0x189, 0x18B, "mag076_b.00", false),
            208 => new(208, 0xAD7900, 0xAD78D0, 0x186FBEC, 0x186FD50, 0x2796CC0, 0x2796CD0, 0xAD7F70, 0xADE7D0, 0x2796CF0, 0x2796CF4, 0x1870108, 10, 0x233, 0x232, "mag207_b.00", false),
            211 => new(211, 0xACA120, 0xACA0F0, 0x186F1B0, 0x186F2FC, 0x2796C88, 0x2796C98, 0xACA790, 0xAD3300, 0x2796CBC, 0x2796CB8, 0x186F6B4, 9, 0x233, 0x232, "mag210_b.00", false),
            219 => new(219, 0xABD420, 0xABD3F0, 0x186E6D0, 0x186E8C0, 0x2796C50, 0x2796C68, 0xABDA90, 0xAC5950, 0x2796C64, 0x2796C60, 0x186EC78, 15, 0x2C4, 0x2C8, "mag218_b.00", false),
            220 => new(220, 0xAB3320, 0xAB32F0, 0x186DCEC, 0x186DDE0, 0x2796C18, 0x2796C30, 0xAB3990, 0xAB8EA0, 0x2796C2C, 0x2796C28, 0x186E198, 5, 0x233, 0x232, "mag219_b.00", false),
            248 => new(248, 0x9C08D0, 0x9C08A0, 0x185EEFC, 0x185EFAC, 0x27966D8, 0x27966F0, 0x9C0F40, 0x9C5240, 0x27966E8, 0x27966EC, 0x185F364, 3, 0x233, 0x232, "mag247_b.00", false),
            201 => new(201, 0xB25780, 0xB25750, 0x1874894, 0x1874B58, 0x2796E18, 0x2796E28, 0xB25DF0, 0xB2BB40, 0x2796E4C, 0x2796E48, 0x1874F10, 23, 0x233, 0x23F, "mag200_b.00", true),
            6 => new(6, 0xB58080, 0xB58050, 0x187726C, 0x18774AC, 0x2796EF8, 0x2796F10, 0xB586F0, 0xB60530, 0x2796F0C, 0x2796F08, 0x1877864, 13, 0x16D, 0x17E, "mag005_b.00", true),
            202 => new(202, 0xB189A0, 0xB18970, 0x1873A60, 0x1873FA4, 0x2796DE0, 0x2796DF0, 0xB19010, 0xB21090, 0x2796E14, 0x2796E10, 0x187435C, 40, 0x23E, 0x265, "mag201_b.00", false),
            203 => new(203, 0xB0C1A0, 0xB0C170, 0x1872EF8, 0x1873170, 0x2796DA8, 0x2796DB8, 0xB0C820, 0xB143F0, 0x2796DDC, 0x2796DD8, 0x1873528, 19, 0x264, 0x270, "mag202_b.00", false),
            204 => new(204, 0xAFFCA0, 0xAFFC70, 0x1872384, 0x1872608, 0x2796D70, 0x2796D80, 0xB00310, 0xB07C20, 0x2796DA4, 0x2796DA0, 0x18729C0, 17, 0x26F, 0x27E, "mag203_b.00", false),
            205 => new(205, 0xAF4520, 0xAF44F0, 0x1871878, 0x1871A94, 0x2796D30, 0x2796D48, 0xAF4B90, 0xAFAD70, 0x2796D6C, 0x2796D68, 0x1871E4C, 12, 0x27D, 0x288, "mag204_b.00", false),
            206 => new(206, 0xAE2DD0, 0xAE2DA0, 0x1870640, 0x1870F50, 0x2796CF8, 0x2796D08, 0xAE3470, 0xAEFAE0, 0x2796D2C, 0x2796D28, 0x1871340, 76, 0x287, 0x2BF, "mag205_b.00", false),
            234 => new(234, 0xA488F0, 0xA488C0, 0x1867954, 0x1867A08, 0x27969E8, 0x2796A00, 0xA48F60, 0xA4D9C0, 0x27969FC, 0x27969F8, 0x1867DC0, 3, 0x233, 0x232, "mag233_b.00", false),
            235 => new(235, 0xA3E370, 0xA3E340, 0x1866F60, 0x1867064, 0x27969B0, 0x27969C8, 0xA3E9E0, 0xA44370, 0x27969C4, 0x27969C0, 0x186741C, 6, 0x233, 0x232, "mag234_b.00", false),
            236 => new(236, 0xA34240, 0xA34210, 0x1866564, 0x1866670, 0x2796978, 0x2796990, 0xA348B0, 0xA39DF0, 0x279698C, 0x2796988, 0x1866A28, 6, 0x233, 0x232, "mag235_b.00", false),
            237 => new(237, 0xA29C30, 0xA29C00, 0x1865B68, 0x1865C74, 0x2796940, 0x2796958, 0xA2A2A0, 0xA2FA80, 0x2796954, 0x2796950, 0x186602C, 6, 0x233, 0x232, "mag236_b.00", false),
            228 => new(228, 0xA855C0, 0xA85590, 0x186B438, 0x186B544, 0x2796B38, 0x2796B50, 0xA85C30, 0xA8B230, 0x2796B4C, 0x2796B48, 0x186B8FC, 6, 0x233, 0x232, "mag227_b.00", false),
            229 => new(229, 0xA7AA20, 0xA7A9F0, 0x186AA40, 0x186AB48, 0x2796B00, 0x2796B18, 0xA7B090, 0xA80F60, 0x2796B14, 0x2796B10, 0x186AF00, 6, 0x233, 0x232, "mag228_b.00", false),
            230 => new(230, 0xA70B70, 0xA70B40, 0x186A02C, 0x186A150, 0x2796AC8, 0x2796AE0, 0xA711E0, 0xA76420, 0x2796ADC, 0x2796AD8, 0x186A508, 7, 0x233, 0x232, "mag229_b.00", false),
            233 => new(233, 0xA51F40, 0xA51F10, 0x18682F8, 0x1868398, 0x2796A20, 0x2796A38, 0xA525B0, 0xA57CA0, 0x2796A34, 0x2796A30, 0x1868750, 2, 0x233, 0x232, "mag232_b.00", false),
            231 => new(231, 0xA664A0, 0xA66470, 0x1869650, 0x186973C, 0x2796A90, 0x2796AA8, 0xA66B10, 0, 0x2796AA4, 0x2796AA0, 0x1869AF4, 4, 0x233, 0x232, "mag230_b.00", false),
            232 => new(232, 0xA5C2E0, 0xA5C2B0, 0x1868C88, 0x1868D60, 0x2796A58, 0x2796A70, 0xA5C950, 0, 0x2796A6C, 0x2796A68, 0x1869118, 4, 0x233, 0x232, "mag231_b.00", false),
            223 => new(223, 0xA8F890, 0xA8F860, 0x186BE34, 0x186BF5C, 0x2796B70, 0x2796B80, 0xA8FF00, 0xA96AF0, 0x2796BA4, 0x2796BA0, 0x186C314, 7, 0x233, 0x232, "mag222_b.00", false),
            221 => new(221, 0xAA5560, 0xAA5530, 0x186D234, 0x186D37C, 0x2796BE0, 0x2796BF0, 0xAA5BD0, 0xAAEA40, 0x2796C10, 0x2796C14, 0x186D7B4, 8, 0x233, 0x232, "mag220_b.00", false),
            240 => new(240, 0xA0B360, 0xA0B330, 0x1863D68, 0x1863E20, 0x27968A0, 0x27968B0, 0xA0B9D0, 0, 0x2796898, 0x279689C, 0x1864228, 3, 0x233, 0x232, "mag239_b.00", false),
            239 => new(239, 0xA15A30, 0xA15A00, 0x1864760, 0x1864864, 0x27968D8, 0x27968E8, 0xA160A0, 0xA1B840, 0x27968D4, 0x27968D0, 0x1864C1C, 6, 0x233, 0x232, "mag238_b.00", false),
            242 => new(242, 0x9F7D10, 0x9F7CE0, 0x18629A4, 0x1862A98, 0x2796828, 0x2796840, 0x9F8380, 0, 0x279683C, 0x2796838, 0x1862E50, 5, 0x233, 0x232, "mag241_b.00", false),
            241 => new(241, 0xA01E10, 0xA01DE0, 0x1863388, 0x1863478, 0x2796860, 0x2796878, 0xA02480, 0, 0x2796874, 0x2796870, 0x1863830, 5, 0x233, 0x232, "mag240_b.00", false),
            249 => new(249, 0x9B7380, 0x9B7350, 0x185E51C, 0x185E60C, 0x27966A0, 0x27966B8, 0x9B79F0, 0, 0x27966B0, 0x27966B4, 0x185E9C4, 5, 0x233, 0x232, "mag248_b.00", false),
            238 => new(238, 0xA1FDC0, 0xA1FD90, 0x1865154, 0x1865278, 0x2796910, 0x2796920, 0xA20430, 0xA25630, 0x279690C, 0x2796908, 0x1865630, 7, 0x233, 0x232, "mag237_b.00", false),
            253 => new(253, 0x997D10, 0x997CE0, 0x185C7D0, 0x185C8D0, 0x27965F8, 0x2796608, 0x998380, 0, 0x27965F0, 0x27965F4, 0x185CC88, 5, 0x233, 0x232, "mag252_b.00", false),
            250 => new(250, 0x9ABFF0, 0x9ABFC0, 0x185DB38, 0x185DC2C, 0x2796668, 0x2796680, 0x9AC660, 0, 0x2796678, 0x2796660, 0x185DFE4, 5, 0x233, 0x232, "mag249_b.00", false),
            252 => new(252, 0x9A2870, 0x9A2840, 0x185D1C0, 0x185D248, 0x2796630, 0x2796640, 0x9A2EE0, 0, 0x2796628, 0x279662C, 0x185D600, 1, 0x233, 0x232, "mag251_b.00", false),
            254 => new(254, 0x98D1B0, 0x98D180, 0x185BDF0, 0x185BEE0, 0x27965B8, 0x27965D0, 0x98D820, 0, 0x27965C8, 0x27965CC, 0x185C298, 5, 0x233, 0x232, "mag253_b.00", false),
            255 => new(255, 0x982650, 0x982620, 0x185B410, 0x185B500, 0x2796580, 0x2796598, 0x982CC0, 0, 0x2796590, 0x2796594, 0x185B8B8, 5, 0x233, 0x232, "mag254_b.00", false),
            256 => new(256, 0x979400, 0x9793D0, 0x185AA9C, 0x185AB20, 0x2796548, 0x2796560, 0x979A70, 0x97E0A0, 0x2796558, 0x2796540, 0x185AED8, 1, 0x233, 0x232, "mag255_b.00", false),
            258 => new(258, 0x964A00, 0x9649D0, 0x18596D4, 0x1859774, 0x27964D0, 0x27964E0, 0x965070, 0x96AC00, 0x27964F4, 0x27964F0, 0x1859B2C, 2, 0x233, 0x232, "mag257_b.00", false),
            257 => new(257, 0x96F290, 0x96F260, 0x185A064, 0x185A1AC, 0x2796510, 0x2796520, 0x96F900, 0x974E80, 0x279650C, 0x2796508, 0x185A564, 8, 0x233, 0x232, "mag256_b.00", false),
            261 => new(261, 0x9598D0, 0x9598A0, 0x1858BD8, 0x1858DE4, 0x2796158, 0x27963F8, 0x959F40, 0x960270, 0x27961E8, 0x27961EC, 0x185919C, 16, 0x2C8, 0x2CA, "mag260_b.00", false),
            262 => new(262, 0x94F9F0, 0x94F9C0, 0x18581A8, 0x18582E8, 0x2795DE0, 0x2796080, 0x950060, 0x955350, 0x2795DF0, 0x2795DD8, 0x18586A0, 8, 0x233, 0x232, "mag261_b.00", false),
            263 => new(263, 0x945810, 0x9457E0, 0x185777C, 0x18578B8, 0x2795DA8, 0x2795DB8, 0x945E80, 0x94B470, 0x2795DA4, 0x2795DA0, 0x1857C70, 8, 0x233, 0x232, "mag262_b.00", false),
            264 => new(264, 0x937EB0, 0x937E80, 0x1856D48, 0x1856E8C, 0x2795D68, 0x2795D78, 0x938520, 0x941060, 0x2795D8C, 0x2795D88, 0x1857244, 8, 0x233, 0x232, "mag263_b.00", true),
            265 => new(265, 0x92CBD0, 0x92CBA0, 0x1856304, 0x1856458, 0x2795D30, 0x2795D48, 0x92D240, 0x933930, 0x2795D44, 0x2795D40, 0x1856810, 9, 0x233, 0x232, "mag264_b.00", false),
            266 => new(266, 0x91F5E0, 0x91F5B0, 0x18558C8, 0x1855A14, 0x2795CF8, 0x2795D10, 0x91FC50, 0x928650, 0x2795D0C, 0x2795D08, 0x1855DCC, 8, 0x233, 0x232, "mag265_b.00", false),
            267 => new(267, 0x911FF0, 0x911FC0, 0x1854E84, 0x1854FD8, 0x2795CC0, 0x2795CD8, 0x912660, 0x91B060, 0x2795CD4, 0x2795CD0, 0x1855390, 9, 0x233, 0x232, "mag266_b.00", false),
            268 => new(268, 0x904A00, 0x9049D0, 0x1854440, 0x1854594, 0x2795C88, 0x2795C98, 0x905070, 0x90DA70, 0x2795CAC, 0x2795CA8, 0x185494C, 9, 0x233, 0x232, "mag267_b.00", false),
            269 => NativeBattleEffect269Profile.Create(),
            331 => NativeBattleEffect331Profile.Create(),
            270 => new(270, 0x8E9C30, 0x8E9C00, 0x1852FD0, 0x185311C, 0x2795C18, 0x2795C28, 0x8EA2A0, 0x8F2CA0, 0x2795C3C, 0x2795C38, 0x18534D4, 9, 0x233, 0x232, "mag269_b.00", false),
            243 => new(243, 0x9EEA90, 0x9EEA60, 0x1861FE0, 0x18620B4, 0x27967F0, 0x2796808, 0x9EF100, 0, 0x2796804, 0x2796800, 0x186246C, 4, 0x233, 0x232, "mag242_b.00", false) { ContactPublication = NativeBattleCinematicContactPublication.ContextOnly },
            244 => new(244, 0x9E5810, 0x9E57E0, 0x186161C, 0x18616F0, 0x27967C0, 0x27967D0, 0x9E5E80, 0, 0x27967BC, 0x27967B8, 0x1861AA8, 4, 0x233, 0x232, "mag243_b.00", false) { ContactPublication = NativeBattleCinematicContactPublication.ContextOnly },
            245 => new(245, 0x9DC590, 0x9DC560, 0x1860C58, 0x1860D2C, 0x2796788, 0x2796798, 0x9DCC00, 0, 0x2796784, 0x2796780, 0x18610E4, 4, 0x233, 0x232, "mag244_b.00", false) { ContactPublication = NativeBattleCinematicContactPublication.ContextOnly },
            246 => new(246, 0x9D3310, 0x9D32E0, 0x1860294, 0x1860368, 0x2796750, 0x2796760, 0x9D3980, 0, 0x2796748, 0x279674C, 0x1860720, 4, 0x233, 0x232, "mag245_b.00", false) { ContactPublication = NativeBattleCinematicContactPublication.ContextOnly },
            247 => new(247, 0x9C9890, 0x9C9860, 0x185F89C, 0x185F9A4, 0x2796718, 0x2796728, 0x9C9F00, 0x9CED90, 0x2796710, 0x2796714, 0x185FD5C, 6, 0x233, 0x232, "mag246_b.00", false) { ContactPublication = NativeBattleCinematicContactPublication.ContextOnly },
            _ => throw new NotSupportedException("The selected effect has no cinematic directory profile.")
        };
    }

    public bool HasVibrationDirectory => Effect is not (75 or 219 or 220 or 248 or 228 or 229 or 230 or 231 or 232 or 233 or 234 or 235 or 236 or 238 or 239 or 240 or 241 or 242 or 249 or 250 or 252 or 253 or 254 or 255 or 256 or 257 or 258 or 261 or 262 or 263 or 243 or 244 or 245 or 246 or 237);

    public int StaticLength => checked((int)(InstructionTable + 0x147 * 4 - InitializationAddress));

    public uint BoneTable => Effect switch
    {
        18 => 0x18769A4,
        269 => NativeBattleEffect269Profile.BoneTable,
        331 => NativeBattleEffect331Profile.BoneTable,
        75 or 77 or 208 or 211 or 219 or 220 => checked(OwnerDirectoryAddress + 0x28),
        248 => 0x185EFD4,
        201 => 0x1874B80,
        6 => 0x18774D4,
        202 => 0x1873FCC,
        203 => 0x1873198,
        204 => 0x1872630,
        205 => 0x1871ABC,
        206 => 0x1870F78,
        234 => 0x1867A30,
        235 => 0x186708C,
        236 => 0x1866698,
        237 => 0x1865C9C,
        228 => 0x186B56C,
        229 => 0x186AB70,
        230 => 0x186A178,
        232 => 0x1868D88,
        233 => 0x18683C0,
        231 => 0x1869764,
        223 => 0x186BF84,
        221 => 0x186D3A4,
        238 => 0x18652A0,
        239 => 0x186488C,
        240 => 0x1863E48,
        241 => 0x18634A0,
        242 => 0x1862AC0,
        249 => 0x185E634,
        250 => 0x185DC54,
        252 => 0x185D270,
        253 => 0x185C8F8,
        254 => 0x185BF08,
        255 => 0x185B528,
        256 => 0x185AB48,
        257 => 0x185A1D4,
        258 => 0x185979C,
        261 => 0x1858E0C,
        262 => 0x1858310,
        263 => 0x18578E0,
        264 => 0x1856EB4,
        265 => 0x1856480,
        266 => 0x1855A3C,
        267 => 0x1855000,
        268 => 0x18545BC,
        270 => 0x1853144,
        243 => 0x18620DC,
        244 => 0x1861718,
        245 => 0x1860D54,
        246 => 0x1860390,
        247 => 0x185F9CC,
        _ => throw new NotSupportedException("The selected effect has no cinematic bone table.")
    };

    public int BoneCount => Effect == 206 ? 32 : 18;
    public uint PrimitiveTable => checked(BoneTable + (uint)(BoneCount * 4));
    public uint PrimitiveSizes => checked(PrimitiveTable + 60 * 4);
    public uint SpriteTable => Effect switch
    {
        221 => 0x186D570,
        240 => throw new NotSupportedException("The selected cinematic effect invokes its particle sprite renderer directly."),
        _ => checked(PrimitiveSizes + 20)
    };
    public uint PlacementTable => Effect == 240 ? 0x1864010 : checked(SpriteTable + 11 * 4);
    public uint ParticleInstructionTable => checked(PlacementTable + 5 * 4);
    public uint DrawTable => checked(ParticleInstructionTable + 24 * 4);
}
