namespace Memoria.Battle;

/// <summary>A repeated cast draws from its own supply before ordinary charges. Null denotes an unlimited supply.</summary>
public readonly record struct CombatCastSupply(int? Charges, int Repeats, int? Groups)
{
    public int Available => Charges is int count ? checked(count + Repeats) : int.MaxValue;
    public bool Repeating => Repeats > 0;

    public CombatCastSupply Spend(bool grouped)
    {
        if (Charges < 0 || Repeats < 0 || Groups < 0 || Available == 0 || grouped && Groups == 0)
        {
            throw new InvalidOperationException("The selected cast exceeds its supply.");
        }
        return new(Repeating ? Charges : Charges - 1, Repeating ? Repeats - 1 : 0, grouped ? Groups - 1 : Groups);
    }
}
