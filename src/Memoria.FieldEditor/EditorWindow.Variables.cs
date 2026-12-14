using System.Globalization;
using Avalonia.Controls;
using Memoria.FF8.Runtime;

namespace Memoria.FieldEditor;

internal sealed partial class EditorWindow
{
    private EditorQuest[] VariableDocuments(EditorDocument selected) => EditorQuest.ReadPackage(selected.Mod ?? mod, documents.Values.Prepend(selected)).ToArray();

    private async Task OpenSceneVariablesAsync(EditorDocument selected)
    {
        EnsureVisualEdit();
        StackPanel entries = new() { Spacing = 6 };
        Button add = Action(T("New variable…", "Новая переменная…"), () => Edit(null));
        Refresh();
        if (await selected.EditFormAsync(() => EditorDialogs.FormAsync(this, text, T("Variables", "Переменные"), EditorDialogs.FormColumn(add, entries), () => true)))
        {
            await DraftChangedAsync();
        }

        async Task Edit(FieldScriptVariableDeclaration? variable)
        {
            if (await EditDeclarationAsync((Window)TopLevel.GetTopLevel(entries)!, selected, variable))
            {
                Refresh();
            }
        }

        void Refresh()
        {
            entries.Children.Clear();
            EditorQuest[] package = VariableDocuments(selected);
            foreach (FieldScriptVariableDeclaration variable in selected.Patch.Variables)
            {
                entries.Children.Add(Action($"{VariableName(variable)} = {variable.Initial}", () => Edit(variable)));
                entries.Children.Add(VariableUses(selected, package, variable));
            }
        }
    }

    private Control VariableUses(EditorDocument selected, EditorQuest[] package, FieldScriptVariableDeclaration variable)
    {
        EditorVariableReference[] sites = package.Where(item => variable.Scope == FieldScriptVariableScope.Global || item.Patch.FieldId == selected.Field.Id).SelectMany(item => item.References(variable)).ToArray();
        int reads = sites.Count(site => !site.Write);
        string locations = string.Join(Environment.NewLine, sites.Select(site => $"{(site.Write ? T("Write", "Запись") : T("Read", "Чтение"))} · {site.Field} · {site.Location}"));
        return new Expander
        {
            Header = T($"Reads {reads} · writes {sites.Length - reads}", $"Чтение {reads} · запись {sites.Length - reads}"),
            Content = Copy(locations),
            IsEnabled = sites.Length > 0,
            MaxWidth = 580
        };
    }

    private async Task<bool> EditDeclarationAsync(Window owner, EditorDocument selected, FieldScriptVariableDeclaration? existing)
    {
        EditorQuest[] package = VariableDocuments(selected);
        TextBox name = new() { Name = "VariableName", Text = existing?.Name ?? "", IsReadOnly = existing is not null };
        ComboBox scope = new() { Name = "VariableScope", ItemsSource = new[] { T("Field instance", "Экземпляр поля"), T("World", "Мир") }, SelectedIndex = existing?.Scope == FieldScriptVariableScope.Global ? 1 : 0, IsEnabled = existing is null };
        TextBox initial = IntegerBox(existing?.Initial ?? 0);
        initial.Name = "VariableInitial";
        TextBlock lifetimeHint = Copy("");
        lifetimeHint.MaxWidth = 560;
        scope.SelectionChanged += (_, _) => Describe();
        Describe();
        TextBlock error = Copy("", Accent);
        StackPanel rows = new() { Spacing = 5 };
        List<(TextBox Number, TextBox Label)> states = [];
        StackPanel form = EditorDialogs.FormColumn(Labeled(T("Name", "Имя"), name), Labeled(T("Scope", "Область"), scope), lifetimeHint, Labeled(T("Initial value", "Начальное значение"), initial),
            Heading(T("Named states", "Именованные состояния")), rows, Action(T("Add state", "Добавить состояние"), () =>
            {
                int next = 0;
                while (states.Any(state => state.Number.Text == next.ToString(CultureInfo.InvariantCulture)))
                {
                    next++;
                }
                AddState(next, "");
                return Task.CompletedTask;
            }));
        if (existing is not null)
        {
            LoadStates(existing);
            form.Children.Add(VariableUses(selected, package, existing));
        }
        else
        {
            FieldScriptVariableDeclaration[] shared = package.SelectMany(item => item.Patch.Variables).Where(item => item.Scope == FieldScriptVariableScope.Global && !selected.Patch.Variables.Any(local => local.Scope == item.Scope && local.Name == item.Name)).DistinctBy(item => item.Name).ToArray();
            if (shared.Length > 0)
            {
                ComboBox reuse = new() { Name = "SharedWorldVariable", ItemsSource = shared.Select(item => item.Name).ToArray() };
                reuse.SelectionChanged += (_, _) =>
                {
                    if (reuse.SelectedIndex >= 0)
                    {
                        FieldScriptVariableDeclaration previous = shared[reuse.SelectedIndex];
                        name.Text = previous.Name;
                        scope.SelectedIndex = 1;
                        initial.Text = previous.Initial.ToString(CultureInfo.InvariantCulture);
                        LoadStates(previous);
                    }
                };
                form.Children.Insert(0, Labeled(T("Use a world variable from another field", "Использовать переменную мира с другого поля"), reuse));
            }
        }
        form.Children.Add(error);
        bool applied = await EditorDialogs.FormAsync(owner, text, T("Named variable", "Именованная переменная"), form, Commit);
        if (applied && owner == this)
        {
            await DraftChangedAsync();
        }
        return applied;

        void Describe()
        {
            lifetimeHint.Text = scope.SelectedIndex == 1
                ? T("Shared across fields in this mod and stored in the save. Declare the same name and initial value on each field that uses it.", "Общая для полей мода, хранится в сохранении. На каждом поле используйте одно имя и начальное значение.")
                : T("Local to this field instance. Entering the field again resets the value.", "Действует в этом экземпляре поля. При повторном входе возвращается начальное значение.");
        }

        void LoadStates(FieldScriptVariableDeclaration declaration)
        {
            states.Clear();
            rows.Children.Clear();
            if (declaration.States is { } labels)
            {
                foreach ((int value, string label) in labels.OrderBy(pair => pair.Key))
                {
                    AddState(value, label);
                }
            }
        }

        void AddState(int number, string label)
        {
            TextBox id = IntegerBox(number);
            id.Name = "StateValue";
            TextBox title = new() { Name = "StateName", Text = label, Watermark = T("Quest complete", "Квест завершён"), Width = 225, MaxLength = 120 };
            states.Add((id, title));
            StackPanel row = Row(id, title, Action(T("Set initial", "Начальное"), () =>
            {
                initial.Text = id.Text;
                return Task.CompletedTask;
            }));
            row.Children.Add(Action(T("Remove", "Убрать"), () =>
            {
                states.Remove((id, title));
                rows.Children.Remove(row);
                return Task.CompletedTask;
            }));
            rows.Children.Add(row);
        }

        bool Commit()
        {
            try
            {
                string key = name.Text?.Trim() ?? "";
                if (!FieldScriptVariableState.ValidName(key))
                {
                    throw new ArgumentException(T("Use up to 80 ASCII letters, digits or underscores starting with a letter.", "До 80 латинских букв, цифр или подчёркиваний. Начните с буквы."));
                }
                FieldScriptVariableScope kind = scope.SelectedIndex == 1 ? FieldScriptVariableScope.Global : FieldScriptVariableScope.Field;
                if (existing is null && selected.Patch.Variables.Any(entry => entry.Scope == kind && entry.Name == key))
                {
                    throw new ArgumentException(T("This variable already exists. Edit its declaration.", "Такая переменная уже существует. Измените её объявление."));
                }
                Dictionary<int, string> labels = [];
                foreach ((TextBox number, TextBox label) in states)
                {
                    string title = label.Text?.Trim() ?? "";
                    if (title.Length == 0 || labels.Values.Contains(title, StringComparer.OrdinalIgnoreCase) || !labels.TryAdd(RequiredInt(number.Text, -0x800000, 0x7FFFFF), title))
                    {
                        throw new ArgumentException(T("Give each state a unique name and number.", "Укажите уникальные имя и число для каждого состояния."));
                    }
                }
                FieldScriptVariableDeclaration variable = new(key, kind, RequiredInt(initial.Text, int.MinValue, int.MaxValue)) { States = labels.Count == 0 ? null : labels };
                variable.ValidateStates();
                if (kind == FieldScriptVariableScope.Global && package.Where(item => item.Patch.FieldId != selected.Field.Id).SelectMany(item => item.Patch.Variables).Any(item => item.Scope == kind && item.Name == key && item.Initial != variable.Initial))
                {
                    throw new ArgumentException(T("Another field declares a different initial value for this world variable.", "На другом поле указано иное начальное значение этой переменной мира."));
                }
                selected.Declare(variable);
                return true;
            }
            catch (Exception exception) when (exception is ArgumentException or InvalidDataException)
            {
                error.Text = exception.Message;
                return false;
            }
        }
    }

    private Control StatePicker(ComboBox variable, Func<FieldScriptVariableDeclaration?> current, TextBox value)
    {
        ComboBox states = new() { Name = "NamedState", MinWidth = 180, MaxWidth = 350 };
        bool updating = false;
        int[] values = [];
        states.SelectionChanged += (_, _) =>
        {
            if (!updating && states.SelectedIndex > 0)
            {
                value.Text = values[states.SelectedIndex - 1].ToString(CultureInfo.InvariantCulture);
            }
        };
        variable.SelectionChanged += (_, _) => Refresh();
        value.TextChanged += (_, _) => SelectNumber();
        Refresh();
        return Row(states, value);

        void Refresh()
        {
            updating = true;
            var labels = current()?.States?.OrderBy(pair => pair.Key).ToArray() ?? [];
            values = labels.Select(pair => pair.Key).ToArray();
            states.IsVisible = values.Length > 0;
            states.ItemsSource = labels.Select(pair => $"{pair.Value} · {pair.Key}").Prepend(T("Custom value", "Другое значение")).ToArray();
            SelectNumber();
        }

        void SelectNumber()
        {
            updating = true;
            states.SelectedIndex = int.TryParse(value.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int number) ? Array.IndexOf(values, number) + 1 : 0;
            updating = false;
        }
    }

    private sealed record VariableInput(StackPanel Form, Func<FieldScriptVariableDeclaration> Current, Func<int> Value, Func<bool> Validate);

    private VariableInput VariablePicker(EditorDocument selected, string title)
    {
        ComboBox variable = new() { Name = "SceneVariable", ItemsSource = selected.Patch.Variables.Select(VariableName).ToArray(), SelectedIndex = 0 };
        TextBox number = IntegerBox(0);
        TextBlock error = Copy("", Accent);
        Button create = Action(T("New variable…", "Новая переменная…"), async () =>
        {
            if (await EditDeclarationAsync((Window)TopLevel.GetTopLevel(variable)!, selected, null))
            {
                variable.ItemsSource = selected.Patch.Variables.Select(VariableName).ToArray();
                variable.SelectedIndex = selected.Patch.Variables.Count - 1;
            }
        });
        StackPanel form = EditorDialogs.FormColumn(Labeled(T("Variable", "Переменная"), Row(variable, create)), Labeled(title, StatePicker(variable, () => selected.Patch.Variables.ElementAtOrDefault(variable.SelectedIndex), number)), error);
        return new(form, () => selected.Patch.Variables[variable.SelectedIndex], Value, Validate);

        int Value() => RequiredInt(number.Text, -0x800000, 0x7FFFFF);

        bool Validate()
        {
            try
            {
                if (variable.SelectedIndex < 0)
                {
                    throw new ArgumentException(T("Choose or create a variable.", "Выберите или создайте переменную."));
                }
                _ = Value();
                return true;
            }
            catch (ArgumentException exception)
            {
                error.Text = exception.Message;
                return false;
            }
        }
    }
}
