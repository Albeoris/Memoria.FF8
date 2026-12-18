using Albeoris.Games.FF8.Imaging;
using System.Globalization;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class Ff7Scene
{
    private CrossoverCardArtwork? guestCardArtwork;

    internal (CrossoverCardDefinition Definition, PixelImage? Front)? ReadGuestCardArtwork(int projectedId)
    {
        if (!CrossoverCardKey.TryFromMatchId(projectedId, out CrossoverCardKey key) || suspendedGuests.TryRead()?.Progression?.Collections.Cards?.CrossoverCards?.GetValueOrDefault(key.EnemyId) is not { } stock)
        {
            return null;
        }
        PixelImage? front = null;
        try
        {
            guestCardArtwork ??= new(installation);
            front = guestCardArtwork.Read(key);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or NotSupportedException)
        {
            // A missing archive leaves the collected card playable with its saved definition.
        }
        return (stock.Definition, front);
    }

    private static readonly string[] GuestMenuCommands = ["junction", "magic", "gf", "ability", "switch", "card", "status", "tutorial"];
    private const string SwitchPartyMenuAction = "switch-party-menu";
    private MenuController? guestPlayerMenu;
    private GameAssets? guestMenuAssets;
    private LiveMenuCatalog? guestMenuCatalog;
    private long guestCatalogGeneration;

    private bool HasActiveGuestMenu => Session is { } session && ActiveGuestCharacters(envelope.GetMixedCombatBindings(), session.Progress.Party).Length != 0;

    internal static int[] ActiveGuestCharacters(IReadOnlyList<Ff7MixedCombatBinding> bindings, IReadOnlyList<int> party)
    {
        return party.SelectMany(storyCharacter => bindings.Where(binding => binding.StoryCharacter == storyCharacter).Select(binding => binding.OriginCharacter)).ToArray();
    }

    internal static void RegisterGuestMainMenu(MenuController menu)
    {
        menu.Register(new()
        {
            Id = "main",
            Title = "Final Fantasy VIII",
            TitleText = _ => "Final Fantasy VIII",
            Help = "Select a command.",
            Layout = MenuLayout.Main,
            Entries = controller => [.. GuestMenuCommands.Select(controller.GetScreen).Select(screen => new MenuEntry(screen.Id, screen.Title, screen.Help, screen.Id)), .. PartyMenuSwitchEntry(controller, toGuests: false)]
        });
    }

    private static MenuEntry[] PartyMenuSwitchEntry(MenuController menu, bool toGuests)
    {
        if (!menu.Data.SupportedActions.Contains(SwitchPartyMenuAction))
        {
            return [];
        }
        string label = toGuests ? menu.SystemText("ff7.menu.guests", "FFVIII party") : menu.SystemText("ff7.menu.residents", "FFVII party");
        string help = toGuests ? menu.SystemText("ff7.menu.guests.help", "Open the menus for your FFVIII guests.") : menu.SystemText("ff7.menu.residents.help", "Return to the FFVII party menu.");
        return [new(SwitchPartyMenuAction, label, help, Action: new(SwitchPartyMenuAction))];
    }

    private void SwitchPartyMenu(MenuController current)
    {
        MenuController next = ReferenceEquals(current, playerMenu) ? EnsureGuestPlayerMenu() : playerMenu!;
        current.Close();
        next.Presentation = PresentationPreferences.MenuPresentation;
        next.Open();
    }

    private MenuController EnsureGuestPlayerMenu()
    {
        if (guestPlayerMenu is not null)
        {
            return guestPlayerMenu;
        }
        EnsureGuestMenuCatalog();
        guestPlayerMenu = new(ReadGuestMenuData, ApplyGuestMenuAction) { ShowMainScreenTitle = true };
        guestPlayerMenu.ConnectPreferences(() => PresentationPreferences, ApplyGuestMenuAction);
        guestPlayerMenu.ConnectClassicJunctionVisit(ReadGuestJunctionVitals, PublishGuestJunctionVitals);
        ConnectMenuLanguage(guestPlayerMenu, guest: true);
        guestPlayerMenu.ConnectReadOnlyTutorialControls(() => sharedInput.Profile, () => sharedInput.ControllerPresentation, () => sharedInput.LastInputDevice);
        RegisterGuestMainMenu(guestPlayerMenu);
        guestPlayerMenu.ScreenOpened += VisitGuestMenuScreen;
        return guestPlayerMenu;
    }

    private NativeCharacterVitals ReadGuestJunctionVitals()
    {
        GameState state = ReadGuestMenuState(suspendedGuests.Read());
        return CrossoverGuestRecord.WithLoadoutMaximumHp(state.CharacterVitals!, state.BattleLoadouts);
    }

    private void PublishGuestJunctionVitals(NativeCharacterVitals vitals)
    {
        GameplaySaveComponentDocument document = suspendedGuests.Read();
        PublishGuestMenuDocument(document with { Characters = CaptureGuestMenuCharacters(document, vitals) });
    }

    private GameAssets EnsureGuestAssets()
    {
        return guestMenuAssets ??= new(identityFf8Directory ?? throw new InvalidOperationException("Guest gameplay requires the selected FFVIII installation."), resources: OriginGameplayResources?.Resources, modelOverrides: OriginGameplayResources);
    }

    private LiveMenuCatalog EnsureGuestMenuCatalog()
    {
        GameAssets assets = EnsureGuestAssets();
        if (guestMenuCatalog is null || guestCatalogGeneration != assets.Resources.Generation)
        {
            guestMenuCatalog = LiveMenuCatalog.ReadInstalled(assets);
            guestCatalogGeneration = assets.Resources.Generation;
        }
        return guestMenuCatalog;
    }

    private void ReleaseGuestAssets()
    {
        guestMenuAssets?.Dispose();
        guestMenuAssets = null;
        guestMenuCatalog = null;
    }

    private MenuData ReadGuestMenuData()
    {
        GameplaySaveComponentDocument document = suspendedGuests.Read();
        GameState state = ReadGuestMenuState(document);
        GameplaySaveProgression progress = document.Progression!;
        IReadOnlyDictionary<int, string> names = Ff7CharacterPresentationIdentity.ReadFf8Names(progress);
        if (ReadGuestShopMenuData(state, names) is { } shop)
        {
            ApplyPlayerMenuContext(shop, guestPlayerMenu!);
            return shop;
        }
        state = state with { CharacterVitals = CrossoverGuestRecord.WithLoadoutMaximumHp(state.CharacterVitals!, state.BattleLoadouts) };
        MenuData data = LiveMenuData.Build(state with { InputConfiguration = null }, names, guestMenuCatalog, placeId: progress.SceneFacts?.PlaceId);
        NativeRefinementMenuProjection.Augment(data, state, guestMenuAssets!.ReadNativeRefinementDefinitions(), guestMenuCatalog!, GuestMenuRules);
        menuText ??= Memoria.FF7.Resources.Ff7KernelTextResources.Load(installation);
        NativeRefinementMenuProjection.AugmentCrossoverCards(data, state, guestMenuCatalog!, Session!.Progress.Inventory, id => menuText.ItemNames.GetValueOrDefault(id));
        NativeShopMenuProjection.AugmentAbilities(data, state, guestMenuCatalog!, GuestMenuRules, ability => GuestShopOwnerUnavailableReason(state, ability), includeAllVisitedCatalogs: true);
        ApplyPlayerMenuContext(data, guestPlayerMenu!);
        data.SeeDTestUnavailableReason = guestPlayerMenu!.SystemText("ff7.guest.tutorial.seed.unavailable", "Return to the FFVIII world to take a SeeD test.");
        data.SupportedActions.Add(SwitchPartyMenuAction);
        return data;
    }

    private GameState ReadGuestMenuState(GameplaySaveComponentDocument document)
    {
        EnsureGuestMenuCatalog();
        GameAssets assets = guestMenuAssets!;
        GameplaySaveProgression progress = document.Progression ?? throw new InvalidDataException("The suspended FFVIII save has no durable menu owners.");
        NativeWorldControlState? controls = progress.Story.Controls is { } savedControls ? NativeWorldControlState.CreateNewGame() with { EventFlags103 = savedControls.Flags, EventFlags104 = savedControls.EventFlags, Menu209 = (byte)(savedControls.Menu & ~2), MusicKeep207 = savedControls.MusicKeep } : null;
        NativeCharacterVitals vitals = (mixedFieldVitals?.ReadProjectedVitals() ?? suspendedGuests.ReadFieldVitals(ReadInstalledGuestFieldVitals, assets)).DeepCopy();
        byte[] party = [255, 255, 255];
        int[] active = ActiveGuestCharacters(envelope.GetMixedCombatBindings(), Session!.Progress.Party);
        for (int index = 0; index < active.Length; index++)
        {
            int row = CrossoverGuestRecord.FindOriginalRow(vitals, active[index]);
            if (row < 0)
            {
                throw new InvalidDataException("The guest menu requires the retained FFVIII record for each active guest.");
            }
            party[index] = checked((byte)row);
        }
        NativeCharacterVital[] rows = vitals.Records.Select((record, row) => record with { CharacterId = checked((byte)row) }).ToArray();
        vitals = CrossoverGuestRecord.WithLoadoutMaximumHp(vitals with { CombatParty = party, DreamEnabled = false, Records = rows }, document.BattleLoadouts);
        foreach (int row in party.Where(id => id != 255))
        {
            ushort maximum = vitals.GetMagicMaximumHitPoints(row);
            NativeCharacterVital character = rows[row];
            if (character.HitPoints.Maximum > maximum)
            {
                rows[row] = character with { HitPoints = new(Math.Min(character.HitPoints.Minimum, maximum), maximum) };
            }
        }
        return new()
        {
            Scene = document.Resume.Kind == GameplaySaveResumeKind.Field ? SceneKind.Field : SceneKind.WorldMap,
            FieldId = document.Resume.FieldId,
            GameplaySceneFacts = progress.SceneFacts,
            CharacterVitals = vitals,
            BattleLoadouts = document.BattleLoadouts,
            Economy = document.Economy.Restore(assets.ReadNewGameEconomy()),
            LimitProgress = document.Limits.Restore(assets.ReadNewGameLimitProgress()),
            WorldControls = controls,
            CardInventory = progress.Collections.Cards,
            RefinedCardIds = progress.Collections.RefinedCardIds,
            GameplayPreferences = progress.Rules.Preferences,
            ExamTimer = progress.Clocks.ExamTimer,
            Playtime = progress.Clocks.Playtime,
            ShopHistory = progress.Collections.ShopHistory is { } shops ? assets.ReadNewGameShopHistory() with { Bytes = shops } : null,
            MenuRandom = progress.Clocks.MenuRandom,
            WeaponRecipes = progress.Collections.Recipes is { } recipes ? assets.ReadNewGameWeaponRecipes() with { Bits = recipes.Discovered, ObtainedWeaponsBits = recipes.ObtainedWeapons, MagazineRecipeBits = recipes.MagazineRecipes } : null,
            InputConfiguration = progress.Rules.Input is { } input ? assets.ReadNewGameInputConfiguration() with { Options = input.Options, ButtonMap = input.ButtonMap, BattleMessageSpeed = input.BattleMessageSpeed, NativeBattleSpeedByte = input.BattleSpeed, FieldMessageSpeedByte = input.FieldMessageSpeed, SoundVolume = input.SoundVolume } : null
        };
    }

    private void ApplyGuestMenuAction(MenuAction action)
    {
        if (action.Kind == SwitchPartyMenuAction)
        {
            SwitchPartyMenu(guestPlayerMenu!);
            return;
        }
        GameplaySaveComponentDocument document = suspendedGuests.Read();
        GameState state = ReadGuestMenuState(document);
        if (ApplyGuestShopAction(action, document, state))
        {
            return;
        }
        NativeCharacterVitals vitals = CrossoverGuestRecord.WithLoadoutMaximumHp(state.CharacterVitals!, state.BattleLoadouts);
        state = state with { CharacterVitals = vitals };
        if (NativeJunctionMenuProjection.IsAction(action))
        {
            NativeCharacterVitals next = NativeJunctionMenuInput.Apply(vitals, NativeJunctionMenuProjection.PlayerAction(action), guestMenuAssets!.ReadNativeTutorialCatalog().AutoJunction);
            document = document with { Characters = CaptureGuestMenuCharacters(document, next) };
        }
        else if (NativeMagicMenuProjection.IsAction(action))
        {
            PlayerAction input = NativeMagicMenuProjection.PlayerAction(action);
            var selection = NativeMagicMenuInput.Validate(input);
            LiveMenuCatalog catalog = guestMenuCatalog!;
            BattleNativePlayerStatRules Rules(int row) => catalog.ReadStatRules(vitals, row, state.BattleLoadouts?.ResolveWeaponId(vitals.Records[row].CharacterId));
            NativeCharacterVitals next = NativeMagicMenuInput.Apply(vitals, input, action.Kind == "magic-use" ? Rules(selection.Source) : null, state.WorldControls, Rules, isFieldMagic: catalog.IsFieldMagic);
            if (action.Kind == "magic-use")
            {
                NativeCharacterVital before = vitals.Records[selection.Target];
                NativeCharacterVital after = next.Records[selection.Target];
                guestPlayerMenu!.SetActionSound(catalog.FieldMagicUseSound(selection.Spell, before.HitPoints != after.HitPoints || before.Status != after.Status));
            }
            document = document with { Characters = CaptureGuestMenuCharacters(document, next) };
        }
        else if (action.Kind == "attack-mode")
        {
            int row = int.Parse(action.TargetId.AsSpan("character-".Length), CultureInfo.InvariantCulture);
            MagicSystemState magic = vitals.MagicSystem.DeepCopy();
            magic.AttackModes[row] = Enum.Parse<MagicAttackMode>(action.Value);
            document = document with { Characters = CaptureGuestMenuCharacters(document, vitals with { MagicSystem = magic }) };
        }
        else if (action.Kind == "magic-native-sort")
        {
            NativeCharacterVitals next = NativeMagicMenuProjection.RearrangeStock(action, state, guestMenuCatalog);
            document = document with { Characters = CaptureGuestMenuCharacters(document, next) };
        }
        else if (NativeRefinementMenuProjection.TryCrossoverCardAction(action, out CrossoverCardKey key, out int batches))
        {
            if (!RefineCrossoverCard(document, state, key, batches))
            {
                guestPlayerMenu!.PresentActionRejection("Card Mod requires enough cards and room for every resulting item.");
            }
            return;
        }
        else if (action.Kind is "native-refine" or "card-mod")
        {
            document = RefineGuestMenuItem(document, state, action);
        }
        else
        {
            throw new NotSupportedException($"Unsupported FFVIII guest menu action '{action.Kind}'.");
        }
        PublishGuestMenuDocument(document);
    }

    private bool RefineCrossoverCard(GameplaySaveComponentDocument document, GameState state, CrossoverCardKey key, int batches)
    {
        Ff7Session session = Session!;
        Ff7InventorySlot[] inventory = session.Progress.Inventory;
        if (!session.CanUsePlayerMenu || !GameSession.CanUseCardMod(state.CharacterVitals) || state.CardInventory is not { } cards || state.Economy is not { } economy || !CrossoverCards.TryRefine(cards, economy, inventory, key, state.GameplayPreferences.CardModOnce, batches, out NativeCardInventory nextCards, out NativeEconomy nextEconomy, out Ff7InventorySlot[]? nextFf7, NativeItemOrderAliases.From(state)))
        {
            return false;
        }
        GameplaySaveProgression progress = document.Progression!;
        GameplaySaveComponentDocument updated = document with { Economy = GameplaySaveEconomy.Capture(nextEconomy), Progression = progress with { Collections = progress.Collections with { Cards = nextCards } } };
        CrossoverSuspendedGuestState.PreparedEdit edit = suspendedGuests.Prepare(suspendedGuests.Revision, updated);
        if (nextFf7 is not null && !session.TryPublishMenuInventory(inventory, nextFf7))
        {
            return false;
        }
        edit.Commit();
        playerMenu?.InvalidateLiveData();
        return true;
    }

    private GameplaySaveComponentDocument RefineGuestMenuItem(GameplaySaveComponentDocument document, GameState state, MenuAction action)
    {
        NativeRefinementDefinitions definitions = guestMenuAssets!.ReadNativeRefinementDefinitions();
        if (action.Kind == "card-mod")
        {
            int card = int.Parse(action.SubjectId.AsSpan("card-".Length), CultureInfo.InvariantCulture);
            int index = definitions.FindRecipeIndex(115, card);
            action = new("native-refine", $"115:{index}", "0", "1");
        }
        PlayerAction input = NativeRefinementMenuProjection.PlayerAction(action);
        (int recipe, int row) = NativeRefinementInput.Validate(input);
        int kind = definitions.Ability(input.Value).Kind;
        NativeCharacterVitals vitals = state.CharacterVitals!;
        if (kind is 0 or 2 && !vitals.IsMenuCharacterAvailable(row, state.WorldControls))
        {
            throw new InvalidOperationException("Refinement requires an available FFVIII recipient.");
        }
        NativeRefinementResult next = definitions.Refine(vitals, state.Economy!, state.CardInventory, input.Value, recipe, row, input.Quantity!.Value, state.GameplayPreferences.CardModOnce, state.RefinedCardIds, NativeItemOrderAliases.From(state), GuestMenuRules?.RequireLearnedGuardianRefinementLevel == true, state.GameplayPreferences.Tuning.ProtectedCommonCardMaximumId);
        GameplaySaveProgression progress = document.Progression!;
        GameplaySaveCollections collections = progress.Collections with { Cards = next.Cards };
        if (kind == 4)
        {
            int card = definitions.Recipe(input.Value, recipe).Ingredient;
            if (!collections.RefinedCardIds.Contains(card))
            {
                collections = collections with { RefinedCardIds = collections.RefinedCardIds.Add(card) };
            }
        }
        return document with { Characters = CaptureGuestMenuCharacters(document, next.Vitals), Economy = GameplaySaveEconomy.Capture(next.Economy), Progression = progress with { Collections = collections } };
    }

    private static GameplaySaveCharacters CaptureGuestMenuCharacters(GameplaySaveComponentDocument document, NativeCharacterVitals vitals)
    {
        NativeCharacterVital[] rows = vitals.Records.Select((record, row) => record with { CharacterId = document.Characters.Records[row].CharacterId }).ToArray();
        return GameplaySaveCharacters.Capture(vitals with { CombatParty = document.Characters.CombatParty, DreamEnabled = document.Characters.DreamEnabled, Records = rows });
    }

    private void VisitGuestMenuScreen(string screen)
    {
        if (screen != "card")
        {
            return;
        }
        GameplaySaveComponentDocument document = suspendedGuests.Read();
        GameplaySaveProgression progress = document.Progression!;
        if (progress.Collections.Cards is { } cards && cards.NativeVisitNormalMenu() is { } updated && cards.CollectionFlags != updated.CollectionFlags)
        {
            PublishGuestMenuDocument(document with { Progression = progress with { Collections = progress.Collections with { Cards = updated } } });
            guestPlayerMenu!.InvalidateLiveData();
        }
    }

    private void PublishGuestMenuDocument(GameplaySaveComponentDocument document)
    {
        suspendedGuests.Commit(suspendedGuests.Revision, document);
    }

    private bool TryPublishGuestEconomy(GameplaySaveComponentDocument prepared, uint expectedGil, long gilDelta)
    {
        Ff7Session session = Session!;
        CrossoverSuspendedGuestState.PreparedEdit edit = suspendedGuests.Prepare(suspendedGuests.Revision, prepared);
        if (!session.TryExchangeMenuGil(expectedGil, gilDelta))
        {
            return false;
        }
        edit.Commit();
        playerMenu?.InvalidateLiveData();
        return true;
    }
}
