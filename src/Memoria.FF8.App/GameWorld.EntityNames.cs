using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8;

internal sealed partial class GameWorld
{
    public PendingEntityName? PendingEntityName => session.State.PendingEntityNames?.FirstOrDefault();

    internal string ReadNameDefault(int subject) => assets.ReadNameDefault(subject);

    private CharacterNamePresentation? VisitorNamePresentation(int subject)
    {
        if (visitingWorlds is not { } worlds || worlds.Read() is not { ActiveGame: SessionGame.Ff8 } state)
        {
            return null;
        }
        CharacterAppearanceMapping? mapping = state.Mappings.FirstOrDefault(entry => entry.StoryGame == SessionGame.Ff8 && GameNames.CharacterSubject(entry.StoryCharacter) == subject);
        if (mapping == null)
        {
            return null;
        }
        int story = mapping.StoryCharacter;
        string standard = (crossoverAppearance as CrossoverAppearance)?.GuestName(story) ?? ReadFieldVisitor(state, mapping).Profile.Name;
        string current = state.CharacterNameOverride(SessionGame.Ff8, story) ?? standard;
        return new(current, standard, name => worlds.Commit(CrossoverSaveAdapter.WithPresentationName(state, SessionGame.Ff8, story, name, standard)));
    }

    internal void OpenEntityNamePrompt(MenuController menus, LiveMenuCatalog? catalog, Action accepted)
    {
        PendingEntityName pending = PendingEntityName ?? throw new InvalidOperationException("There is no required entity name request.");
        string initial = pending.DefaultName;
        NamePromptOptions options;
        if (pending.GuardianKey is not null && GameNames.TryGuardianForceId(pending.Subject, out int id))
        {
            NativeCharacterVitals vitals = session.State.CharacterVitals!;
            string defaultName = LiveMenuData.GuardianForceName(session.State, id, null, catalog);
            initial = defaultName;
            options = new(DefaultName: defaultName, Portrait: new UiImageSource(UiImageKind.GuardianForcePortrait, vitals.GuardianPortraitId(id)));
        }
        else
        {
            options = new(DefaultName: ReadNameDefault(pending.Subject));
        }
        menus.OpenNamePrompt(pending.Subject, pending.Draft ?? initial, text =>
        {
            CompleteEntityName(text);
            accepted();
        }, options);
    }

    public void CompleteEntityName(string text)
    {
        PendingEntityName pending = PendingEntityName ?? throw new InvalidOperationException("There is no required entity name request.");
        if (pending.GuardianKey is not null)
        {
            session.NameAdditionalGuardian(pending, text);
            return;
        }
        Rename(pending.Subject, text);
        session.CompleteEntityName(pending);
    }

    private int AcquiredGuardianForceMask()
    {
        int mask = 0;
        if (session.State.CharacterVitals is { } vitals)
        {
            for (int id = 0; id < 16; id++)
            {
                if ((vitals.GuardianForces[id].Flags & 1) != 0)
                {
                    mask |= 1 << id;
                }
            }
        }
        return mask;
    }

    internal void QueueItemGuardianForceNames(int itemId, int acquiredBefore)
    {
        int acquired = AcquiredGuardianForceMask() & ~acquiredBefore;
        if (acquired == 0)
        {
            return;
        }
        List<PendingEntityName> names = [];
        for (int id = 0; id < 16; id++)
        {
            if ((acquired & (1 << id)) != 0)
            {
                int subject = GameNames.GuardianForceSubject(id);
                string name = ReadNameDefault(subject);
                // Solomon Ring4FA5B9 uses selector14 without80, so menu15 initializes the default.
                Events.Scene.Names[subject] = name;
                names.Add(new PendingEntityName(subject, name, $"item:{itemId}"));
            }
        }
        PublishEventProcess();
        session.EnqueueEntityNames(names);
    }

    private PlayerActionResult ApplyItemNaming(PlayerAction action, NativeFieldItem item)
    {
        if (action.Quantity is null || action.Text is not null || action.Frames != 1 || action.Horizontal != 0 || action.Vertical != 0 || action.CameraHorizontal != 0)
        {
            throw new ArgumentException("Item naming requires the original item and selected target only.", nameof(action));
        }
        bool world = session.State.Scene == SceneKind.WorldMap;
        bool activeMenu = Events.PartyMenu is { Kind: NativeFieldMenuKind.Normal, Phase: NativePartyMenuPhase.Active };
        if (battle is not null || session.HasActiveBattle || Events.HasPendingBattle || Events.CurrentDialogue is not null || Events.PendingTripleTriad is not null || !world && (!activeMenu && !Events.CanAcceptMovementInput || Events.PartyMenu is not null && !activeMenu || !Events.Scene.MenuEnabled) || world && worldScene!.CurrentDialogue is not null)
        {
            return new PlayerActionResult(false, Events.NextTrigger, 0, "The current interaction suspends naming item use.");
        }
        NativeCharacterVitals vitals = session.State.CharacterVitals ?? throw new NotSupportedException("Naming items require canonical saved characters and Guardian Forces.");
        NativeEconomy economy = session.State.Economy ?? throw new NotSupportedException("Naming items require canonical saved inventory.");
        (NativeEconomy consumed, int subject) = item.BeginNaming(vitals, economy, action.Value, action.Quantity.Value);
        string current = Events.Scene.Names.GetValueOrDefault(subject) ?? (subject == GameNames.BokoSubject ? NativePocketStationText.ChocoboName(session.State.PocketStation) ?? throw new NotSupportedException("Chocobo Tag requires its original saved Chocobo name buffer.") : ReadNameDefault(subject));
        PendingEntityName pending = new(subject, current, $"item:{action.Value}");
        session.BeginItemEntityName(consumed, pending);
        PublishEventProcess();
        return new PlayerActionResult(true, new PlayerTrigger(PlayerTriggerKind.Dialogue, session.State.FieldId, Events.Frame, null, pending.DefaultName), 0);
    }
}
