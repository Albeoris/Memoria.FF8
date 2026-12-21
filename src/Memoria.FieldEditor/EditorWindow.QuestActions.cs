using System.Globalization;
using Avalonia.Controls;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FieldEditor;

internal sealed partial class EditorWindow
{
    private async Task ComposeVariableAsync(EditorDocument selected, TextBox body, bool guard)
    {
        Window owner = (Window?)TopLevel.GetTopLevel(body) ?? this;
        VariableInput picker = VariablePicker(selected, guard ? T("Compare with", "Сравнить с") : T("Assigned value", "Присвоить значение"));
        ComboBox comparison = new() { Name = "VariableComparison", ItemsSource = new[] { "=", "≠", "<", "≤", ">", "≥" }, SelectedIndex = 0 };
        string[] tests = ["eq", "ne", "lt", "le", "gt", "ge"];
        TextBox yes = ActionTextEditor("");
        TextBox no = ActionTextEditor("");
        if (guard)
        {
            picker.Form.Children.Insert(1, Labeled(T("Comparison", "Сравнение"), comparison));
            picker.Form.Children.Add(Labeled(T("If true", "Если условие выполнено"), BranchActions(selected, yes)));
            picker.Form.Children.Add(Labeled(T("Otherwise", "Иначе"), BranchActions(selected, no)));
        }
        TextBlock error = Copy("", Accent);
        picker.Form.Children.Add(error);
        picker.Form.Width = 640;
        await selected.EditFormAsync(() => EditorDialogs.FormAsync(owner, text, guard ? T("Condition", "Условие") : T("Set variable", "Задать переменную"), picker.Form, () =>
        {
            if (!picker.Validate())
            {
                return false;
            }
            if (guard && string.IsNullOrWhiteSpace(yes.Text) && string.IsNullOrWhiteSpace(no.Text))
            {
                error.Text = T("Add an action to at least one branch.", "Добавьте действие хотя бы в одну ветку.");
                return false;
            }
            return AddBlock(body, error, () => guard ? EditorQuest.Condition(picker.Current(), tests[comparison.SelectedIndex], picker.Value(), yes.Text ?? "", no.Text ?? "") : EditorQuest.Assignment(picker.Current(), picker.Value()));
        }));
    }

    private sealed record FormationOption(int Id, byte Flags, string Composition)
    {
        public override string ToString() => $"{Id} · {Composition}";
    }

    private static FormationOption[] ReadFormations(string directory, GameAssets game)
    {
        using BattleAssets battle = new(directory, game.Resources);
        Dictionary<int, string> names = [];
        List<FormationOption> formations = [];
        foreach (int id in Enumerable.Range(0, 1024))
        {
            BattleEncounter encounter = battle.LoadEncounter(id);
            if (encounter.Enemies.Count == 0 || encounter.Enemies.Any(enemy => enemy.ModelId < 0))
            {
                continue;
            }
            List<string> members = [];
            foreach (var group in encounter.Enemies.GroupBy(enemy => enemy.ModelId))
            {
                if (!names.TryGetValue(group.Key, out string? name))
                {
                    name = ReadEnemyName(battle, group.Key);
                    names.Add(group.Key, name);
                }
                members.Add($"{name} [#{group.Key}] ×{group.Count()}");
            }
            formations.Add(new(id, encounter.Flags, string.Join(", ", members)));
        }
        return formations.ToArray();
    }

    private async Task ComposeBattleAsync(EditorDocument selected, TextBox body)
    {
        Window owner = (Window?)TopLevel.GetTopLevel(body) ?? this;
        if (assets is not { } game || gameDirectory is not { } directory)
        {
            throw new InvalidOperationException(T("Open a game installation to choose a formation.", "Откройте установленную игру для выбора формации."));
        }
        FormationOption[] formations = await Task.Run(() => ReadFormations(directory, game), lifetime.Token);
        TextBox filter = new() { Name = "FormationSearch", Watermark = T("Enemy names, #model or formation number", "Имена врагов, #модель или номер формации") };
        ListBox encounters = new() { Name = "Formation", Height = 122, ItemsSource = formations, SelectedIndex = 0 };
        filter.TextChanging += (_, _) => Search();
        TextBox flags = IntegerBox(0);
        flags.Name = "BattleFlags";
        TextBlock escapeHint = Copy("");
        encounters.SelectionChanged += (_, _) => DescribeEscape();
        flags.TextChanged += (_, _) => DescribeEscape();
        DescribeEscape();
        TextBox victory = ActionTextEditor("");
        victory.Name = "BattleVictory";
        TextBox defeat = ActionTextEditor("");
        defeat.Name = "BattleDefeat";
        TextBox escape = ActionTextEditor("");
        escape.Name = "BattleEscape";
        TextBlock error = Copy("", Accent);
        StackPanel form = EditorDialogs.FormColumn(filter, encounters,
            new Expander { Header = T("Native battle flags", "Флаги боя"), Content = Labeled("0–65535", flags) },
            Copy(T("If the game disables scripted battles, the scene continues after all three branches.", "Если игра блокирует сюжетные бои, сцена продолжается после всех трёх веток.")),
            Heading(T("Victory", "Победа")), BranchActions(selected, victory),
            Heading(T("Defeat", "Поражение")), Copy(T("Runs only if the game returns to the field after defeat. Game Over ends the scene.", "Выполняется только при возврате на поле после поражения. Конец игры прерывает сцену.")), BranchActions(selected, defeat),
            Heading(T("Retreat", "Отступление")), escapeHint, BranchActions(selected, escape), error);
        form.Width = 640;
        await selected.EditFormAsync(() => EditorDialogs.FormAsync(owner, text, T("Battle and outcomes", "Бой и его исходы"), form, () => AddBlock(body, error, Compose)));

        void DescribeEscape()
        {
            bool disabled = encounters.SelectedItem is FormationOption formation && ushort.TryParse(flags.Text, out ushort requested) && (NativeBattleEntryRules.MergeFlags(requested, formation.Flags) & 1) != 0;
            escapeHint.Text = disabled
                ? T("This formation and its flags initially prevent escape. The battle script can change that.", "При выбранных флагах и формации отступление изначально запрещено. Сценарий боя может это изменить.")
                : T("Runs after a successful escape, if the encounter allows it.", "Выполняется при успешном выходе из боя, если он разрешён.");
        }

        void Search()
        {
            string query = filter.Text?.Trim() ?? "";
            string[] words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            FormationOption[] matches = int.TryParse(query, NumberStyles.None, CultureInfo.InvariantCulture, out int id)
                ? formations.Where(option => option.Id == id).ToArray()
                : formations.Where(option => words.All(word => option.Composition.Contains(word, StringComparison.OrdinalIgnoreCase))).ToArray();
            EditorSelection.ShowMatches(encounters, matches, (encounters.SelectedItem as FormationOption)?.Id, option => option.Id);
        }

        string Compose()
        {
            if (encounters.SelectedItem is not FormationOption option)
            {
                throw new ArgumentException(T("Choose a formation.", "Выберите формацию."));
            }
            return EditorQuest.Battle(option.Id, RequiredInt(flags.Text, 0, ushort.MaxValue), victory.Text ?? "", defeat.Text ?? "", escape.Text ?? "");
        }
    }

    private async Task ComposeCardAsync(EditorDocument selected, TextBox body)
    {
        Window owner = (Window?)TopLevel.GetTopLevel(body) ?? this;
        IReadOnlyList<string> names = SourceCardNames();
        ComboBox card = new() { Name = "RewardCard", ItemsSource = Enumerable.Range(0, NativeCardInventory.CardCount).Select(id => $"{id} · {names.ElementAtOrDefault(id)}").ToArray(), SelectedIndex = 0 };
        CheckBox once = new() { Name = "RewardOnce", Content = T("Give only once", "Выдать один раз") };
        TextBox key = new() { Name = "RewardFlag", Text = $"card{card.SelectedIndex}Received" };
        bool useSuggestion = true;
        key.TextChanging += (_, _) => useSuggestion = false;
        EditorQuest[] package = await VariableDocumentsAsync(selected);
        TextBlock preview = Copy("", Accent);
        preview.Name = "RewardFlagPreview";
        CheckBox confirm = new() { Name = "ConfirmRewardFlag", Content = T("Reuse this world variable for the reward", "Использовать эту переменную мира для награды") };
        StackPanel flag = Labeled(T("World flag (0 pending, 1 received)", "Переменная мира (0 — ожидает, 1 — получено)"), key);
        flag.Children.Add(Copy(T("Use the same flag for a retry on another field. The editor declares it if needed. A failed handover leaves it at zero.", "Для повторной попытки на другом поле используйте то же имя. Редактор объявит переменную при необходимости. При неудаче останется 0.")));
        flag.Children.Add(preview);
        flag.Children.Add(confirm);
        flag.IsVisible = false;
        once.IsCheckedChanged += (_, _) =>
        {
            flag.IsVisible = once.IsChecked == true;
            ReviewFlag();
        };
        card.SelectionChanged += (_, _) =>
        {
            confirm.IsChecked = false;
            if (useSuggestion && card.SelectedIndex >= 0)
            {
                key.Text = $"card{card.SelectedIndex}Received";
                useSuggestion = true;
            }
        };
        key.TextChanged += (_, _) => ReviewFlag();
        TextBox success = ActionTextEditor("");
        success.Name = "RewardSuccess";
        TextBox failure = ActionTextEditor("");
        failure.Name = "RewardUnavailable";
        TextBlock error = Copy("", Accent);
        StackPanel form = EditorDialogs.FormColumn(Labeled(T("Card", "Карта"), card), once, flag,
            Heading(T("Received", "Получено")), BranchActions(selected, success),
            Heading(T("Cannot receive (collection full or unavailable)", "Получение невозможно (нет места или карта недоступна)")), BranchActions(selected, failure), error);
        form.Width = 640;
        await selected.EditFormAsync(() => EditorDialogs.FormAsync(owner, text, T("Give card", "Выдать карту"), form, () => AddBlock(body, error, Compose)));

        (FieldScriptVariableDeclaration? Existing, bool Nonzero) ReviewFlag()
        {
            string name = key.Text?.Trim() ?? "";
            string description = "";
            FieldScriptVariableDeclaration? existing = null;
            bool nonzero = false;
            if (once.IsChecked == true && FieldScriptVariableState.ValidName(name))
            {
                var declarations = EditorQuest.WorldDeclarations(package, name);
                existing = declarations.FirstOrDefault().Variable;
                nonzero = declarations.Any(item => item.Variable.Initial != 0);
                (string summary, string locations) = DescribeUses(selected, package, existing ?? new(name, FieldScriptVariableScope.Global));
                if (existing is not null || locations.Length > 0)
                {
                    string warning = nonzero
                        ? T($"{name} cannot be used for this reward. Its initial value must be 0 on every field.", $"{name} нельзя использовать для этой награды. Начальное значение на каждом поле должно быть равно 0.")
                        : T($"{name} is already in use. A nonzero value skips this reward. Receiving the card sets {name} to 1.", $"{name} уже используется. При ненулевом значении награда пропускается. Получение карты запишет 1 в {name}.");
                    string fields = string.Join(Environment.NewLine, declarations.Select(item => T($"{item.Field} · initial value {item.Variable.Initial}", $"{item.Field} · начальное значение {item.Variable.Initial}")));
                    description = string.Join(Environment.NewLine, new[] { warning, fields, summary, locations }.Where(line => line.Length > 0));
                }
            }
            if (description != preview.Text)
            {
                preview.Text = description;
                confirm.IsChecked = false;
            }
            preview.IsVisible = description.Length > 0;
            confirm.IsVisible = preview.IsVisible && !nonzero;
            return (existing, nonzero);
        }

        string Compose()
        {
            if (card.SelectedIndex < 0)
            {
                throw new ArgumentException(T("Choose a card.", "Выберите карту."));
            }
            FieldScriptVariableDeclaration? receipt = null;
            bool declare = false;
            if (once.IsChecked == true)
            {
                string name = key.Text?.Trim() ?? "";
                if (!FieldScriptVariableState.ValidName(name))
                {
                    throw new ArgumentException(T("Supply a valid world flag name.", "Укажите допустимое имя переменной мира."));
                }
                // Nested action forms can declare variables while the reward form is open.
                package = Project.Quests.WithDrafts(documents.Values.Prepend(selected));
                var review = ReviewFlag();
                if (review.Nonzero)
                {
                    key.BringIntoView();
                    throw new ArgumentException(T("Choose a flag initially set to zero.", "Выберите переменную с начальным значением 0."));
                }
                if (confirm.IsVisible && confirm.IsChecked != true)
                {
                    confirm.BringIntoView();
                    throw new ArgumentException(T("Confirm reuse or enter a new flag name.", "Подтвердите повторное использование или укажите новое имя."));
                }
                receipt = review.Existing ?? new(name, FieldScriptVariableScope.Global) { States = new Dictionary<int, string> { [0] = T("Pending", "Ожидает"), [1] = T("Received", "Получено") } };
                declare = !selected.Patch.Variables.Contains(receipt);
            }
            string block = EditorQuest.Card(card.SelectedIndex, receipt, success.Text ?? "", failure.Text ?? "");
            if (declare)
            {
                _ = EditorSceneActions.Parse(block);
                selected.Declare(receipt!);
            }
            return block;
        }
    }

    private static bool AddBlock(TextBox body, TextBlock error, Func<string> compose)
    {
        try
        {
            string block = compose();
            _ = EditorSceneActions.Parse(block);
            InsertSceneBlock(body, block);
            return true;
        }
        catch (Exception exception) when (exception is InvalidDataException or ArgumentException or OverflowException)
        {
            error.Text = exception.Message;
            return false;
        }
    }
}
