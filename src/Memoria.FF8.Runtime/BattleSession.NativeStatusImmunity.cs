using System.Collections.Generic;

namespace Memoria.FF8.Runtime;

internal static class NativeBattleStatusImmunity
{
    internal static bool HasName(byte index) => index < 7 || index is >= 8 and <= 27 or 32;

    internal static byte? Select(IReadOnlyList<byte> resistance, ushort saved, uint battle, byte chance)
    {
        if (chance == byte.MaxValue || (saved & 0x7Fu) == 0 && (battle & 0x010FFFFFu) == 0)
        {
            return null;
        }
        if (resistance.Count != 40)
        {
            throw new InvalidDataException("Status immunity feedback requires the recipient's native resistance bytes.");
        }

        for (byte bit = 0; bit < 7; bit++)
        {
            if ((saved & (1u << bit)) != 0 && resistance[bit] >= 200)
            {
                return bit;
            }
        }
        for (byte bit = 0; bit < 32; bit++)
        {
            byte index = (byte)(bit + 8);
            if ((battle & (1u << bit)) != 0 && HasName(index) && resistance[index] >= 200)
            {
                return index;
            }
        }
        return null;
    }

    internal static int? MiscNameIndex(byte resistanceIndex) => resistanceIndex switch
    {
        0 => 125,
        >= 1 and <= 6 => 57 + resistanceIndex,
        >= 8 and <= 22 => 65 + resistanceIndex,
        23 => null,
        24 => 124,
        >= 25 and <= 27 => 65 + resistanceIndex,
        32 => 97,
        _ => throw new InvalidDataException("The selected immunity has no native display name.")
    };
}

public sealed partial class BattleSession
{
    private static (ExpandedHostedInvocation Cast, int FirstContact) FindHostedContactCast(ExpandedHostedInvocation invocation, int ordinal)
    {
        if (ordinal < invocation.Contacts.Length)
        {
            return (invocation, 0);
        }

        int firstContact = invocation.Contacts.Length;
        foreach (ExpandedHostedInvocation cast in invocation.AdditionalCasts)
        {
            if (ordinal < firstContact + cast.Contacts.Length)
            {
                return (cast, firstContact);
            }
            firstContact += cast.Contacts.Length;
        }
        throw new InvalidDataException("A hosted contact ordinal does not belong to an admitted action sequence.");
    }

    private void PublishNativeStatusImmunity(string actorId, string targetId, byte status)
    {
        string separator = NativeBattleGlobalText(11);
        if (separator.Length == 0)
        {
            throw new InvalidDataException("Status immunity feedback requires the selected kernel's text separator.");
        }

        int? name = NativeBattleStatusImmunity.MiscNameIndex(status);
        string label = name is int misc
            ? NativeBattleGlobalText(misc)
            : definition.NativeActions.Single(action => action.KernelSection == 1 && action.KernelIndex == 44).Name
                ?? throw new InvalidDataException("Status immunity feedback requires the selected kernel's magic 44 name.");
        byte speed = definition.NativeMessageSpeed ?? throw new NotSupportedException("Status immunity feedback requires its saved message speed BYTE.");
        byte duration = unchecked((byte)(8 * (speed + 1)));
        if (duration != 0)
        {
            events.Add(new BattleEvent(Frame, "StatusImmunityFeedback", actorId, targetId, duration, NativeBattleGlobalText(122) + separator[0] + label) { NativeMessageMode = 3 });
        }
    }
}
