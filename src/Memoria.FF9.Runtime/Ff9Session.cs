using System.Numerics;
using System.Text.Json;
using Memoria.AutoPlay;
using Memoria.FF9.Events;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

public sealed partial class Ff9Session : IEventHost
{
    public const int FieldTicksPerSecond = 30;
    public const int BattleTicksPerSecond = 15;
    internal const int FieldTicksPerBattleTick = FieldTicksPerSecond / BattleTicksPerSecond;
    public const int NameLimit = 8;
    public const int GuestNameLimit = 20;
    private const int OpeningField = 70;
    private static readonly JsonSerializerOptions SaveOptions = new() { IncludeFields = true, IgnoreReadOnlyProperties = true };

    private readonly Ff9Resources resources;
    private readonly bool retainEffectGraphics;
    private int? nextMap;
    private FieldInput input;
    private bool failed;

    private Ff9Session(Ff9Resources resources, GameProgress progress, FieldState state, byte[] globals, bool retainEffectGraphics)
    {
        this.resources = resources;
        this.retainEffectGraphics = retainEffectGraphics;
        Progress = progress;
        Sound += cue => progress.Music = progress.Music.Apply(cue);
        State = state;
        Field = LoadScene(state.Map, globals);
        RestoreWalkmesh();
        Machine = new EventMachine(ReadProgram(Field), this, globals);
    }

    public GameProgress Progress { get; }
    public PartyCatalog Catalog => resources.Party;
    public IBattleGuestProvider? BattleGuests
    {
        get => Progress.Party.Guests;
        set
        {
            Progress.Party.Guests = value;
            if (State.Naming is int slot && !State.NamingGuest && value?.Name(slot) is string guest)
            {
                // Older prompts were initialized from the story character before a visitor was attached.
                PartyMember member = Progress.Party.Members[slot];
                if (State.NameDraft == null || State.NameDraft == resources.Catalog.CharacterNames[State.NamingCharacter ?? member.MenuType])
                {
                    State.NameDraft = guest;
                }
                State.NamingGuest = true;
            }
            State.Menu?.RefreshMember(Progress);
        }
    }
    public string CharacterName(PartyMember member) => BattleGuests?.Name(member.Slot) ?? Progress.CharacterName(resources, member);
    public string SpellName(int ability) => FieldMessages.PlainText(resources.AbilityNames[ability]);
    public BattleUnit CreateVisitor(PartyMember member) => new(member.Slot, 0, member, Catalog, false, false);

    public BattleMemberReward Award(PartyMember member, int experience, int abilityPoints)
    {
        if ((uint)member.Slot >= Progress.Party.Members.Length || Progress.Party.Members[member.Slot] != member || Battle != null)
        {
            throw new InvalidOperationException("External rewards require a member of the suspended field party.");
        }
        return BattleRewards.Award(member, Catalog, Machine.Globals, experience, abilityPoints);
    }

    public IEnumerable<BattleChoice> LearnedSpells(PartyMember member, bool trance = false, PartyMember? swordSource = null)
    {
        return Ff9Battle.LearnedSpells(Catalog, member, trance, HighSpellCost, index => swordSource?.Abilities.Contains(resources.SwordSpell(index)) == true);
    }

    private const int StealCommand = 2;
    public string StealName => FieldMessages.PlainText(resources.CommandNames[StealCommand]);
    public bool CanSteal(PartyMember member, bool trance) => Ff9Battle.ActiveCommands(Catalog, member, trance).Contains(StealCommand);

    public FieldResources Field { get; private set; }
    public string MapName => State.MapNameMessage is int message
        ? Field.Messages.TryGetValue(message, out string? text) ? FieldMessages.PlainText(text) : string.Empty
        : resources.LocationNames.GetValueOrDefault(Field.Id, string.Empty);
    public FieldWalkmesh? Walkmesh { get; private set; }
    public EventMachine Machine { get; private set; }
    public FieldState State { get; private set; }
    public Ff9Battle? Battle { get; private set; }
    public bool GameOver => Progress.BattleResult == 6 || State.ScriptGameOver;
    public event Action<FieldSound>? Sound;
    public event Action? SaveRequested;
    public event Action<int, int, int>? Executing;

    public Vector2 CameraCenter()
    {
        return CurrentView().Center;
    }

    public bool CanSkipMovie => State.Movie is { Playing: true, Ended: false } ||
        State.Map == OpeningField && !State.UserControl && State.Movie is not { Playing: true };

    public void SkipMovie()
    {
        if (State.Movie is { Playing: true } movie)
        {
            movie.Ticks = movie.TotalTicks;
        }
        else if (CanSkipMovie)
        {
            // The opening script prepares and starts playback on separate ticks.
            // Retain a press before the first image, even across a quick save.
            State.OpeningSkipRequested = true;
        }
    }

    public static Ff9Session NewGame(Ff9Resources resources, bool retainEffectGraphics = true)
    {
        GameProgress progress = new();
        PartyState.Initialize(resources.Party, progress);
        Ff9Session game = new(resources, progress, new FieldState { Map = OpeningField }, new byte[2048], retainEffectGraphics);
        game.Machine.BindParty(progress.Party.Slots);
        return game;
    }

    public bool HighSpellCost => Machine.Globals[18] != 0;

    public void Tick(FieldInput controls = default)
    {
        if (Finished)
        {
            return;
        }
        if (failed)
        {
            throw new InvalidOperationException("The last event tick did not complete. Restore a checkpoint before continuing.");
        }

        failed = true;
        if (State.Ending is { } ending)
        {
            AdvanceEnding(ending);
            Progress.Ticks++;
            failed = false;
            return;
        }
        int buttons = FieldButtons(controls.Buttons) & ~State.InputMasks[0];
        input = State.MovementMasked ? new FieldInput(buttons) : controls with { Buttons = buttons };
        if (Battle != null)
        {
            Battle.Tick(controls);
            Progress.Ticks++;
            Progress.BattleTicks++;
            if (Battle.Finished)
            {
                FinishBattleMusic();
                Progress.BattleResult = Battle.Result;
                nextMap = Battle.NextMap;
                Battle = null;
                if (GameOver)
                {
                    nextMap = null;
                    failed = false;
                    return;
                }
                if (nextMap == null)
                {
                    Progress.World?.ResetEncounter();
                    State.Encounters.Reset();
                    // Battle restores the event context into a newly loaded field scene.
                    // The return script can pan the default camera on its very first tick.
                    if (Field.Background is { } scene)
                    {
                        State.ResetBackground(scene);
                    }
                    State.ReturningFromBattle = Machine.Request(0, 10, 0);
                }
                else
                {
                    ChangeField(nextMap.Value);
                }
            }
            failed = false;
            return;
        }
        Progress.TickTimer();
        if (State.MenuOpen || CanOpenMenu())
        {
            // Field input masks gate event commands. A modal menu owns the controller until it closes.
            int pressed = controls.Buttons & ~State.LastButtons;
            MenuInput action = new(pressed | (controls.MenuDirections & 0xf0));
            bool save = false;
            if (State.QuadMist is { } cards)
            {
                // Older saves can still have the field track active during a match.
                if (Progress.Music.Current is not { Id: QuadMistSong })
                {
                    StartQuadMistAudio();
                }
                if (!cards.Handle(pressed, Progress, resources.CardRules, Sound))
                {
                    State.QuadMist = null;
                    StopQuadMistAudio();
                }
            }
            else if (State.Selection is { } selection)
            {
                if (!selection.Handle(action, Progress.Party, Sound))
                {
                    State.Selection = null;
                }
            }
            else if (State.SavePrompt)
            {
                save = action.Confirm && !action.Cancel;
                State.SavePrompt = !save && !action.Cancel;
            }
            else if (State.Shop is { } menu)
            {
                if (!menu.Handle(action, resources.Party, Progress, Sound))
                {
                    State.Shop = null;
                }
            }
            else if (State.Naming.HasValue)
            {
                if (action.Confirm)
                {
                    AcceptName(string.IsNullOrWhiteSpace(State.NameDraft) ? null : State.NameDraft);
                }
            }
            else if (State.Menu == null)
            {
                State.Menu = OpenPartyMenu();
            }
            else if (!State.Menu.Handle(action, resources, this, Sound))
            {
                State.Menu = null;
            }
            Progress.Ticks++;
            State.LastButtons = FieldButtons(controls.Buttons);
            failed = false;
            if (save)
            {
                SaveRequested?.Invoke();
            }
            return;
        }
        bool due = World == null || AdvanceWorldClock();
        if (State.Movie is { Playing: true, Ended: false } movie)
        {
            if (World == null)
            {
                due = movie.AdvanceFieldClock();
            }
            else
            {
                movie.Ticks++;
            }
        }
        if (!due)
        {
            Progress.Ticks++;
            failed = false;
            return;
        }
        Vector2 previousCamera = CurrentView().Center;
        bool blockedByDialog = DialogBlocksInput;
        // A script polls its interaction icon on each active tick. Code zero is a question mark.
        State.Bubble = null;
        float distance = 0;
        UpdateDialogs();
        if (World != null)
        {
            distance = UpdateWorld(World, State.UserControl && !blockedByDialog && !State.ReturningFromBattle);
        }
        else if (State.WalkingToExit)
        {
            State.WalkingToExit = Walk(Actor(Machine.ControlId), Progress.ExitX, Progress.ExitZ) == EventResult.Retry;
        }
        else if (State.UserControl && !blockedByDialog)
        {
            distance = UpdatePlayer();
        }
        foreach (FieldActor actor in State.Actors.Values)
        {
            AdvanceActorAnimation(actor);
            AdvanceTurn(actor);
        }
        if (World == null)
        {
            AdvanceGaze();
        }
        ApplyEncounterBooster();
        Machine.Tick();
        UpdateChocoboHuntHud();
        if (World == null && State.Actors.ContainsKey(Machine.ControlId))
        {
            UpdateHereIcon();
        }
        if (State.Vibration != null && Field.Vibration != null)
        {
            State.Vibration.Advance(Field.Vibration);
        }
        navigation?.AdvanceFloors();
        if (World != null)
        {
            Progress.World!.AdvanceTitle(State.Frame, Machine.Globals);
            UpdateWorldRiders(World);
        }
        if (distance > 0 && nextMap == null && Battle == null)
        {
            if (World != null)
            {
                CheckWorldEncounter(World, distance);
            }
            else
            {
                CheckFieldEncounter(distance);
            }
        }
        if (State.ReturningFromBattle && Machine.Find(0)?.Level != 0)
        {
            State.ReturningFromBattle = false;
        }
        if (Field.Background is { } background)
        {
            State.CameraAtOrigin = false;
            UpdateFieldVisibility(background);
            OverlayAnimation.AdvanceAll(State, background);
        }
        State.LastButtons = input.Buttons;
        State.Frame++;
        if (State.OverlayMotions.Count != 0)
        {
            AdvanceOverlayPhases(previousCamera);
        }
        Progress.Ticks++;

        if (nextMap is int map)
        {
            ChangeField(map);
        }
        failed = false;
    }

    public void OpenNamePrompt(int index)
    {
        NamingEntry[] entries = resources.Party.NamingEntries;
        if ((uint)index >= entries.Length * 2)
        {
            throw new InvalidDataException($"Unknown name entry {index}.");
        }
        NamingEntry entry = entries[index % entries.Length];
        PartyMember member = Progress.Party.Members[entry.Slot];
        State.Naming = entry.Slot;
        State.NamingCharacter = entry.Character;
        string? guest = BattleGuests?.Name(entry.Slot);
        State.NamingGuest = guest != null;
        State.NameDraft = guest ?? (index < entries.Length ? resources.Catalog.CharacterNames[entry.Character] : Progress.CharacterName(resources, member));
    }

    public void AcceptName(string? name)
    {
        int slot = State.Naming ?? throw new InvalidOperationException("No character is being named.");
        if (name != null)
        {
            string value = name.Trim();
            if (value.Length == 0 || !ValidNameDraft(value, State.NamingGuest))
            {
                throw new ArgumentException($"Choose a name of up to {(State.NamingGuest ? GuestNameLimit : NameLimit)} characters.", nameof(name));
            }
            if (State.NamingGuest)
            {
                if (BattleGuests?.Name(slot) is not string current)
                {
                    throw new InvalidOperationException("The visiting character is missing from this naming prompt.");
                }
                if (current != value)
                {
                    BattleGuests.Rename(slot, value);
                }
            }
            else
            {
                Progress.Names[slot] = value;
            }
        }
        State.Naming = null;
        State.NamingCharacter = null;
        State.NameDraft = null;
        State.NamingGuest = false;
    }

    public static bool ValidNameDraft(string value)
    {
        return ValidNameDraft(value, false);
    }

    public static bool ValidNameDraft(string value, bool guest)
    {
        bool fits = guest ? System.Globalization.StringInfo.ParseCombiningCharacters(value).Length <= GuestNameLimit : value.Length <= NameLimit;
        return fits && !value.Any(char.IsControl) && value.EnumerateRunes().All(rune => rune != System.Text.Rune.ReplacementChar);
    }

    private bool CanOpenMenu()
    {
        return (input.Buttons & ~State.LastButtons & MenuButton) != 0 && State.UserControl && State.MenuEnabled && !DialogBlocksInput &&
            !State.WalkingToExit && !State.ReturningFromBattle && Progress.Party.Slots.Any(slot => slot >= 0);
    }

    private static int FieldButtons(int buttons)
    {
        // Event expressions may poll either the logical action or its physical button.
        int physical = (buttons & ConfirmButton) != 0 ? 0x2000 : 0;
        physical |= (buttons & CancelButton) != 0 ? 0x4000 : 0;
        physical |= (buttons & SpecialButton) != 0 ? 0x8000 : 0;
        physical |= (buttons & MenuButton) != 0 ? 0x1000 : 0;
        return buttons | physical;
    }

    private EventProgram ReadProgram(FieldResources field)
    {
        EventProgram program = EventProgram.Parse(field.Script);
        FieldExpressionGuard guard = resources.Catalog.ExpressionGuard;
        foreach (FieldExpressionUpdate update in guard.Updates)
        {
            if (update.Field == field.Id)
            {
                program = program.WithMapUpdate(update.Script, update.OperandOffset, update.Variable, update.Apply);
            }
        }
        return field.Id == guard.Field ? program.SuppressMapByteAssignment(guard.Script, guard.OperandOffset, guard.Length) : program;
    }

    internal void ChangeField(int map)
    {
        Progress.World = null;
        if (map == resources.Catalog.Ending.Destination)
        {
            nextMap = null;
            StartEnding();
            return;
        }
        // Field screen filters survive map changes even when a movie supplies the outgoing picture.
        ScreenFade? fade = World is null ? State.Fade?.OnFieldChange(State.Frame) : null;
        FieldResources field = LoadScene(map, Machine.Globals);
        EventMachine machine = new(ReadProgram(field), this, Machine.Globals);
        machine.BindParty(Progress.Party.Slots);
        State = new FieldState { Map = map, Fade = World is null ? fade : null };
        Field = field;
        RestoreWalkmesh();
        Machine = machine;
        nextMap = null;
    }

    public byte[] Capture()
    {
        if (failed)
        {
            throw new InvalidOperationException("A standalone save requires a completed event tick.");
        }
        Snapshot save = new(Battle == null ? 1 : 2, resources.Language, Progress, State, Machine.Capture(), Battle?.Capture(RandomEncounter));
        return JsonSerializer.SerializeToUtf8Bytes(save, SaveOptions);
    }

    public static string ReadSaveLanguage(Stream save, bool allowBattle = true)
    {
        SaveHeader? header = JsonSerializer.Deserialize<SaveHeader>(save, SaveOptions);
        if (header?.Version is not (1 or 2) || !Ff9Resources.SupportsLanguage(header.Language))
        {
            throw new InvalidDataException("Unsupported FFIX save version or event language.");
        }
        if (!allowBattle && header.Version == 2)
        {
            throw new InvalidOperationException("Resume the saved FFIX battle and finish it before switching parties.");
        }
        return header.Language;
    }

    public static Ff9Session Restore(Ff9Resources resources, ReadOnlySpan<byte> bytes, bool retainEffectGraphics = true)
    {
        Snapshot snapshot = JsonSerializer.Deserialize<Snapshot>(bytes, SaveOptions) ?? throw new InvalidDataException("Empty FFIX save.");
        if (snapshot.Version != (snapshot.Battle == null ? 1 : 2) || snapshot.Language != resources.Language)
        {
            throw new InvalidDataException("Unsupported FFIX save version or event language.");
        }
        if (snapshot.Progress?.Party == null || snapshot.Progress.Random == null || snapshot.Progress.Names == null ||
            snapshot.Field == null || snapshot.Machine?.Globals?.Length != 2048 || snapshot.Field.Actors == null || snapshot.Field.Frame < 0 || snapshot.Progress.Ticks < snapshot.Field.Frame ||
            snapshot.Progress.BattleTicks < 0 || snapshot.Progress.BattleTicks > snapshot.Progress.Ticks || snapshot.Progress.TimerTicks < 0)
        {
            throw new InvalidDataException("Invalid FFIX session state.");
        }
        snapshot.Progress.ValidateInventory();
        snapshot.Progress.Party.ValidateAndRestore(resources.Party);
        snapshot.Progress.ValidateCards(snapshot.Field, resources);
        snapshot.Field.Selection?.Validate(snapshot.Progress.Party);
        if (snapshot.Field.Naming is int slot && (uint)slot >= snapshot.Progress.Party.Members.Length ||
            snapshot.Field.NamingCharacter is int character && !resources.Party.NamingEntries.Any(entry => entry.Character == character && entry.Slot == snapshot.Field.Naming) ||
            snapshot.Field.NamingGuest && !snapshot.Field.Naming.HasValue ||
            snapshot.Field.NameDraft is string draft && (!snapshot.Field.Naming.HasValue || !ValidNameDraft(draft, snapshot.Field.NamingGuest)))
        {
            throw new InvalidDataException("Invalid character name prompt.");
        }
        snapshot.Field.Shop?.Validate(resources.Party, snapshot.Progress);
        snapshot.Field.Menu?.Validate(resources.Party, snapshot.Progress);
        Ff9Session session = new(resources, snapshot.Progress, snapshot.Field, snapshot.Machine.Globals, retainEffectGraphics);
        if (session.State.ChocoboHuntHud == null)
        {
            session.UpdateChocoboHuntHud();
        }
        session.State.Vibration?.Validate(session.Field.Vibration);
        session.Machine.Restore(snapshot.Machine);
        foreach (FieldActor actor in session.State.Actors.Values)
        {
            actor.ShortHair ??= session.SelectHair(actor.Model);
        }
        if (snapshot.Battle is { } battle)
        {
            session.Battle = Ff9Battle.Restore(resources, session.Progress, session.Machine.Globals, battle, retainEffectGraphics);
            session.Battle.Configuration = session.Configuration;
        }
        if (session.State.Ending is { } ending)
        {
            session.ValidateEnding(ending);
        }
        if (session.Field.Background is { } background)
        {
            session.UpdateFieldVisibility(background, restoring: true);
            session.AdvanceOverlayPhases(null);
        }
        foreach (DialogState dialog in session.State.Dialogs.Values)
        {
            DialogPage page = session.Field.Page(dialog.TextId, dialog.Page);
            dialog.Restore(page, session.DialogContext);
        }
        foreach (EventObject actor in session.Machine.Objects)
        {
            if (actor.Kind != EventObjectKind.Sequence && !session.State.Actors.ContainsKey(actor.Id))
            {
                throw new InvalidDataException($"Missing field object {actor.Id}.");
            }
        }
        return session;
    }

    public void Save(string path)
    {
        AutoPlayCheckpoint.Save(Path.GetFullPath(path), Capture, static (target, bytes) =>
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            string staging = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllBytes(staging, bytes);
                File.Move(staging, target, true);
            }
            finally
            {
                File.Delete(staging);
            }
        });
    }

    private record SaveHeader(int Version, string Language);
    private sealed record Snapshot(int Version, string Language, GameProgress Progress, FieldState Field, EventSnapshot Machine, Ff9Battle.Snapshot? Battle = null) : SaveHeader(Version, Language);

    void IEventHost.OnCreated(EventObject actor)
    {
        if (actor.Kind != EventObjectKind.Sequence)
        {
            State.Actors.Add(actor.Id, new FieldActor { Flags = actor.Kind == EventObjectKind.Actor ? 4 : 0 });
        }
    }

    void IEventHost.OnDeleted(EventObject actor)
    {
        State.Actors.Remove(actor.Id);
        State.DialogWaits.RemoveAll(wait => wait.Actor == actor.Id);
    }

    private FieldActor Actor(int id)
    {
        return State.Actors.TryGetValue(id, out FieldActor? actor) ? actor : throw new InvalidDataException($"Missing field object {id}.");
    }

    private void Place(FieldActor actor, int x, int z, int? y = null)
    {
        ResetWalk(actor);
        actor.WalkRemainder = 0;
        actor.Pathing = !y.HasValue;
        if (World != null && actor.Index == 1 && y.HasValue && World.TryLand(new WorldEntry(x, y.Value, z, (byte)actor.Direction), out WorldLocation landing))
        {
            x = (int)(landing.Position.X * WorldGrid.FixedPointScale);
            z = (int)(landing.Position.Z * WorldGrid.FixedPointScale);
        }
        if (actor.Pathing && Walkmesh is { } mesh && mesh.TryPlace(x, z, out FieldLocation location, State.AttributeMask, IsPlayer(actor)))
        {
            actor.Place(location.Position, location);
        }
        else
        {
            actor.Place(new Vector3(x, y ?? actor.Position.Y, z));
        }
    }

    private void ProjectSound(Vector3 position, int gain)
    {
        FieldCamera camera = Field.Background?.Cameras[State.Camera] ?? throw new InvalidDataException("A positioned sound requires a field camera.");
        camera.TryProject(position, out Vector3 projected);
        int depth = Math.Clamp((int)projected.Z / 4 + camera.DepthOffset, 0, 4095);
        int x = Math.Clamp((int)(projected.X - CameraCenter().X + 160), -320, 639);
        int edge = depth / 32;
        State.SoundPan = x switch
        {
            < 0 => (x + 320) * edge / 320,
            >= 320 => 255 - edge + (x - 320) * edge / 320,
            _ => edge + x * (256 - 2 * edge) / 320
        };
        int volume = (4096 - depth) * 127 / 4096;
        State.SoundVolume = Math.Min(127, volume * gain >> 7);
    }

    private void Project(int id)
    {
        if (Field.Background is { } scene && State.Actors.TryGetValue(id, out FieldActor? actor) && scene.Cameras[State.Camera].TryProject(actor.Position, out Vector3 projected))
        {
            State.ScreenX = (int)projected.X;
            State.ScreenY = (int)projected.Y;
        }
    }

    private MovieTiming ReadMovieTiming(int id)
    {
        using FileStream stream = File.OpenRead(resources.MoviePath(id));
        return MovieTiming.Read(stream);
    }

    private MovieState PrepareMovie(int id, int depth, bool playing = false)
    {
        return new MovieState { Id = id, Depth = depth, Timing = ReadMovieTiming(id), Playing = playing };
    }

    private void DispatchMovie(int operation, int id, int depth)
    {
        switch (operation & 15)
        {
            case 0:
                State.Movie = PrepareMovie(id, depth);
                break;
            case 1:
                State.Movie = null;
                break;
            case 2:
                MovieState movie = State.Movie ?? throw new InvalidDataException("Movie playback requires a prepared movie.");
                movie.Playing = true;
                if (State.Map == OpeningField && State.OpeningSkipRequested)
                {
                    State.OpeningSkipRequested = false;
                    SkipMovie();
                }
                break;
            case 5:
                if (State.Movie != null)
                {
                    State.Movie.Depth = id;
                }
                break;
            default:
                throw new NotSupportedException($"Unsupported movie operation {operation}.");
        }
    }
}
