using Memoria.FF7.Events;

namespace Memoria.FF7.Runtime;

public sealed partial class Ff7Session
{
    private bool worldPartyMenuPending;

    public void CompleteWorldPlayerMenu()
    {
        World?.SynchronizeMenuParty(Progress.Party);
        worldPartyMenuPending = false;
    }

    public bool CanUsePlayerMenu => Battle is null && !HasPendingTick && !tickTailInProgress && (World is { } world
        ? world.CanOpenPlayerMenu()
        : Host.PendingStoryPlayerMenu is not null || CanOpenFieldPlayerMenu(Host.Process));

    public static bool CanOpenFieldPlayerMenu(Ff7FieldProcess process) => !process.MenuDisabled && !process.PlayerLocked && process.GlobalCommand == Ff7GlobalCommand.None && process.Transition is null && process.Movie is not { Playing: true } && process.Dialogues.All(dialogue => dialogue.Completed);

    public static bool CanOpenWorldPlayerMenu(Ff7WorldProcess process)
    {
        if (!Ff7WorldRuntime.AllowsPlayerMenu(process.MainState, process.FadeRate, process.FadeDisplayedAlpha, process.MovementEnabled, process.ControlledModel, process.Dialogue))
        {
            return false;
        }
        foreach (Ff7WorldEntity entity in process.Entities)
        {
            if (entity.Model == process.ControlledModel && (entity.Terrain & 31) != 14)
            {
                return true;
            }
        }
        return false;
    }

    public bool CanUseMenuPhs
    {
        get
        {
            byte visible = World?.ReadPersistentByte(29) ?? Machine.Variables.ReadByte(FieldBank.Persistent0Byte, 29);
            byte disabled = World?.ReadPersistentByte(31) ?? Machine.Variables.ReadByte(FieldBank.Persistent0Byte, 31);
            return CanUsePlayerMenu && (visible & 1) != 0 && (disabled & 1) == 0;
        }
    }

    public bool TryChangeMenuOrder(int characterId, int otherCharacterId)
    {
        if (!CanUsePlayerMenu || characterId == 255 || otherCharacterId == 255)
        {
            return false;
        }

        int first = Array.IndexOf(Progress.Party, characterId);
        int second = Array.IndexOf(Progress.Party, otherCharacterId);
        if (first < 0 || second < 0)
        {
            return false;
        }
        if (first != second)
        {
            int[] members = (int[])Progress.Party.Clone();
            (members[first], members[second]) = (members[second], members[first]);
            PublishFieldParty(Progress with { Party = members });
            return true;
        }
        if (GuestFieldVitals is IFf7GuestFieldRows rows && rows.TryToggleRow(characterId))
        {
            return true;
        }
        Ff7CharacterState[] characters = (Ff7CharacterState[])Progress.Characters.Clone();
        int recordId = Ff7NativeCharacterIdentity.RecordId(characterId);
        int index = Array.FindIndex(characters, character => character.Id == recordId);
        byte[] record = (byte[])characters[index].NativeRecord.Clone();
        record[32] ^= 1;
        characters[index] = characters[index] with { NativeRecord = record };
        Progress = Progress with { Characters = characters };
        return true;
    }

    public bool TryReplaceMenuPartyMember(int activeId, int reserveId)
    {
        if (!CanUseMenuPhs || (uint)activeId > 8 || (uint)reserveId > 8)
        {
            return false;
        }
        int index = Array.IndexOf(Progress.Party, activeId);
        int reserveMask = 1 << reserveId;
        if (index < 0 || Ff7NativeCharacterIdentity.IsPartyMember(Progress.Party, reserveId) || (Progress.AvailableCharacters & reserveMask) == 0 || (Progress.LockedCharacters & (1 << activeId | reserveMask)) != 0)
        {
            return false;
        }

        int[] members = (int[])Progress.Party.Clone();
        members[index] = reserveId;
        PublishFieldParty(Progress with { Party = members });
        return true;
    }
}
