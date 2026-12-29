using Memoria.FF9.Runtime.Tests;

if (args is ["--native-saves"])
{
    NativeSaveTests.Run(Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR"));
    return;
}

if (args is ["--battle-gifts"] or ["--battle-gifts", _])
{
    string directory = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR") ?? throw new InvalidOperationException("Select FFIX resources for the gift encounters.");
    using Memoria.FF9.Resources.Ff9Resources resources = new(directory, args.ElementAtOrDefault(1) ?? "US");
    BattleGiftTests.Run(resources);
    Console.WriteLine($"FFIX {resources.Language} friendly dialogue, item selection and save continuations passed.");
    return;
}

if (args is ["--battle-guests"])
{
    BattleGuestTests.Run(Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR"));
    return;
}

if (args is ["--battle-effects"])
{
    string directory = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR") ?? throw new InvalidOperationException("Select FFIX resources for battle effects.");
    BattleTests.Run(directory);
    BattleRuntimeTests.Run(directory);
    Console.WriteLine("FFIX battle effect and action timeline checks passed.");
    return;
}

if (args is ["--minigames"])
{
    string directory = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR") ?? throw new InvalidOperationException("Select FFIX resources for mini-games.");
    MinigameTests.Run(directory);
    Console.WriteLine("FFIX event adjustments, sword fight, Hippaul, jump rope, treasure hunt, frog counter and Tetra Master passed.");
    return;
}

if (args is ["--menus"])
{
    string directory = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR") ?? throw new InvalidOperationException("Select FFIX resources for the menu checks.");
    using Memoria.FF9.Resources.Ff9Resources resources = new(directory);
    SessionTests.TestNamePrompts(resources);
    SessionTests.TestPartySelection(resources);
    SessionTests.TestHereIcon(resources);
    SessionTests.TestScriptMenus(resources);
    ShopTests.Run(directory);
    PartyTests.Run(directory);
    Console.WriteLine("FFIX naming, save prompts, shop and party menus passed.");
    return;
}

if (args is ["--party"])
{
    PartyTests.Run(Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR"));
    Console.WriteLine("FFIX party checks passed.");
    return;
}

string? root = args switch
{
    [] => Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR"),
    ["--synthetic"] => null,
    _ => throw new ArgumentException("Expected no arguments, --synthetic, --native-saves, --menus, --party, --minigames, --battle-gifts, --battle-effects or --battle-guests.")
};
if (string.IsNullOrWhiteSpace(root))
{
    root = null;
}

UnityTests.Run(root);
EventTests.Run(root);
FieldTests.Run(root);
WorldTests.Run(root);
ModelTests.Run(root);
PartyTests.Run(root);
MinigameTests.Run(root);
ShopTests.Run(root);
NativeSaveTests.Run(root);
BattleTests.Run(root);
BattleGuestTests.Run(root);
BattleRuntimeTests.Run(root);
MovementTests.Run(root);
SessionTests.Run(root);
EndingTests.Run(root);
Console.WriteLine(root == null ? "FFIX synthetic checks passed. Installed-resource checks skipped." : "FFIX synthetic and installed-resource checks passed.");
