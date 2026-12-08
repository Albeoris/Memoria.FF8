using System.Buffers.Binary;
using System.Security.Cryptography;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class GameWorld
{
    private BattleEnemyVariantAdmission? ReadEnemyVariantAdmission(int encounter)
    {
        GameState state = session.State;
        if (state.RandomEncounters?.Pending?.Formation != encounter || Events.PendingInteractiveBattle is not null ||
            BattleEnemyVariantResources.Read(assets.Resources) is not { } resources || resources.Rules.ExcludedFormations.Contains(encounter))
        {
            return null;
        }
        BattleEnemyVariantRandom random = state.EnemyVariantRandom ?? BattleEnemyVariantRandom.Seed(BinaryPrimitives.ReadUInt32LittleEndian(RandomNumberGenerator.GetBytes(4)));
        return new(resources.Rules, random, resources.PaletteSourceSha256);
    }

    private static BattleEnemyVariantRewards? ReadEnemyVariantRewards(BattleResult result, BattleEnemyVariantAdmission? admission, int model)
    {
        return result.EnemyVariants?.Selections.GetValueOrDefault(model) == true
            ? admission?.Rules.Rewards ?? throw new InvalidDataException("A selected enemy variant cannot award rewards without its admitted rules.")
            : null;
    }
}
