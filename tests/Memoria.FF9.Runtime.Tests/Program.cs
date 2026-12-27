using Memoria.FF9.Runtime.Tests;

if (args is ["--battle-guests"])
{
    BattleGuestTests.Run(Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR"));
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
    _ => throw new ArgumentException("Expected no arguments, --synthetic, --party or --battle-guests.")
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
QuadMistTests.Run(root);
ShopTests.Run(root);
BattleTests.Run(root);
BattleGuestTests.Run(root);
BattleRuntimeTests.Run(root);
MovementTests.Run(root);
SessionTests.Run(root);
EndingTests.Run(root);
Console.WriteLine(root == null ? "FFIX synthetic checks passed. Installed-resource checks skipped." : "FFIX synthetic and installed-resource checks passed.");
