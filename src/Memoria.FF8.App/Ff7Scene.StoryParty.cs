using Memoria.FF7.Runtime;
using Memoria.FF8.GameUi;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using System.Globalization;

namespace Memoria.FF8;

internal sealed partial class Ff7Scene
{
    private long? storyPartyMenuRequest;
    private int[] storyPartyMembers = [];
    private int storyPartySlot;
    private Ff7StoryPartySelection storyPartySelection;

    private void RegisterStoryPartyMenu(MenuController menu)
    {
        RegisterStoryPartyPrompt(menu, () => storyPartyMembers, () => storyPartySlot, () => storyPartySelection, () => Session!.Progress);
    }

    internal static void RegisterStoryPartyPrompt(MenuController menu, Func<IReadOnlyList<int>> readDraft, Func<int> readSlot, Func<Ff7StoryPartySelection> readSelection, Func<Ff7Progress> readProgress)
    {
        menu.Register(new()
        {
            Id = "ff7-story-party",
            Title = "Reform",
            TitleText = controller =>
            {
                Ff7StoryPartySelection selection = readSelection();
                return selection.PartyCount == 1 ? controller.SystemText("ff7.reform.title", "Reform") : controller.FormatSystemText("ff7.hud.reform.party", "Party {0} of {1}", selection.PartyNumber, selection.PartyCount);
            },
            Help = "Choose party members.",
            HelpText = controller => readSelection().RequiredMembers == 3 ? controller.SystemText("ff7.reform.help", "Please make a party of three.") : controller.FormatSystemText("ff7.hud.reform.members", "Required party members: {0}", readSelection().RequiredMembers),
            Entries = ReadSlots,
            BuildContent = (controller, panel) =>
            {
                IReadOnlyList<int> draft = readDraft();
                int? selected = controller.SelectedIndex < draft.Count ? controller.SelectedIndex : null;
                panel.Children.Add(controller.BuildFf7Reform(draft.Select(id => Member(controller, id)).ToArray(), selected));
            }
        });
        menu.Register(new()
        {
            Id = "ff7-story-party-reserve",
            Title = "Choose party member",
            TitleText = controller => controller.SystemText("ff7.reform.choose", "Choose party member"),
            Help = "Select a member to swap with this slot.",
            HelpText = controller => controller.SystemText("ff7.reform.swap", "Select a member to swap with this slot."),
            Entries = controller =>
            {
                int current = readDraft()[readSlot()];
                List<MenuEntry> choices = [];
                foreach (MenuCharacter character in controller.Data.Characters)
                {
                    int id = NativeMenuCharacterId(character.Id);
                    if (id == current)
                    {
                        continue;
                    }
                    bool locked = IsLocked(id);
                    choices.Add(new(character.Id, character.Name, locked ? Locked(controller) : controller.CurrentScreen.Help, Action: new("ff7-story-party-member", character.Id), Enabled: !locked));
                }
                if (readSelection().RequiredMembers < 3 && current != 255)
                {
                    choices.Add(new("remove", controller.SystemText("ff7.reform.remove", "Leave this slot empty"), controller.CurrentScreen.Help, Action: new("ff7-story-party-member", "ff7-character/255")));
                }
                return choices;
            },
            BuildContent = (controller, panel) =>
            {
                int[] preview = readDraft().ToArray();
                int slot = readSlot();
                if (controller.SelectedEntry is { Enabled: true, Action: { } choice })
                {
                    SwapStoryPartyMember(preview, slot, NativeMenuCharacterId(choice.SubjectId));
                }
                panel.Children.Add(controller.BuildFf7Reform(preview.Select(id => Member(controller, id)).ToArray(), slot));
            }
        });

        IReadOnlyList<MenuEntry> ReadSlots(MenuController controller)
        {
            IReadOnlyList<int> draft = readDraft();
            List<MenuEntry> slots = [];
            for (int index = 0; index < draft.Count; index++)
            {
                int id = draft[index];
                bool locked = id != 255 && IsLocked(id);
                string name = Member(controller, id)?.Name ?? controller.SystemText("ff7.reform.empty", "Empty slot");
                slots.Add(new($"slot-{index}", name, locked ? Locked(controller) : controller.CurrentScreen.Help, Action: new("ff7-story-party-slot", index.ToString(CultureInfo.InvariantCulture)), Enabled: !locked));
            }
            bool complete = readSelection().Accepts(readProgress(), draft);
            string help = complete ? controller.SystemText("ff7.reform.confirm.help", "Continue with this party.") : controller.CurrentScreen.Help;
            slots.Add(new("confirm", controller.SystemText("ff7.reform.confirm", "Confirm party"), help, Action: new("ff7-story-party-confirm"), Enabled: complete));
            return slots;
        }

        bool IsLocked(int id) => (readProgress().LockedCharacters & (1 << id)) != 0;
        static MenuCharacter? Member(MenuController controller, int id) => controller.Data.Characters.FirstOrDefault(character => NativeMenuCharacterId(character.Id) == id);
        static string Locked(MenuController controller) => controller.SystemText("ff7.phs.locked", "Locked by the current story.");
    }

    private static void SwapStoryPartyMember(int[] members, int slot, int member)
    {
        int previousSlot = member == 255 ? -1 : Array.IndexOf(members, member);
        if (previousSlot >= 0)
        {
            members[previousSlot] = members[slot];
        }
        members[slot] = member;
    }

    private bool ApplyStoryPartyMenuAction(MenuAction action)
    {
        switch (action.Kind)
        {
            case "ff7-story-party-slot":
                storyPartySlot = int.Parse(action.SubjectId, CultureInfo.InvariantCulture);
                playerMenu!.Push("ff7-story-party-reserve");
                return true;
            case "ff7-story-party-member":
                SwapStoryPartyMember(storyPartyMembers, storyPartySlot, NativeMenuCharacterId(action.SubjectId));
                playerMenu!.BackCore(playSound: false);
                return true;
            case "ff7-story-party-confirm":
                if (storyPartyMenuRequest is long request && Session!.CompleteStoryPartyMenu(request, storyPartyMembers))
                {
                    storyPartyMenuRequest = null;
                    autoPlay?.ResetIdleDeadline();
                    ClosePlayerMenu();
                }
                return true;
            default:
                return false;
        }
    }

    private bool UpdateStoryPartyMenu(GameTime time, KeyboardState keys, GamePadState pad)
    {
        if (Session?.Host.Process.Menu is not { Mode: 7, Completed: false } request)
        {
            return false;
        }
        EnsurePlayerMenu();
        MenuController menu = playerMenu!;
        if (storyPartyMenuRequest != request.RequestId)
        {
            storyPartyMenuRequest = request.RequestId;
            storyPartySelection = Ff7StoryPartySelection.Read(request.Parameter);
            storyPartyMembers = Session.Progress.Party.ToArray();
        }
        if (!menu.IsOpen)
        {
            menu.Open("ff7-story-party");
            sharedInput.SuppressHeldUiInput();
            menuPointerPressed = pointerState.LeftButton == ButtonState.Pressed;
        }
        else
        {
            UpdateSharedMenuInput(menu, keys, pad, ref menuPointerPressed);
        }
        AdvancePlayerMenuClock(time.ElapsedGameTime);
        RefreshPlayerMenuPresentation();
        return true;
    }
}
