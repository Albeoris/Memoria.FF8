using Albeoris.Games.FF8.FlArchives.Abstractions;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

public sealed partial class GameAssets
{
    private BattlePlayerStatReader? fieldItemStats;

    public BattleNativePlayerStatRules ReadFieldItemStatRules(NativeCharacterVitals vitals, int row)
    {
        if (NativeRuntimeProfile is not { IsVerified: true })
        {
            throw UnsupportedRuntime("Field stat items require the authenticated original stat projection contract.");
        }
        if (fieldItemStats is null)
        {
            using IFlArchive main = OpenArchive("main");
            fieldItemStats = new BattlePlayerStatReader(Read(main, "kernel.bin"));
        }
        //4F7DB7..4F7E0C clears junctions and equips B88B18's native identity-specific initial weapon.
        NativeCharacterVitals temporary = vitals.DeepCopy();
        NativeCharacterVital character = temporary.Records[row];
        byte weapon = NativeCharacterStatPolicy.InitialWeaponId(character.CharacterId);
        temporary.Records[row] = character with { Status = 0, Weapon = weapon, Junction = character.Junction.Reset() };
        if (character.CharacterId >= 8)
        {
            temporary.DreamWeapons[character.CharacterId - 8] = weapon;
        }
        return fieldItemStats.ReadRules(temporary, row);
    }
}
