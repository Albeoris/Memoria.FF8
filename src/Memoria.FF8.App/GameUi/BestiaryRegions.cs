namespace Memoria.FF8.GameUi;

/// <summary>A part of the world and the enemies (by battle model number) met there. One enemy can belong to several regions.</summary>
/// <param name="Name">The English name; translations use <c>bestiary.region.&lt;id&gt;</c>.</param>
internal sealed record BestiaryRegion(string Id, string Name, int[] Models)
{
    /// <summary>The region shows as ??? until the loaded save reaches this disc or one of its enemies has been met. Zero means always shown.</summary>
    public int UnlockDisc { get; init; }
}

internal static class BestiaryRegions
{
    internal const string All = "all";
    internal const string Other = "other";

    // Bosses, story battles and helpers Devour cannot take, by battle model. Their files may still name an effect, so the
    // Bestiary leaves Devour out for them rather than show an effect no one can get or hold back their star.
    internal static readonly HashSet<int> NotDevourable = [0, 11, 12, 23, 30, 34, 38, 39, 40, 54, 61, 62, 63, 64, 65, 66, 67, 68, 69, 70, 73, 74, 75, 77, 80, 81, 82, 83, 84, 85, 86, 87, 88, 89, 90, 91, 92, 93, 94, 95, 96, 97, 98, 99, 100, 101, 102, 103, 104, 105, 106, 107, 109, 110, 111, 112, 114, 115, 116, 117, 118, 119, 120, 121, 122, 124, 125, 126, 127, 128, 129, 130, 131, 132, 133, 134, 135, 136, 137, 138, 139, 140, 141, 142, 143];

    // Bosses are listed where they are fought; enemies fought more than once have one battle model per fight.
    internal static readonly BestiaryRegion[] Regions =
    [
        new("balamb", "Balamb", [1, 2, 6, 7, 10, 15, 17, 18, 21, 25, 28, 36, 43, 51, 53, 60, 61, 66, 68, 69, 71, 72, 77, 80, 81, 95, 96, 99, 108, 119, 120]),
        new("centra", "Centra", [2, 4, 10, 18, 19, 20, 21, 22, 26, 27, 29, 35, 37, 42, 43, 56, 70, 78, 79, 83]),
        new("deep-sea-deposit", "Deep Sea Deposit", [10, 14, 24, 25, 36, 41, 43, 45, 47, 48, 49, 50, 51, 52, 53, 57, 59, 67, 90, 99, 131]),
        new("dollet", "Dollet", [4, 14, 21, 32, 46, 58, 71, 72, 73, 74, 91, 92]),
        new("esthar", "Esthar", [1, 6, 7, 9, 16, 17, 19, 20, 21, 22, 24, 26, 28, 31, 33, 37, 39, 40, 42, 43, 44, 46, 47, 48, 49, 50, 52, 54, 55, 57, 59, 71, 72, 78, 79, 82, 84, 89, 97, 98, 103, 104, 105, 106, 107, 111, 112, 113, 118, 128, 131, 136, 137, 138, 139, 140, 141]),
        new("fishermans-horizon", "Fisherman's Horizon", [7, 8, 71, 72, 102]),
        new("galbadia", "Galbadia", [1, 2, 3, 4, 5, 7, 8, 10, 18, 19, 20, 21, 23, 25, 27, 29, 32, 35, 36, 37, 42, 44, 45, 47, 53, 58, 62, 63, 64, 65, 71, 72, 76, 82, 85, 86, 87, 88, 93, 100, 101, 129, 134, 135, 142, 143]),
        new("timber", "Timber", [3, 4, 14, 16, 21, 32, 34, 45, 58, 71, 72, 75]),
        new("trabia", "Trabia", [9, 13, 16, 20, 21, 28, 33, 41, 42, 45]),
        new("winhill", "Winhill", [16, 21, 25, 39, 40, 53, 54]),
        new("ultimecia-castle", "Ultimecia Castle", [2, 3, 4, 5, 6, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 23, 24, 25, 27, 28, 29, 30, 31, 32, 33, 35, 36, 37, 38, 39, 40, 41, 43, 44, 45, 46, 47, 48, 49, 50, 51, 52, 53, 54, 55, 56, 57, 58, 59, 94, 95, 96, 99, 109, 110, 114, 115, 116, 117, 121, 122, 124, 125, 126, 127, 130, 131, 132, 133]) { UnlockDisc = 4 },
    ];
}
