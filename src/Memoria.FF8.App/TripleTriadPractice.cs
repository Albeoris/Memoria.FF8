using SkiaSharp;
using System.Text.Json;
using System.Text.Json.Serialization;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8;

/// <summary>An isolated practice match. Its collection never writes to a story save.</summary>
internal static class TripleTriadPractice
{
    internal sealed record SavedMatch
    {
        [JsonRequired]
        public required int Version { get; init; }
        [JsonRequired]
        public required Dictionary<int, int> Collection { get; init; }
        [JsonRequired]
        public required int[] Opponent { get; init; }
        [JsonRequired]
        public required TripleTriadSnapshot Match { get; init; }
        public TripleTriadSettings? Options { get; init; }
        public int RedrawsUsed { get; init; }
        [JsonRequired]
        public required uint RandomState { get; init; }
    }

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static int Run(string[] args)
    {
        string gameDirectory = LaunchOptions.ConfiguredGameDirectory;
        string savePath = Path.Combine(Memoria.FF8.Platform.ApplicationPaths.Current.LegacyState, "triple-triad-practice.json");
        string? source = null;
        string? load = null;
        string? preview = null;
        string? player = null;
        string? opponent = null;
        TripleTriadSettings options = new();
        TripleTriadRules rules = TripleTriadRules.Open;
        bool autoPlay = false;
        for (int index = 0; index < args.Length; index++)
        {
            string option = args[index];
            if (option == "--autoplay")
            {
                autoPlay = true;
                continue;
            }
            if (option is not ("--game-dir" or "--save" or "--state" or "--match" or "--preview" or "--player" or "--opponent" or "--rules" or "--width" or "--height" or "--hand-size" or "--redraws" or "--assistance" or "--modified-same-plus" or "--blocked-cells") || ++index == args.Length)
            {
                throw new ArgumentException($"Unknown or incomplete Triple Triad argument '{option}'.");
            }
            string value = args[index];
            switch (option)
            {
                case "--game-dir":
                    gameDirectory = Path.GetFullPath(value);
                    break;
                case "--save":
                    savePath = Path.GetFullPath(value);
                    break;
                case "--state":
                    source = Path.GetFullPath(value);
                    break;
                case "--match":
                    load = Path.GetFullPath(value);
                    break;
                case "--preview":
                    preview = Path.GetFullPath(value);
                    break;
                case "--player":
                    player = value;
                    break;
                case "--opponent":
                    opponent = value;
                    break;
                case "--blocked-cells":
                    options = options with { BlockedCellCount = int.Parse(value, System.Globalization.CultureInfo.InvariantCulture) };
                    break;
                case "--modified-same-plus":
                    options = options with { UseModifiedSamePlus = value.ToLowerInvariant() switch { "on" => true, "off" => false, _ => bool.Parse(value) } };
                    break;
                case "--width":
                    options = options with { Width = int.Parse(value, System.Globalization.CultureInfo.InvariantCulture) };
                    break;
                case "--height":
                    options = options with { Height = int.Parse(value, System.Globalization.CultureInfo.InvariantCulture) };
                    break;
                case "--hand-size":
                    options = options with { HandSize = int.Parse(value, System.Globalization.CultureInfo.InvariantCulture) };
                    break;
                case "--redraws":
                    options = options with { RandomRedraws = int.Parse(value, System.Globalization.CultureInfo.InvariantCulture) };
                    break;
                case "--assistance":
                    options = options with { Assistance = Enum.Parse<TripleTriadAssistance>(value, true) };
                    break;
                case "--rules":
                    rules = Enum.Parse<TripleTriadRules>(value, true);
                    break;
            }
        }
        if (load is not null && (source is not null || player is not null))
        {
            throw new ArgumentException("Load a practice match or choose a starting collection and deck.");
        }
        if (source is not null && (SamePath(source, savePath) || preview is not null && SamePath(source, preview)) || preview is not null && (SamePath(preview, savePath) || load is not null && SamePath(preview, load)))
        {
            throw new ArgumentException("Practice output must preserve the source story save and use separate paths for JSON and PNG.");
        }
        TripleTriadCatalog catalog = TripleTriadCatalog.Load(gameDirectory);
        SavedMatch? saved = load is null ? null : Read(load, catalog);
        GameState? sourceState = source is null ? null : PlayerStateLoader.Load(source, gameDirectory);
        options = saved?.Options ?? (saved is null ? sourceState?.GameplayPreferences.TripleTriad ?? options.NormalizeForDifficulty(BattleDifficulty.Normal) : new TripleTriadSettings { Width = saved.Match.Width, Height = saved.Match.Height, HandSize = saved.Match.InitialHands[0].Length, UseModifiedSamePlus = saved.Match.UseModifiedSamePlus, BlockedCellCount = saved.Match.BlockedCells.Length });
        options.Validate();
        NativeCardInventory? inventory = source is null ? null : sourceState!.CardInventory ?? throw new InvalidDataException("The story snapshot has no native card collection.");
        inventory?.Validate();
        Dictionary<int, int> collection = saved?.Collection ?? Enumerable.Range(0, 110).ToDictionary(id => id, id => inventory is null ? 1 : Math.Max(0, inventory.AvailableCount(id)));
        int[] opponentHand = saved?.Opponent ?? (opponent is null ? Enumerable.Range(0, options.HandSize).ToArray() : ParseDeck(opponent, options.HandSize));
        TripleTriadController controller = new(catalog.Cards, collection, opponentHand, catalog.Name, saved?.Match.Rules ?? rules, options: options);
        controller.RestoreRedrawsUsed(saved?.RedrawsUsed ?? 0);
        if (player is not null || (!autoPlay && preview is null))
        {
            new TripleTriadDeckHistory(new GlobalSettingsPaths().TripleTriadDeckHistoryPath).Connect(controller);
        }
        uint randomState = saved?.RandomState ?? inventory?.TripleTriadRandomState ?? 0;
        controller.ChooseOpponentMove = match =>
        {
            TripleTriadNativeAiResult choice = TripleTriadNativeAi.ChooseMove(catalog.Cards, catalog.TradePriorities, match, catalog.AiParameters, 7, 4, randomState, opponentHand);
            randomState = choice.RandomState;
            return choice.Move;
        };
        controller.CreateMatch = selected =>
        {
            TripleTriadPreparedBoard board = TripleTriadPreparation.GenerateElements(controller.Rules, randomState, options.Width, options.Height);
            TripleTriadPreparedBlocks blocks = TripleTriadPreparation.GenerateBlockedCells(options.BlockedCellCount, board.RandomState, options.Width, options.Height);
            TripleTriadStartingSide starter = TripleTriadPreparation.TossStartingSide(blocks.RandomState);
            randomState = starter.RandomState;
            return TripleTriadMatch.Create(catalog.Cards, selected, opponentHand, controller.Rules, 1 - starter.NativeSide, board.Elements, options.Width, options.Height, options.UseModifiedSamePlus, blocks.Cells);
        };
        controller.RestartDraw = match =>
        {
            TripleTriadPreparedBoard board = TripleTriadPreparation.GenerateElements(match.Rules, randomState, options.Width, options.Height);
            randomState = board.RandomState;
            match.RestartSuddenDeath(match.CurrentPlayer, board.Elements);
        };
        NativeCardInventory practiceCards = inventory is null ? NativeCardInventory.CreateNewGame() : inventory with { CrossoverCards = null };
        if (inventory is null)
        {
            foreach ((int id, int count) in collection)
            {
                for (int copy = 0; copy < count; copy++)
                {
                    practiceCards = practiceCards.Acquire(id, out _);
                }
            }
        }
        controller.RedrawHand = () =>
        {
            TripleTriadPreparedHand hand = TripleTriadPreparation.SelectRandomHand(practiceCards, randomState, options.HandSize);
            randomState = hand.RandomState;
            return hand.Cards;
        };
        if (saved is not null)
        {
            controller.RestoreMatch(TripleTriadMatch.Restore(catalog.Cards, saved.Match));
        }
        else if (controller.Rules.HasFlag(TripleTriadRules.Random))
        {
            if (player is not null)
            {
                throw new ArgumentException("Random selects its hand; omit --player.");
            }
            controller.DealHand(controller.RedrawHand());
        }
        else if (player is not null || preview is not null || autoPlay)
        {
            int[] hand = player is null ? collection.SelectMany(pair => Enumerable.Repeat(pair.Key, pair.Value)).Take(options.HandSize).ToArray() : ParseDeck(player, options.HandSize);
            foreach (int id in hand)
            {
                controller.ChooseCard(id);
            }
            if (controller.Match is null)
            {
                throw new ArgumentException("The selected hand is unavailable in the starting collection.");
            }
        }
        void Save()
        {
            if (controller.Match is not null)
            {
                Write(savePath, new SavedMatch { Version = 1, Collection = collection, Opponent = opponentHand, Match = controller.Match.CaptureSnapshot(), RandomState = randomState, Options = options, RedrawsUsed = options.RandomRedraws - controller.RedrawsRemaining });
            }
        }
        controller.Changed += Save;
        if (autoPlay)
        {
            controller.Navigate(UiKey.Confirm);
            TripleTriadMatch match = controller.Match!;
            while (match.Outcome == TripleTriadOutcome.InProgress)
            {
                if (match.CurrentPlayer == 1)
                {
                    controller.AdvanceOpponent();
                }
                else
                {
                    TripleTriadMove move = match.ChooseMove();
                    controller.Play(move.HandIndex, move.CellIndex);
                }
            }
            Save();
            Console.WriteLine($"Triple Triad practice: {match.Outcome}, {match.PlayerScore}:{match.OpponentScore}, round {match.Round}.");
        }
        using GameResourceHost? resourceHost = preview is not null || !autoPlay ? new GameResourceHost(gameDirectory) : null;
        if (preview is not null)
        {
            using SKBitmap bitmap = new(960, 672, SKColorType.Rgba8888, SKAlphaType.Unpremul);
            using (BattlePreviewCanvas canvas = new(bitmap, gameDirectory, resourceHost?.Resources))
            {
                UiView view = controller.BuildView();
                view.Resize(960, 672);
                view.Draw(canvas, new UiTheme());
            }
            Directory.CreateDirectory(Path.GetDirectoryName(preview)!);
            bitmap.SavePng(preview);
            Save();
            Console.WriteLine($"Triple Triad preview: {preview}");
        }
        if (preview is null && !autoPlay)
        {
            using TripleTriadPracticeGame game = new(controller, gameDirectory, Save, () =>
            {
                SavedMatch restored = Read(savePath, catalog);
                if ((restored.Options?.UseModifiedSamePlus ?? restored.Match.UseModifiedSamePlus) != options.UseModifiedSamePlus || restored.Match.BlockedCells.Length != options.BlockedCellCount || !collection.OrderBy(pair => pair.Key).SequenceEqual(restored.Collection.OrderBy(pair => pair.Key)) || !opponentHand.SequenceEqual(restored.Opponent))
                {
                    throw new InvalidDataException("Practice collection or opponent changed; open the saved match with --match.");
                }
                controller.RestoreRedrawsUsed(restored.RedrawsUsed);
                controller.RestoreMatch(TripleTriadMatch.Restore(catalog.Cards, restored.Match));
                randomState = restored.RandomState;
            }, resourceHost);
            game.Run();
            Save();
        }
        return 0;
    }

    private static int[] ParseDeck(string value, int handSize)
    {
        int[] deck = value.Split(',').Select(id => int.Parse(id, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        if (deck.Length != handSize || deck.Any(id => id is < 0 or >= 110))
        {
            throw new ArgumentException("A hand requires the configured number of comma-separated card IDs in 0..109.");
        }
        return deck;
    }

    internal static SavedMatch Read(string path, TripleTriadCatalog catalog)
    {
        SavedMatch saved = JsonSerializer.Deserialize<SavedMatch>(File.ReadAllText(path), JsonOptions) ?? throw new InvalidDataException("Empty practice match.");
        if (saved.Version != 1 || saved.Collection is null || saved.Collection.Count != 110 || Enumerable.Range(0, 110).Any(id => !saved.Collection.TryGetValue(id, out int count) || count < 0 || count > (id < 77 ? 100 : 1)) || saved.Opponent is null || saved.Opponent.Length < 2 || saved.Opponent.Any(id => id is < 0 or >= 110) || saved.Match is null)
        {
            throw new InvalidDataException("Invalid practice collection or opponent hand.");
        }
        TripleTriadMatch match = TripleTriadMatch.Restore(catalog.Cards, saved.Match);
        TripleTriadSettings options = saved.Options ?? new TripleTriadSettings { Width = match.Width, Height = match.Height, HandSize = match.HandSize, UseModifiedSamePlus = match.UseModifiedSamePlus, BlockedCellCount = match.BlockedCells.Count };
        options.Validate();
        if (options.BlockedCellCount != match.BlockedCells.Count || options.UseModifiedSamePlus != match.UseModifiedSamePlus || options.Width != match.Width || options.Height != match.Height || options.HandSize != match.HandSize || saved.RedrawsUsed < 0 || saved.RedrawsUsed > options.RandomRedraws)
        {
            throw new InvalidDataException("Practice options disagree with their saved match.");
        }
        int[] originals = saved.Match.InstanceOrder.Select(source => saved.Match.InitialHands[source / saved.Match.InitialHands[0].Length][source % saved.Match.InitialHands[0].Length]).ToArray();
        if (!saved.Opponent.SequenceEqual(originals.Skip(saved.Match.InitialHands[0].Length)) || originals.Take(saved.Match.InitialHands[0].Length).GroupBy(id => id).Any(group => saved.Collection.GetValueOrDefault(group.Key) < group.Count()))
        {
            throw new InvalidDataException("Practice match card instances disagree with its collection or original opponent.");
        }
        return saved;
    }

    private static bool SamePath(string first, string second) => string.Equals(Path.GetFullPath(first), Path.GetFullPath(second), StringComparison.OrdinalIgnoreCase);

    private static void Write(string path, SavedMatch saved)
    {
        string fullPath = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        string temporary = fullPath + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(saved, JsonOptions));
        File.Move(temporary, fullPath, true);
    }
}
