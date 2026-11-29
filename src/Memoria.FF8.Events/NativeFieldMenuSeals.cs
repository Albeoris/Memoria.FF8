using Memoria.FF8.Runtime;

namespace Memoria.FF8.Events;

public static class NativeFieldMenuSeals
{
    public const string BlockedMessage = "This menu command is sealed.";

    public static bool Blocks(PlayerActionKind action, NativeInputConfiguration? input)
    {
        NativeCommandSeal seal = action switch
        {
            PlayerActionKind.UseFieldItem or PlayerActionKind.ReadMagazinePage => NativeCommandSeal.Item,
            PlayerActionKind.UseFieldMagic => NativeCommandSeal.Magic,
            PlayerActionKind.RefineItems or PlayerActionKind.OpenCallShop or PlayerActionKind.OpenJunkShop => NativeCommandSeal.GuardianForce,
            _ => NativeCommandSeal.None
        };
        return ((input?.CommandSeals ?? NativeCommandSeal.None) & seal) != 0;
    }
}
