using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed record CrossoverAngelWingRules(AngelWingPolicy? Tactics, AngelWingWeaponPolicy? Weapons)
{
    public void Validate()
    {
        if (Tactics is not null && Weapons is not null)
        {
            throw new InvalidDataException("A mixed battle can use only one Angel Wing policy.");
        }
        Tactics?.Validate();
        Weapons?.Validate();
    }
}
