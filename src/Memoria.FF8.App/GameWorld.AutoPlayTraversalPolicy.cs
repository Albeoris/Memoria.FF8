using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

/// <summary>Traversal priorities and prerequisites for diagnostic coordinate exploration.</summary>
internal static class AutoPlayTraversalPolicy
{
    internal const string MissileLauncherProgram = "89A2114D0D0CE9310CFE1ECE116B57C9DA2C8E608194D3D11CD73C179D5031AC";
    internal const string CastleResurrectionPrisonProgram = "A46C209F553F536247233074C9332EC9982F49A2F868846F45474F441EDF388F";
    internal const string SphinxMagicProgram = "A5A07941BB1E40AC849E8F3A1B121BF08202C014AE395DE0D04EB0F1516953A9";
    internal const string CastleBridgeProgram = "54D1208457E90255DFC07DCC369078BE8BCDF87326DD714DB3AC36CC738330BA";

    internal static int? CastleSealChoice(string? program, DialogueState dialogue, NativeCommandSeal remaining)
    {
        const string sealChoiceProgram = "81BFBF31B7498C2B6630114ED7FA27F6590EF97AA59BD35CE3B4A3C5AA059160";
        if (program != sealChoiceProgram || remaining == NativeCommandSeal.None ||
            dialogue is not { ObjectId: 6, ScriptId: 25, Operation: 204, Channel: 1, MessageId: 9, FirstChoice: 1, LastChoice: 8, CanConfirm: true })
        {
            return null;
        }

        // NG-083: The common reward scene keeps a fixed row for each of the eight bits.
        return remaining.HasFlag(NativeCommandSeal.Resurrection) ? 7 : System.Numerics.BitOperations.TrailingZeroCount((uint)remaining) + 1;
    }

    // NG-010: This already required clothing interaction owns both entry ordering and its guarded native answer.
    internal static bool IsRequiredReloadInteraction(string visit, string eventId)
    {
        return RequiredReloadAppearance(visit, eventId).HasValue;
    }

    internal static AutoPlayReloadAppearance? RequiredReloadAppearance(string visit, string eventId) => (visit, eventId) is ("241:155", "241:line:12") ? new(0, 0) : null;

    internal static string? RequiredPurchaseInteraction(string visit) => visit == "127:205" ? "127:line:16" : null;

    internal static bool IsRequiredPurchaseInteraction(string visit, string eventId) => RequiredPurchaseInteraction(visit) == eventId;

    public static int ProgressionEntryOrder(AutoPlayVisit visit, AutoPlayEvent item)
    {
        return ProgressionEntryOrder(visit, item, 0, false, 0);
    }

    public static int ProgressionEntryOrder(AutoPlayVisit visit, AutoPlayEvent item, int galbadiaKeys, bool hasIntroductionLetter, int laboratoryProgress, bool sphinxDefeated = false, bool inTrainingClothes = false, bool admittedToOccupiedBalamb = false)
    {
        if (visit.Key.EndsWith(":894", StringComparison.Ordinal) && GalbadiaKeyRouteOrder(galbadiaKeys, item.Id) is int keyOrder)
        {
            return keyOrder;
        }
        if (visit.Key.EndsWith(":1350", StringComparison.Ordinal) && IntroductionLetterRouteOrder(item.Id, hasIntroductionLetter) is int letterOrder)
        {
            return letterOrder;
        }
        if (visit.Key.EndsWith(":1750", StringComparison.Ordinal) && LaboratoryRouteOrder(item.Id, laboratoryProgress) is int laboratoryOrder)
        {
            return laboratoryOrder;
        }
        if (visit.Key.EndsWith(":4050", StringComparison.Ordinal) && CastleRouteOrder(item.Id, sphinxDefeated) is int castleOrder)
        {
            return castleOrder;
        }
        if (BalambStationPassage(visit.Key) == item.Id)
        {
            return -1;
        }
        if (IsRequiredReloadInteraction(visit.Key, item.Id))
        {
            return -1;
        }
        if (IsRequiredPurchaseInteraction(visit.Key, item.Id))
        {
            return -2;
        }
        return (visit.Key, item.Id) switch
        {
            // NG-120: Prefer the original wardrobe after the Fire Cavern exam.
            ("240:33", "240:line:12") => -1,
            // NG-121: Prefer the original boarding line at the Balamb docks.
            ("123:40", "123:line:20") => -1,
            // NG-122: Follow the Garden exam route through the eastern hall.
            ("165:135", "165:gateway:4") or ("170:135", "170:talk:11") => -1,
            // NG-009: This authored entry follows the other reachable Garden frontiers.
            ("137:142", "137:line:15") => 1,
            // NG-010: Complete the ordinary clothing interaction before the night entrances.
            ("163:155", "163:line:17" or "163:line:18") => 1,
            // NG-123: Follow the original eastern training route after changing clothes.
            ("163:155", "163:line:16" or "163:gateway:0") or ("165:155", "165:gateway:4") or ("170:155", "170:line:27") when inTrainingClothes => -1,
            ("226:155", "226:gateway:0") or ("214:155", "214:gateway:0") or ("215:155", "215:line:12") or ("218:155", "218:line:10") when inTrainingClothes => -1,
            // NG-124: Return to the original dormitory route after the training scene.
            ("163:175", "163:line:16" or "163:gateway:0") or ("165:175", "165:gateway:3") or ("168:175", "168:gateway:0") => -1,
            ("174:175", "174:line:24") or ("231:177", "231:line:11") => -1,
            // NG-125: Prefer the actual world entrance and the first station contact.
            ("world:205", "world-entry:106:1") or ("127:205", "127:gateway:1") or ("104:205", "104:line:17") => -1,
            // NG-019: Quistis advances this phase once the ordinary approach is available.
            ("679:324", "679:talk:3") => -1,
            // NG-020: Prefer the station exits toward Caraway's guard during this phase.
            ("720:351", "720:gateway:0") => -1,
            ("752:351", "752:gateway:1") => -2,
            ("753:351", "753:gateway:1") => -3,
            ("758:350", "758:gateway:4" or "758:gateway:5" or "758:gateway:6" or "758:gateway:7" or "758:gateway:8" or "758:gateway:9") => -1,
            ("756:350" or "756:351", "756:gateway:4" or "756:gateway:5" or "756:gateway:6") => -4,
            ("760:350" or "760:351", "760:gateway:3" or "760:gateway:4" or "760:gateway:5") => -5,
            ("761:350" or "761:351", "761:talk:15") => -6,
            // NG-027: Carry the maintenance assignment between the two soldiers.
            ("781:458" or "781:460", "781:gateway:2") => -1,
            ("772:458" or "772:460", "772:talk:15") => -1,
            ("777:459", "777:talk:7") => -1,
            // NG-028: Complete the missile targeting sequence before the escape.
            ("781:461", "781:gateway:3") => -1,
            ("780:461", "780:gateway:0") => -2,
            ("779:461", "779:talk:16" or "779:line:18") => -3,
            ("779:462", "779:gateway:1" or "779:line:22") => -1,
            ("771:462", "771:line:13") => -2,
            ("771:463", "771:gateway:0") => -1,
            ("779:464" or "779:465", "779:gateway:0") => -1,
            ("780:464" or "780:465", "780:gateway:1") => -2,
            ("781:464" or "781:465", "781:gateway:1" or "781:line:15" or "781:line:16" or "781:line:20") => -3,
            ("782:464" or "782:465", "782:line:15" or "782:line:16") => -4,
            ("777:467", "777:line:11") => -1,
            ("777:468", "777:line:12") => -1,
            ("782:468", "782:line-action:14") => -2,
            ("781:468", "781:talk:10" or "781:line:17") => -1,
            ("769:474" or "769:475", "769:line-action:26") => -1,
            ("769:477", "769:gateway:0") => -1,
            ("770:477" or "770:478", "770:line-action:9") => -2,
            ("770:478", "770:gateway:1") => -1,
            ("778:478", "778:gateway:2") => -1,
            // NG-029: Continue inside Garden after the party returns from the missile base.
            ("159:490", "159:gateway:0") => -1,
            // NG-030: Follow Xu from the Garden lobby through the second floor to Cid.
            ("159:510", "159:gateway:0") => -1,
            ("160:510", "160:gateway:0") => -2,
            ("161:510", "161:gateway:0" or "161:gateway:1" or "161:gateway:2") => -3,
            ("162:510", "162:gateway:3" or "162:gateway:4" or "162:gateway:5") => -4,
            ("163:510", "163:line:16") => -5,
            ("167:510", "167:gateway:5") => -6,
            ("172:510", "172:line:12") => -7,
            ("137:510", "137:line:15") => -8,
            ("142:510", "142:gateway:0") => -9,
            ("143:514", "143:line:13") => -1,
            ("142:514", "142:gateway:1") => -2,
            ("137:514", "137:line:14") => -3,
            ("249:518", "249:line:12") => -1,
            ("251:518", "251:talk:9") => -2,
            // NG-031: Open the MD level valve before taking the lower ladder.
            ("194:530", "194:gateway:0") => -1,
            ("195:530", "195:line-action:7") => -2,
            ("196:530", "196:gateway:0") => -3,
            ("197:530", "197:line-action:7" or "197:line-action:8") => -4,
            ("197:531", "197:gateway:0") => -1,
            ("196:531", "196:line-action:8") => -2,
            // NG-032: Operate the MD control before descending from the reunion room.
            ("204:539", "204:line-action:8") => -1,
            ("204:540", "204:line-action:7") => -1,
            ("205:540", "205:line-action:11") => -2,
            ("205:541", "205:line:9") => -1,
            ("205:542", "205:gateway:0") => -1,
            ("206:542", "206:line-action:7") => -2,
            // NG-033: Activate the MD console using the center switch, then the left switch.
            ("209:550", "209:line-action:6") => -1,
            ("209:554", "209:line-action:7") => -1,
            // NG-034: Inspect the exterior before taking the bridge lift.
            ("254:560", "254:line:9") => -1,
            ("249:560", "249:line:11") => -2,
            ("137:560", "137:line:15") => -3,
            ("139:560", "139:gateway:0") => -4,
            ("143:560", "143:line:15") => -5,
            // NG-035: Follow the faculty summons to the basement.
            ("163:575", "163:line:16") => -1,
            ("167:575", "167:gateway:5") => -2,
            ("172:575", "172:line:12") => -3,
            ("192:600", "192:line:13") => -1,
            // NG-036: Visit the infirmary after NORG, then return to the lobby for Xu.
            ("163:610", "163:line:16") => -1,
            ("167:610", "167:gateway:3") => -2,
            ("168:610", "168:line:24") => -3,
            ("179:610", "179:talk:10") => -4,
            ("179:612", "179:line:12") => -1,
            ("168:612", "168:line:22") => -2,
            ("167:612", "167:line:20" or "167:line:21") => -3,
            ("163:614", "163:line:16") => -1,
            ("167:614", "167:gateway:5") => -2,
            ("172:614", "172:line:12") => -3,
            ("137:614", "137:line:15") => -4,
            ("139:614" or "142:614", "139:gateway:0" or "142:gateway:0") => -5,
            ("143:614", "143:line:15") => -6,
            // NG-038: Follow Cid's request to find Ellone in the library.
            ("163:616", "163:line:16") => -1,
            ("167:616", "167:gateway:4") => -2,
            ("171:616", "171:line:20") => -3,
            ("145:616", "145:line:23" or "145:line:24") => -4,
            ("147:616", "147:line:17" or "147:line:18") => -4,
            // NG-039, NG-040: Use the second-floor deck to reach Fishermans Horizon.
            ("163:639" or "163:640", "163:line:16") => -1,
            ("171:639" or "171:640", "171:line:19") => -1,
            ("174:639" or "174:640", "174:gateway:0") => -1,
            ("168:639" or "168:640", "168:line:22") => -2,
            ("167:639" or "167:640", "167:gateway:5") => -3,
            ("172:639" or "172:640", "172:line:12") => -4,
            ("254:639" or "254:640", "254:line:9") => -3,
            ("249:639" or "249:640", "249:line:11") => -4,
            ("137:639" or "137:640", "137:line:15") => -5,
            ("139:639" or "142:639" or "139:640" or "142:640", "139:gateway:0" or "142:gateway:0") => -6,
            ("143:639" or "143:640", "143:line:15") => -7,
            // NG-040: Follow the dock guide's directions to the mayor.
            ("601:640", "601:gateway:0") => -8,
            ("630:640", "630:line:7") => -9,
            ("625:640", "625:line:16" or "625:talk:18") => -10,
            ("600:640", "600:gateway:0") => -11,
            ("610:640", "610:gateway:1") => -12,
            ("619:640", "619:gateway:0") => -13,
            ("632:640", "632:gateway:0") => -14,
            ("636:640", "636:gateway:0") => -15,
            ("637:640", "637:line:8") => -16,
            // NG-041: Rejoin Selphie and Irvine on the stage after returning to Garden.
            ("174:655", "174:gateway:0") => -1,
            ("168:655", "168:line:23") => -2,
            ("185:655", "185:line:11") => -3,
            ("184:655", "184:talk:4") => -4,
            // NG-042: The original field scripts enable the current performer's approval actor.
            ("633:692", "633:talk:3" or "633:talk:6" or "633:talk:8" or "633:talk:9") => -1,
            // NG-043: Return to the bridge for the departure briefing.
            ("245:743", "245:line:13") => -1,
            ("145:743", "145:line:21") => -1,
            ("147:743", "147:line:15") => -1,
            ("174:743", "174:gateway:0") => -2,
            ("171:743", "171:line:19") => -2,
            ("168:743", "168:line:22") => -3,
            ("163:743", "163:line:16") => -3,
            ("167:743", "167:gateway:5") => -4,
            ("172:743", "172:line:12") => -5,
            ("249:743", "249:line:12") => -6,
            ("254:743", "254:talk:6") => -7,
            ("257:743", "257:talk:8") => -8,
            // NG-045: Learn the guard's refusal, then approach the two native contact lines in order.
            ("107:750", "107:talk:10") when !admittedToOccupiedBalamb => -4,
            ("107:750", "107:line:13") when !admittedToOccupiedBalamb => -3,
            ("107:750", "107:line:12") when !admittedToOccupiedBalamb => -2,
            ("107:750", "107:gateway:0" or "107:gateway:1") when !admittedToOccupiedBalamb => -1,
            // NG-048: Follow the battle orders to the quad, then meet Zell and return by the native bridge event.
            ("173:852", "173:gateway:0" or "173:gateway:1" or "173:gateway:2") => -1,
            ("166:852", "166:gateway:3") => -2,
            ("169:852", "169:gateway:1") => -3,
            ("173:854", "173:gateway:0" or "173:gateway:1" or "173:gateway:2") => -1,
            ("166:854", "166:gateway:3") => -2,
            ("169:854", "169:gateway:1") => -3,
            ("185:854", "185:line:11") => -4,
            ("188:854", "188:push:1") => -5,
            ("188:856", "188:line:7") => -5,
            // NG-049: Follow the rescue order through the 2F elevator and classroom.
            ("164:874" or "164:876" or "164:878", "164:gateway:0" or "164:gateway:1") => -1,
            ("185:874" or "185:876" or "185:878", "185:line:10" or "185:gateway:1") => -2,
            ("169:874" or "169:876" or "169:878", "169:gateway:0") => -3,
            ("166:874" or "166:876" or "166:878", "166:gateway:4") => -4,
            ("173:874" or "173:876" or "173:878", "173:line:6") => -5,
            ("138:874" or "138:876" or "138:878", "138:gateway:0") => -6,
            ("140:874" or "140:876" or "140:878", "140:gateway:1" or "140:line:15") => -7,
            ("233:880", "233:talk:8") => -8,
            ("233:882", "233:gateway:0") => -8,
            // NG-052: After Seifer the original auditorium route owns the disc conclusion.
            ("715:895", "715:line:8") => -1,
            ("714:895", "714:line:8") => -2,
            ("676:895", "676:gateway:0" or "676:gateway:1" or "676:gateway:2") => -3,
            ("691:895", "691:gateway:1") => -4,
            ("692:895", "692:gateway:1" or "692:gateway:2") => -5,
            ("687:895", "687:line:6") => -6,
            // NG-053: Leave the Garden for the first visit to Edea after the infirmary scene.
            ("245:912", "245:line:13") => -1,
            ("145:912", "145:line:21" or "145:line:18") => -2,
            ("174:912", "174:gateway:0") => -3,
            ("171:912", "171:line:19") => -3,
            ("168:912", "168:line:22") => -3,
            ("163:912", "163:line:16") => -3,
            ("167:912", "167:gateway:5") => -4,
            ("172:912", "172:line:12") => -5,
            ("249:912", "249:line:12") => -6,
            ("254:912", "254:talk:6") => -7,
            ("257:912", "257:talk:8") => -8,
            // NG-055: Complete Edea's ordinary dialogue and contact sequence.
            ("505:1091" or "505:1092", "505:gateway:1") => -1,
            ("503:1091" or "503:1092", "503:gateway:0") => -1,
            ("502:1091", "502:talk:6") => -3,
            ("502:1092", "502:gateway:1") => -2,
            ("499:1092" or "499:1095", "499:line:8") => -4,
            ("499:1093" or "499:1094", "499:talk:7") => -3,
            // NG-056: Return to Rinoa's infirmary room after Edea's conversation.
            ("257:1105" or "257:1545", "257:line:16") => -1,
            ("254:1105" or "254:1545", "254:line:9") => -2,
            ("249:1105" or "249:1545", "249:line:11") => -3,
            ("137:1105" or "137:1545", "137:line:14") => -4,
            ("172:1105" or "172:1545", "172:line:13" or "172:line:15") => -5,
            ("167:1105" or "167:1545", "167:gateway:3") => -6,
            ("168:1105" or "168:1545", "168:line:24") => -7,
            ("179:1105" or "179:1545", "179:line:13" or "179:line-action:13") => -8,
            // NG-058: Return to the orphanage for the introduction letter.
            ("180:1350", "180:line:11") => -1,
            ("179:1350", "179:line:12") => -1,
            ("168:1350", "168:line:22") => -2,
            ("167:1350", "167:gateway:0" or "167:gateway:1" or "167:gateway:2") => -3,
            ("163:1350", "163:line:17" or "163:line:18") => -4,
            // NG-062: Take the original deck passage to the White SeeD leader.
            ("853:1350", "853:gateway:0" or "853:gateway:1") => -1,
            ("849:1350", "849:gateway:1") => -2,
            ("857:1350", "857:talk:7") => -3,
            // NG-063: Complete the station reunion before leaving for the lake.
            ("547:1600", "547:talk:7") => -1,
            ("547:1650", "547:line:11") => -1,
            // NG-064: Follow the forward lake passages and the original boss trigger.
            ("516:1700", "516:gateway:0") => -1,
            ("512:1700" or "512:1715", "512:gateway:0" or "512:gateway:1") => -2,
            ("513:1715" or "513:1725", "513:gateway:0" or "513:gateway:1" or "513:gateway:2") => -3,
            ("511:1715" or "511:1725", "511:gateway:0") => -4,
            ("517:1715" or "517:1725", "517:gateway:2" or "517:gateway:3") => -5,
            ("514:1715", "514:line:9") => -6,
            ("514:1725", "514:gateway:2" or "514:gateway:3") => -6,
            // NG-065: Reveal and climb the original Esthar ladder.
            ("518:1725" or "518:1730", "518:line:8" or "518:line-action:8") => -1,
            ("554:1730", "554:gateway:1") => -2,
            // NG-066: Complete the hidden console and follow the original lift.
            ("555:1730" or "555:1740", "555:line:8" or "555:line-action:8") => -3,
            ("555:1745", "555:gateway:0") => -3,
            ("550:1745", "550:line:8" or "550:line-action:8") => -4,
            ("553:1745", "553:line:9") => -5,
            // NG-068: Take the ground-level Esthar passages toward Lunar Gate.
            ("534:2000", "534:gateway:0") => -1,
            ("533:2000", "533:gateway:1") => -2,
            ("532:2000", "532:line:9") => -3,
            ("449:2000", "449:gateway:0" or "449:gateway:1" or "449:gateway:2" or "449:gateway:3") => -4,
            ("440:2000", "440:gateway:0") => -5,
            ("443:2000", "443:gateway:2" or "443:gateway:3") => -6,
            ("414:2000", "414:gateway:1" or "414:gateway:2") => -6,
            ("404:2000", "404:gateway:3" or "404:gateway:4") => -7,
            ("402:2000", "402:gateway:2" or "402:gateway:3") => -8,
            ("420:2000", "420:gateway:6") => -9,
            ("422:2000", "422:line:8") => -10,
            // NG-069: Return to Esthar and reach Odine's ground-party briefing.
            ("422:2145", "422:line:11") => -1,
            ("420:2145", "420:gateway:2" or "420:gateway:3") => -2,
            ("452:2145", "452:gateway:3" or "452:gateway:4" or "452:gateway:5") => -3,
            ("437:2145", "437:gateway:6") => -4,
            ("434:2145", "434:talk:7" or "434:gateway:1") => -5,
            ("528:2145", "528:talk:8") => -6,
            ("530:2145", "530:gateway:0") => -7,
            ("524:2145", "524:talk:9") => -8,
            // NG-070: Leave the laboratory after the briefing to start the countdown.
            ("524:2300", "524:gateway:0") => -1,
            ("530:2300", "530:talk:7") => -2,
            ("528:2300", "528:line:12") => -3,
            // NG-071: Follow the medical transfer and original Lunar Base briefing.
            ("864:2502", "864:gateway:0") => -1,
            ("861:2502", "861:talk:7" or "861:line:9") => -2,
            ("873:2504", "873:gateway:2") => -3,
            ("867:2504", "867:gateway:0") => -4,
            ("868:2512" or "868:2514", "868:gateway:0") => -5,
            ("867:2512" or "867:2514", "867:gateway:1") => -6,
            ("873:2512" or "873:2514", "873:gateway:0") => -7,
            ("874:2512", "874:gateway:0") => -8,
            ("862:2512", "862:line:12" or "862:line-action:12") => -9,
            ("862:2514", "862:gateway:1") => -8,
            ("874:2514", "874:gateway:2") => -8,
            ("875:2514", "875:gateway:1") => -9,
            ("865:2514", "865:talk:6") => -10,
            ("874:2514", "874:line:13" or "874:line-action:13") => -10,
            // NG-072: Follow Rinoa's original Lunar Cry sequence.
            ("862:2520" or "862:2522" or "862:2524" or "862:2525", "862:gateway:1") => -1,
            ("874:2520" or "874:2522" or "874:2524" or "874:2525", "874:gateway:1") => -2,
            ("873:2528", "873:gateway:0") => -3,
            ("874:2528" or "874:2532", "874:gateway:0") => -4,
            ("862:2532", "862:push:3" or "862:line:12" or "862:line-action:12") => -5,
            ("862:2534" or "862:2536", "862:gateway:1") => -6,
            ("874:2534" or "874:2536", "874:gateway:2") => -7,
            ("873:2536" or "873:2538", "873:gateway:0") => -7,
            ("875:2536" or "875:2538", "875:gateway:2") => -8,
            ("866:2536", "866:push:6") => -9,
            ("866:2538", "866:talk:11") => -10,
            // NG-073: Follow the original airlock pursuit and evacuation.
            ("866:2542", "866:line:13" or "866:line-action:13") => -1,
            ("864:2544", "864:gateway:1" or "864:gateway:2" or "864:gateway:3" or "864:gateway:4" or "864:gateway:5" or "864:gateway:6") => -2,
            ("866:2544" or "866:2546", "866:gateway:0") => -3,
            ("875:2544" or "875:2546", "875:gateway:0") => -4,
            ("874:2546" or "874:2550", "874:gateway:0") => -5,
            ("862:2546" or "862:2550", "862:talk:11") => -6,
            ("862:2552", "862:gateway:0") => -7,
            ("863:2552", "863:line:9" or "863:line-action:9") => -8,
            ("870:2552", "870:gateway:0") => -9,
            // NG-077: Cross the original Memorial admission and capsule triggers.
            ("497:3167", "497:gateway:0") => -1,
            ("489:3167", "489:line:19" or "489:line-action:19") => -2,
            ("489:3200", "489:gateway:0") => -3,
            ("869:3210", "869:line:15" or "869:line-action:15") => -4,
            ("869:3220", "869:gateway:0") => -5,
            ("491:3220", "491:line:9" or "491:line-action:9") => -6,
            ("489:3300", "489:line:16" or "489:line:17" or "489:line:18") => -7,
            // NG-078: Reach the original flower field and return for the invitation.
            ("505:3400" or "505:3410" or "505:3494", "505:gateway:0") => -1,
            ("506:3498", "506:talk:5") => -2,
            ("506:3500", "506:gateway:0") => -3,
            // NG-079: Exit to the parked ship, then use the authorized palace approach.
            ("499:3600", "499:gateway:0") => -1,
            ("503:3600", "503:gateway:0") => -2,
            ("502:3600", "502:gateway:2") => -3,
            ("505:3600", "505:gateway:2") => -4,
            ("462:3600", "462:gateway:0") => -5,
            ("465:3600", "465:gateway:0" or "465:gateway:4") => -6,
            ("412:3600", "412:gateway:0" or "412:gateway:1") => -7,
            ("447:3600", "447:gateway:0") => -8,
            ("441:3600", "441:gateway:2" or "441:gateway:3" or "441:gateway:4") => -9,
            ("450:3600", "450:line:9" or "450:line-action:9") => -10,
            ("532:3600", "532:gateway:0") => -11,
            ("533:3600", "533:line:11") => -12,
            ("973:3600", "973:gateway:1") => -13,
            ("536:3600", "536:gateway:0") => -14,
            ("537:3600", "537:line:9") => -15,
            ("539:3601" or "539:3602" or "539:3604", "539:talk:6") => -16,
            // NG-080: Return to the native Pandora approach after the assault.
            ("968:3800", "968:talk:1" or "968:talk:4" or "968:talk:5") => -1,
            // NG-081: Take the original lifts and high control-room route.
            ("378:3802", "378:gateway:0") => -1,
            ("379:3802", "379:gateway:0") => -2,
            ("380:3802", "380:gateway:1") => -3,
            ("373:3802", "373:gateway:1" or "373:gateway:2") => -4,
            ("375:3802", "375:line:8" or "375:line-action:8") => -5,
            ("371:3802", "371:line:9" or "371:line-action:9") => -6,
            ("392:3802", "392:gateway:0") => -7,
            ("401:3802", "401:gateway:3") => -8,
            ("369:3810", "369:gateway:2") => -9,
            // NG-082: Approach Adel after the disc change, then follow the future SeeDs.
            ("352:3860", "352:gateway:0" or "352:gateway:1" or "352:gateway:2" or "352:gateway:3") => -1,
            ("369:3860", "369:gateway:1") => -2,
            ("348:3860", "348:gateway:0") => -3,
            ("349:3860", "349:gateway:0") => -4,
            ("971:4000", "971:gateway:0") => -5,
            ("972:4000", "972:gateway:0") => -6,
            ("597:4000" or "597:4005" or "597:4010", "597:gateway:0" or "597:gateway:1") => -7,
            ("599:4005" or "599:4010", "599:gateway:3") => -8,
            ("598:4005" or "598:4010", "598:gateway:0" or "598:gateway:1") => -9,
            ("596:4005" or "596:4010", "596:line:7" or "596:line-action:7") => -10,
            _ => 0
        };
    }

    private static int? IntroductionLetterRouteOrder(string eventId, bool hasLetter)
    {
        // NG-060: Talk to Edea before retracing the ordinary orphanage exit.
        return (hasLetter, eventId) switch
        {
            (false, "505:gateway:1" or "503:gateway:0" or "502:gateway:1" or "499:talk:7") => -1,
            (true, "499:gateway:0" or "503:gateway:0" or "502:gateway:2" or "505:gateway:2") => -1,
            _ => null
        };
    }

    private static int? LaboratoryRouteOrder(string eventId, int progress)
    {
        // NG-067: Take the laboratory lift and use the console before entering Ellone's room.
        return (progress, eventId) switch
        {
            (< 2, "529:talk:3" or "531:gateway:0" or "526:line-action:5") => -1,
            (>= 2, "526:line:8" or "531:talk:3" or "529:line:11") => -1,
            _ => null
        };
    }

    internal static string? GardenExamPassage(string visitKey, float? playerY)
    {
        // NG-122: The lateral return from Cid's hall lands beyond the story-135 crossing.
        return visitKey switch
        {
            "165:135" when playerY < -9209 => "165:line:29",
            "175:135" => "175:line:14",
            _ => null
        };
    }

    internal static string? GardenOpeningPassage(string visitKey, bool quistisPresent, Func<string, bool> canApproach)
    {
        // NG-137: Use the original front walk to Quistis before optional Garden routes.
        string[] passages = visitKey switch
        {
            "165:17" => ["165:gateway:0", "165:gateway:1", "165:gateway:2"],
            "163:17" => ["163:line:17", "163:line:18"],
            "162:17" => ["162:gateway:0", "162:gateway:1", "162:gateway:2"],
            "161:17" => ["161:gateway:3"],
            "160:17" => ["160:gateway:1"],
            "159:17" when quistisPresent => ["159:line:13"],
            "159:17" => ["159:line:11"],
            _ => []
        };
        return passages.FirstOrDefault(canApproach);
    }

    // NG-137: Continue the original Fire Cavern entrance and qualification after Quistis joins.
    internal static bool WantsFireCavernEntrance(int story, bool quistisPresent) => quistisPresent && story is >= 17 and < 30;

    internal static int? StrategicFireCavernDialogueSelection(string? programHash, DialogueState dialogue)
    {
        // NG-137: Accept the original qualification and choose its longest offered timer.
        const string stockProgram = "CBF3122BECCE857482F93D49D96ECAC41B57B8A42776F9426779AC15EEA5D7E6";
        const string alternateProgram = "BD0038DBACCB4D911689A7251398CE94D5DF0127E1E6AFC27C1E6415900FEC79";
        return (programHash, dialogue) switch
        {
            (stockProgram, { ObjectId: 11, ScriptId: 66, Operation: 523, MessageId: 4, FirstChoice: 0, LastChoice: 1 }) or
            (alternateProgram, { ObjectId: 11, ScriptId: 66, Operation: 629, MessageId: 4, FirstChoice: 0, LastChoice: 1 }) => 0,
            (stockProgram, { ObjectId: 11, ScriptId: 66, Operation: 565, MessageId: 9, FirstChoice: 0, LastChoice: 3 }) or
            (alternateProgram, { ObjectId: 11, ScriptId: 66, Operation: 671, MessageId: 9, FirstChoice: 0, LastChoice: 3 }) => 3,
            _ => null
        };
    }

    internal static string? FireCavernExamPassage(int field, int story, NativeExamTimerState? timer, IReadOnlyList<AutoPlayTarget> targets, Func<string, bool> canApproach)
    {
        if (story is < 17 or >= 30)
        {
            return null;
        }
        if (field == 136 && story < 20)
        {
            return canApproach("136:line:9") ? "136:line:9" : null;
        }
        if (field == 129 && !CanEnterField(129, 131, story, timer))
        {
            return new[] { "129:talk:9", "129:talk:10" }.FirstOrDefault(canApproach);
        }
        bool examActive = story >= 21 && timer is { TimerMemoryActivated: true, DisplayEnabled: true, Alternatives.Length: > 0 } && timer.Alternatives.All(alternative => alternative.Remaining > 0);
        if (examActive && field == 135 && story < 24 && canApproach("135:line:9"))
        {
            return "135:line:9";
        }
        int destination = field switch
        {
            136 => 129,
            129 => 131,
            >= 131 and <= 134 when examActive => field + 1,
            135 when examActive && story >= 24 => 130,
            _ => -1
        };
        return destination < 0 ? null : targets.FirstOrDefault(target => target.DestinationField == destination && canApproach(target.CoverageId))?.CoverageId;
    }

    internal static string? BalambStationPassage(string visitKey)
    {
        // NG-125: Reuse the ordinary exits even when their survey is complete.
        return visitKey switch
        {
            "150:205" => "150:line:19",
            "145:205" => "145:line:21",
            "230:205" => "230:line:18",
            "226:205" => "226:line:15",
            "170:205" => "170:line:25",
            "165:205" => "165:gateway:0",
            "163:205" => "163:line:17",
            "162:205" => "162:gateway:0",
            "161:205" => "161:gateway:3",
            "160:205" => "160:gateway:1",
            "159:205" => "159:line:13",
            "106:205" => "106:gateway:0",
            "102:205" => "102:gateway:0",
            "114:205" => "114:gateway:0",
            _ => null
        };
    }

    internal static string? OrphanageDeparturePassage(string visitKey)
    {
        return visitKey switch
        {
            "499:3600" => "499:gateway:0",
            "503:3600" => "503:gateway:0",
            "502:3600" => "502:gateway:2",
            "505:3600" => "505:gateway:2",
            _ => null
        };
    }

    internal static string? TimberBroadcastPassage(string visitKey, int timberPhase)
    {
        // NG-127: Enter the studio while the original soldier is inactive.
        if (visitKey == "927:280")
        {
            return "927:line:13";
        }
        return (visitKey, timberPhase) switch
        {
            // NG-126: Follow the original pub exit and alley after the drifter moves.
            ("918:270", >= 184) => "918:gateway:2",
            ("920:270", >= 184) => "920:gateway:4",
            ("921:270", >= 184) => "921:gateway:2",
            ("922:270", >= 184) => "922:gateway:1",
            ("912:270", >= 184) => "912:gateway:0",
            ("897:270", >= 184) => "897:gateway:0",
            ("898:270", >= 184) => "898:gateway:0",
            // NG-128: Rejoin the party before departing Timber.
            ("900:285", 204) => "900:gateway:1",
            ("899:285", 204) => "899:gateway:1",
            ("916:285", 204) => "916:gateway:0",
            ("917:285", 204) => "917:gateway:0",
            ("918:285", 204) => "918:gateway:2",
            ("908:285", 204) => "908:gateway:2",
            ("920:285", 204) => "920:gateway:4",
            ("921:285", 206) => "921:gateway:1",
            ("923:285", 206) => "923:gateway:2",
            ("924:285", 206) => "924:line:10",
            _ => null
        };
    }

    internal static string? GalbadiaGardenPassage(string visitKey, bool hasStationFare)
    {
        // NG-129: Meet Martine before leaving Galbadia Garden for the train.
        return visitKey switch
        {
            "712:330" or "712:333" => "712:talk:3",
            "world:330" or "world:333" => "world-entry:712:6",
            "904:330" => "904:gateway:0",
            "908:330" => "908:gateway:2",
            "911:330" => "911:gateway:0",
            "910:330" => "910:gateway:1",
            "920:330" => "920:gateway:2",
            "918:330" => "918:gateway:0",
            "917:330" => "917:gateway:1",
            "900:330" => "900:gateway:1",
            "916:330" => "916:gateway:2",
            "899:330" => "899:gateway:0",
            // NG-130: Take the original route back to the station after Irvine joins.
            "676:345" => "676:gateway:0",
            "677:345" => "677:gateway:2",
            "679:345" => "679:gateway:1",
            "680:345" => "680:gateway:1",
            "681:345" => "681:gateway:1",
            "682:345" => "682:gateway:3",
            "685:345" => "685:gateway:3",
            "686:345" => "686:gateway:1",
            "687:345" => "687:gateway:0",
            "690:345" => "690:gateway:2",
            "691:345" => "691:gateway:2",
            "692:345" => "692:gateway:0",
            "697:345" => "697:gateway:0",
            "702:345" => "702:gateway:0",
            "712:345" => "712:gateway:5",
            "world:345" when hasStationFare => "world-entry:708:7",
            "708:345" when hasStationFare => "708:talk:6",
            _ => null
        };
    }

    private const string JuliaBarProgram = "02B74594BBABE623DE35BFC9EC6002CA19FFA17F2B25E9941B1AD60DEE804F1E";
    private const string TimberTrainProgram = "115AA71F44E20A1DFE9310C21F04942FA2D76AFD58DB6902439411739002708A";

    internal static string? ForwardStoryPassage(string visitKey, string programHash, int? trainPhase, Func<string, bool> canApproach)
    {
        string? target = (visitKey, programHash, trainPhase) switch
        {
            // NG-139: Follow the original bar passage and Julia's invitation.
            ("736:223", "E6B04BF7FD333E068647215BB558B5B256EA86EF440425C842D297878B4D53B0", _) => "736:gateway:1",
            ("717:223", JuliaBarProgram, _) => "717:talk:10",
            // NG-140: Start the operation through Watts after the original briefing.
            ("893:255", "EB305A3064C5AF9E4D3F2BA80A88F18CBBD3510E9623EFF0C2EDB42253EE2915", 112) => "893:gateway:0",
            ("892:255", TimberTrainProgram, 112) => "892:talk:4",
            // NG-140: Speak to Zone after the native uncoupling operation succeeds.
            ("892:255", TimberTrainProgram, 154) => "892:talk:3",
            _ => null
        };
        return target is not null && canApproach(target) ? target : null;
    }

    internal static int? ForwardStoryChoice(string visitKey, string programHash, int? trainPhase, DialogueState dialogue)
    {
        if (!dialogue.CanConfirm)
        {
            return null;
        }
        return (visitKey, programHash, trainPhase, dialogue) switch
        {
            ("717:223", JuliaBarProgram, _, { Channel: 1, ObjectId: 6, FirstChoice: 0, LastChoice: 2, ScriptId: 30, Operation: 130, MessageId: 2 }) => 1,
            ("717:223", JuliaBarProgram, _, { Channel: 1, ObjectId: 6, FirstChoice: 0, LastChoice: 2, ScriptId: 31, Operation: 216, MessageId: 4 }) => 1,
            ("892:255", TimberTrainProgram, 112, { Channel: 0, ObjectId: 4, FirstChoice: 2, LastChoice: 3, ScriptId: 67, Operation: 1224, MessageId: 25 }) => 3,
            ("892:255", TimberTrainProgram, 154, { Channel: 0, ObjectId: 3, FirstChoice: 2, LastChoice: 3, ScriptId: 56, Operation: 875, MessageId: 47 }) => 3,
            _ => null
        };
    }

    internal static string? CarawayTourPassage(string visitKey)
    {
        // NG-131: Finish Caraway's demonstration, then return to the mansion.
        return visitKey switch
        {
            "717:362" => "717:gateway:0",
            "736:362" => "736:gateway:0",
            "737:362" => "737:gateway:0",
            "741:362" => "741:gateway:1",
            "742:362" => "742:gateway:3",
            "743:362" => "743:gateway:0",
            "728:362" => "728:gateway:0",
            "729:362" => "729:talk:6",
            "731:362" => "731:gateway:0",
            "751:362" => "751:gateway:1",
            "761:362" => "761:gateway:0",
            "729:364" => "729:gateway:2",
            "728:364" => "728:gateway:1",
            "751:364" => "751:gateway:0",
            "761:364" => "761:gateway:1",
            "726:364" => "726:line:9",
            "723:364" => "723:line:8",
            _ => null
        };
    }

    internal static string? DelingRescuePassage(string visitKey)
    {
        // NG-132: Reach the clock and speak to the sniper team after the rescue.
        return visitKey switch
        {
            "754:387" => "754:gateway:0",
            "748:387" => "748:gateway:0",
            "749:387" => "749:gateway:0",
            "746:387" => "746:talk:6",
            "716:387" => "716:talk:6",
            _ => null
        };
    }

    internal static string? DelingSewerPassage(string visitKey, int route, Func<string, bool> canApproach)
    {
        // NG-133: Follow the authored opposite-side route through the sewers.
        string[] contacts = (visitKey, route) switch
        {
            ("763:388", 16) => ["763:line:7"],
            ("764:388", 3) => ["764:line:12"],
            ("762:388", 4) => ["762:line:8"],
            ("765:388", 5) => ["765:line:9"],
            ("763:388", 8 or 13) => ["763:line:8"],
            ("766:388", 6) => ["766:line:9", "766:line:7", "766:line:6"],
            ("766:388", 7) => ["766:line:9", "766:line:7"],
            ("765:388", 2) => ["765:line:8", "765:line:11", "765:line:7"],
            ("762:388", 1) => ["762:line:9"],
            ("764:388", 0) => ["764:line:11"],
            ("764:388", 9) => ["764:line:10", "764:line:9"],
            ("762:388", 10) => ["762:line:7"],
            ("733:388", 10) => ["733:line:7"],
            _ => []
        };
        return contacts.FirstOrDefault(canApproach);
    }

    internal static string? PrisonReunionPassage(string visitKey, Func<string, bool> canApproach)
    {
        // NG-134: Use the original ascending stair while the party is looking for Squall.
        string[] contacts = visitKey switch
        {
            "795:430" => ["795:line:16"],
            "797:430" => ["797:gateway:0", "797:gateway:1"],
            "965:430" => ["965:line:9"],
            _ => []
        };
        return contacts.FirstOrDefault(canApproach);
    }

    internal static int? CastleRouteOrder(string eventId, bool sphinxDefeated)
    {
        // NG-083: Use the original side corridor and clock-tower exits.
        return (sphinxDefeated, eventId) switch
        {
            (false, "569:gateway:1" or "569:gateway:2" or "569:gateway:3" or "570:push:6") => -1,
            (true, "570:gateway:0" or "570:gateway:1" or "570:gateway:2" or "570:gateway:3" or "570:gateway:4" or "570:gateway:5" or "570:gateway:6" or "569:gateway:5" or "571:gateway:1" or "576:gateway:1" or "595:gateway:2" or "593:gateway:4" or "561:gateway:0" or "562:gateway:1" or "567:gateway:0" or "563:gateway:2" or "565:gateway:1" or "566:line:6" or "566:line:8" or "566:line-action:8" or "583:line:9" or "583:line-action:9") => -1,
            _ => null
        };
    }

    internal static string? CastleResurrectionPassage(string visit, string prisonProgram, Func<string, bool> available, bool canReviveOutside = false, bool needsMagic = false)
    {
        // NG-083: The matching native prison victory releases Resurrection.
        if (prisonProgram != CastleResurrectionPrisonProgram)
        {
            return null;
        }
        string[] routes = visit switch
        {
            "570:4050" when canReviveOutside => ["570:gateway:0", "570:gateway:1", "570:gateway:2", "570:gateway:3", "570:gateway:4"],
            "570:4050" when needsMagic => ["570:push:6"],
            "570:4050" => ["570:gateway:6", "570:gateway:0", "570:gateway:1", "570:gateway:2", "570:gateway:3", "570:gateway:4", "570:gateway:5"],
            "569:4050" when canReviveOutside => ["569:line:11", "569:line:12", "569:line-action:11", "569:line-action:12"],
            "569:4050" when needsMagic => ["569:gateway:3", "569:gateway:1", "569:gateway:2"],
            "569:4050" => ["569:gateway:0"],
            "582:4050" when canReviveOutside || needsMagic => ["582:gateway:1"],
            "582:4050" => ["582:gateway:0"],
            "557:4050" when canReviveOutside || needsMagic => ["557:gateway:0", "557:gateway:1"],
            "557:4050" => ["557:gateway:2"],
            "585:4050" when canReviveOutside || needsMagic => ["585:gateway:1"],
            "585:4050" => ["585:gateway:0"],
            "568:4050" when canReviveOutside || needsMagic => ["568:gateway:0"],
            "568:4050" => ["568:gateway:2"],
            "572:4050" when canReviveOutside || needsMagic => ["572:gateway:1"],
            "572:4050" => ["572:talk:8", "572:push:8"],
            "596:4050" => ["596:line:8", "596:line:7", "596:line-action:8", "596:line-action:7"],
            "598:4050" => ["598:gateway:0", "598:gateway:1"],
            _ => []
        };
        return routes.FirstOrDefault(available);
    }

    internal static int? CastleResurrectionTransitChoice(string key, string prisonProgram, string transitProgram)
    {
        // NG-083: The switch prompt can interrupt walking before the gallery gateway.
        if (prisonProgram != CastleResurrectionPrisonProgram)
        {
            return null;
        }
        return (key, transitProgram) switch
        {
            ("582:4050:8:67:452:4:1:3", "5DFE85F8580EA9151EFAAF7F93E7BBD708C6661981E19CBD8911ACB4F159CAA9") => 3,
            ("585:4050:7:47:265:3:1:3", "BBA4A4FAF63B028D62BF6FF143EB1A49D20FC5C729AD51606C676D4ED11F0477") => 3,
            _ => null
        };
    }

    internal static int? GalbadiaKeyRouteOrder(int keys, string eventId)
    {
        // NG-051: Use the original approaches gated by the card keys already awarded by the field scripts.
        return (keys, eventId) switch
        {
            (0, "682:gateway:1" or "696:gateway:1" or "695:gateway:3" or "694:gateway:3" or "698:gateway:0" or "707:talk:6") => -1,
            (0x10, "707:line:7" or "698:gateway:2" or "694:gateway:0" or "695:gateway:0" or "695:gateway:1" or "695:gateway:2" or "696:gateway:3" or "682:gateway:0" or "699:line:6" or "699:gateway:3" or "683:gateway:0" or "683:gateway:1" or "683:gateway:2" or "684:gateway:4" or "700:gateway:2" or "703:talk:9") => -1,
            (0x30, "703:line:10" or "700:gateway:1" or "684:gateway:0" or "684:gateway:1" or "684:gateway:2" or "683:gateway:3" or "699:gateway:1" or "682:gateway:1" or "696:gateway:1" or "695:gateway:3" or "694:gateway:1" or "693:line:6" or "693:gateway:0" or "709:gateway:1" or "711:line:6" or "680:gateway:1" or "681:gateway:1" or "690:gateway:2" or "686:gateway:1" or "685:gateway:1" or "697:gateway:2" or "706:talk:6") => -1,
            (0x70, "706:line:7" or "697:gateway:0" or "685:gateway:0" or "686:gateway:0" or "690:gateway:1" or "691:gateway:0" or "676:line:6" or "714:line:9") => -1,
            _ => null
        };
    }

    public static int? ProgressionDialogueSelection(string key)
    {
        // NG-028: Follow the native blackout, maintenance and escape choices.
        return key switch
        {
            // NG-074: Retry the original rescue after an unsuccessful catch.
            var rescue when rescue.StartsWith("878:", StringComparison.Ordinal) && rescue.EndsWith(":2:11:286:7:0:1", StringComparison.Ordinal) => 0,
            // NG-079: Take the palace transport and accept Laguna's original mission.
            "450:3600:9:166:2283:3:1:2" => 1,
            "539:3601:0:15:138:17:2:5" or "539:3602:0:15:138:17:2:5" or "539:3601:10:176:2770:30:2:3" or "539:3602:10:176:2770:30:2:3" or "539:3604:6:94:904:130:2:3" => 2,
            "539:3601:0:16:176:18:0:4" or "539:3602:0:16:176:18:0:4" => 0,
            // NG-080: Confirm readiness with the currently assigned pilot.
            "968:3800:1:16:130:3:2:3" or "968:3800:4:65:579:4:2:3" or "968:3800:5:82:760:5:2:3" => 2,
            // NG-083: Release Draw from the Sphinx seal and accept the final battle.
            "98:4050:6:25:204:9:1:8" => 4,
            "583:4050:9:70:547:8:1:2" or "583:4050:9:70:577:9:1:2" or "583:4050:9:70:607:10:1:2" or "583:4050:9:70:637:11:1:2" => 1,
            "583:4050:9:70:557:4:2:3" or "583:4050:9:70:587:5:2:3" or "583:4050:9:70:617:6:2:3" or "583:4050:9:70:647:7:2:3" => 2,
            "771:462:7:44:264:0:2:3" => 2,
            "771:462:7:44:331:5:1:2" or "771:462:7:44:497:5:1:2" => 1,
            "779:463:8:85:1114:22:2:3" => 3,
            "779:463:8:85:1165:24:1:2" or "779:463:8:85:1195:27:1:3" => 1,
            "782:466:11:116:1042:2:1:3" or "782:466:11:116:1070:3:1:3" => 1,
            "770:478:3:19:120:6:3:6" => 4,
            // NG-036: Accept the doctor's offer to speak with Cid now.
            "179:610:10:66:1085:17:2:3" => 3,
            // NG-049: Go to the second floor to evacuate the classroom.
            "173:874:6:55:289:3:0:1" or "173:876:6:55:289:3:0:1" or "173:878:6:55:289:3:0:1" => 0,
            // NG-050: Open the emergency exit and use the original assisted retry if needed.
            "144:892:9:70:1307:9:1:3" => 3,
            "144:892:9:70:1357:11:0:3" or "95:892:9:37:379:8:0:2" => 1,
            "675:892:0:13:147:26:2:3" or "675:893:0:13:147:26:2:3" => 3,
            // NG-053: Take the Garden bridge and confirm departure.
            "172:912:12:98:1227:4:2:4" => 4,
            "257:912:8:84:2941:67:2:3" => 2,
            // NG-056: Return to the first-floor hall.
            "249:1105:11:89:902:2:2:3" or "249:1545:11:89:902:2:2:3" => 2,
            // NG-057: Retry the original duel and accept the following battle.
            "948:1210:7:36:381:27:0:1" => 0,
            "950:1220:15:79:763:8:0:1" => 0,
            // NG-063: The recollection answers converge on the same reconnaissance scene.
            "547:1600:9:124:1334:11:1:3" => 1,
            // NG-066: Try operating the hidden console.
            "555:1730:0:4:51:1:2:3" => 2,
            "555:1740:0:4:67:2:1:2" => 1,
            // NG-067: Sit down in the lift and choose Go down on return.
            "529:1750:8:109:1852:1:1:2" => 1,
            "531:1750:3:62:1100:1:0:1" => 0,
            // NG-068: Accept both ordinary city exit prompts.
            "532:2000:9:160:1753:1:1:2" or "422:2000:8:190:2341:2:1:2" => 1,
            // NG-069: Ask the assistant to admit the party to the laboratory.
            "434:2145:7:38:233:4:2:3" => 2,
            // NG-070: Take the original lift down after the briefing.
            "530:2300:7:142:2526:1:1:2" => 1,
            // NG-036: Take the elevator to 2F for the approaching ship.
            "172:614:12:98:1227:4:2:4" => 3,
            // NG-039, NG-040: Take the elevator to 2F for Fishermans Horizon.
            "172:639:12:98:1227:4:2:4" or "249:639:11:89:902:2:2:3" or "172:640:12:98:1227:4:2:4" or "249:640:11:89:902:2:2:3" => 3,
            // NG-040: Take the town elevator down when the operator offers.
            "625:640:18:207:2293:19:2:3" or "625:640:18:207:2227:19:2:3" => 2,
            // NG-042: Accept the current performance and continue the original rehearsal.
            "633:692:6:33:848:31:2:3" or "633:692:3:20:190:32:2:3" or "633:692:8:42:1641:33:2:3" or "633:692:9:46:2101:34:2:3" => 2,
            // NG-043: Select 3F and confirm readiness when Nida asks.
            "172:743:12:98:1227:4:2:4" => 4,
            "257:743:8:84:3013:60:2:3" => 2,
            _ => null
        };
    }

    internal static int? ConcertInstrumentSlot(string key)
    {
        // NG-042: The original scripts store visible instrument values at bytes346–349.
        return key switch
        {
            "635:692:5:42:398:27:1:8" or "633:692:6:33:917:27:1:8" => 0,
            "633:692:6:33:870:28:1:8" or "633:692:3:20:269:28:1:8" => 1,
            "633:692:3:20:212:29:1:8" or "633:692:8:42:1726:29:1:8" => 2,
            "633:692:8:42:1663:30:1:8" or "633:692:9:46:2151:30:1:8" => 3,
            _ => null
        };
    }

    internal static int ConcertInstrumentSelection(IReadOnlyCollection<int> accepted)
    {
        int[] preferred = [1, 5, 6, 8, 2, 3, 4, 7];
        return preferred.First(instrument => !accepted.Contains(instrument));
    }

    public static int PhaseOrder(string region, int eventOrder = 0)
    {
        return region switch
        {
            "bg" => 0,
            "bc" => 10,
            "bd" => 20,
            "world" => eventOrder,
            _ => 100
        };
    }

    public static bool CanEnterField(int sourceField, int destinationField, int story, NativeExamTimerState? timer)
    {
        if (sourceField == 136 && destinationField == 129 && story < 20)
        {
            return false;
        }
        if (sourceField == 129 && destinationField == 131 && story < 30)
        {
            return timer is { TimerMemoryActivated: true, Alternatives.Length: > 0 } && timer.Alternatives.All(alternative => alternative.Remaining > 0);
        }
        return true;
    }
}
