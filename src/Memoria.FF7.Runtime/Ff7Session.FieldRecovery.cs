using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF7.Runtime;

public sealed partial class Ff7Session
{
    private IReadOnlyList<KernelSection> FieldRecoveryKernel => battleKernel ??= KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel).Path));

    public (int Hp, int MaximumHp)? ReadFieldRecoveryHitPoints(int identity) => Ff7NativeFieldRecovery.ReadHitPoints(Progress, identity, GuestFieldVitals);

    public bool SupportsFieldItem(int itemId) => Ff7NativeFieldRecovery.SupportsItem(itemId, FieldRecoveryKernel);

    public IReadOnlyList<Ff7BattleSpell> ReadFieldMagic(int casterId)
    {
        return Ff7NativeFieldRecovery.Resident(Progress, casterId, GuestFieldVitals?.StoryCharacters) is { } caster
            ? Ff7NativeFieldRecovery.ReadMagic(caster, FieldRecoveryKernel)
            : [];
    }

    public IReadOnlyList<Ff7FieldMagicOption> ReadFieldMagicOptions(int casterId)
    {
        IFf7GuestFieldVitals? guests = GuestFieldVitals;
        return Ff7NativeFieldRecovery.ReadMagicOptions(Progress, casterId, FieldRecoveryKernel, guests?.StoryCharacters, CanUsePlayerMenu, guests as IFf7GuestFieldRecovery);
    }

    public bool CanUseFieldItem(int itemId, int targetId)
    {
        IFf7GuestFieldVitals? guests = GuestFieldVitals;
        return CanUsePlayerMenu && Ff7NativeFieldRecovery.CanUseItem(Progress, itemId, targetId, FieldRecoveryKernel, guests?.StoryCharacters, guests as IFf7GuestFieldRecovery);
    }

    public bool CanCastFieldMagic(int casterId, Ff7BattleSpell spell, int targetId)
    {
        return CanCastFieldMagic(casterId, spell.AttackId, targetId);
    }

    public bool CanCastFieldMagic(int casterId, int spellId, int targetId)
    {
        IFf7GuestFieldVitals? guests = GuestFieldVitals;
        return CanUsePlayerMenu && Ff7NativeFieldRecovery.CanCastMagic(Progress, casterId, spellId, targetId, FieldRecoveryKernel, guests?.StoryCharacters, guests as IFf7GuestFieldRecovery);
    }

    public bool TryUseFieldItem(int itemId, int targetId)
    {
        IFf7GuestFieldVitals? guests = GuestFieldVitals;
        if (!CanUsePlayerMenu || !Ff7NativeFieldRecovery.TryUseItem(Progress, itemId, targetId, FieldRecoveryKernel, guests?.StoryCharacters, out Ff7Progress result, guests as IFf7GuestFieldRecovery))
        {
            return false;
        }

        Progress = result;
        Host.SubmitNativeSound(new(5, 263));
        return true;
    }

    public bool TryCastFieldMagic(int casterId, int spellId, int targetId)
    {
        IFf7GuestFieldVitals? guests = GuestFieldVitals;
        if (!CanUsePlayerMenu || !Ff7NativeFieldRecovery.TryCastMagic(Progress, casterId, spellId, targetId, FieldRecoveryKernel, executable.NativeMateriaStatModifiers, guests?.StoryCharacters, out Ff7Progress result, guests as IFf7GuestFieldRecovery))
        {
            return false;
        }

        Progress = result;
        Host.SubmitNativeSound(new(5, 263));
        return true;
    }
}
