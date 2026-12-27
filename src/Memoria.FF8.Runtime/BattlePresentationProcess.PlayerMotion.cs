namespace Memoria.FF8.Runtime;

public sealed partial class BattlePresentationProcess
{
    /// <summary>The owner's bound body and weapon sequence bank, independent of temporary actor forms.</summary>
    public NativeBattleGraphicsResource ReadPartyMotionResource(BattlePartyActorModel owner)
    {
        return ReadOriginalPresentationModelResource(owner) ?? throw new InvalidDataException("A presented party member requires its original animation resource.");
    }
}
