using System.Globalization;
using Avalonia.Controls;
using Memoria.FF8.Platform.FieldEditing;
using Memoria.FF8.Runtime;

namespace Memoria.FieldEditor;

internal sealed partial class EditorWindow
{
    private sealed record PartyChoice(int? Id, string Name)
    {
        public override string ToString() => Name;
    }

    private EditorTestProfile? ActiveProfile { get; set; }

    private string? profileLoadError;
    private bool CanEditProfiles => profileLoadError is null;

    private void LoadProfiles()
    {
        try
        {
            profiles = profileStore.Load();
            profileLoadError = null;
        }
        catch (InvalidDataException exception)
        {
            profiles = [];
            profileLoadError = T("Test profile editing is disabled. Repair the file and reopen the editor. ", "Изменение тестовых профилей отключено. Исправьте файл и откройте редактор заново. ") + exception.Message;
        }
        RefreshProfiles();
    }

    private void RefreshProfiles(Guid? selected = null)
    {
        EditorTestProfile[] known = [new(Guid.Empty, T("Default field entry", "Обычный вход в поле")), .. profiles];
        ActiveProfile = profiles.FirstOrDefault(profile => profile.Id == selected);
        testProfilesMenu.Items.Clear();
        foreach (EditorTestProfile profile in known)
        {
            MenuItem choice = new() { Header = profile == (ActiveProfile ?? known[0]) ? $"✓ {profile.Name}" : profile.Name };
            choice.Click += (_, _) => WhenReady(() => SelectProfileAsync(profile));
            testProfilesMenu.Items.Add(choice);
        }
        testProfilesMenu.Items.Add(new Separator());
        MenuItem languageMenu = new() { Header = T("Test dialogue language", "Язык реплик в тесте") };
        (string? Code, string Name)[] languages =
        [
            (null, T("Game language", "Язык игры")), ("en", "English"), ("ru", "Русский"), ("fr", "Français"),
            ("de", "Deutsch"), ("es", "Español"), ("it", "Italiano"), ("ja", "日本語")
        ];
        foreach (var (language, name) in languages)
        {
            MenuItem option = new() { Header = language == testContentLanguage ? $"✓ {name}" : name };
            option.Click += (_, _) =>
            {
                testContentLanguage = language;
                RefreshProfiles(ActiveProfile?.Id);
            };
            languageMenu.Items.Add(option);
        }
        testProfilesMenu.Items.Add(languageMenu);
        MenuItem profilesAction = new() { Header = T("Manage profiles…", "Управление профилями…"), IsEnabled = CanEditProfiles };
        profilesAction.Click += (_, _) => WhenReady(ProfileMenuAsync);
        testProfilesMenu.Items.Add(profilesAction);
        ToolTip.SetTip(testOptions, profileLoadError ?? ActiveProfile?.Name ?? known[0].Name);
        if (profileLoadError is not null)
        {
            ReportError(profileLoadError);
        }
    }

    private async Task SelectProfileAsync(EditorTestProfile profile)
    {
        if (profile.FieldId is int target && document?.Field.Id != target)
        {
            await SwitchFieldAsync(target, profile.Id);
            return;
        }
        RefreshProfiles(profile.Id);
        if (document is not null)
        {
            await StartPreviewAsync();
        }
    }

    private async Task ProfileMenuAsync()
    {
        if (profileLoadError is not null)
        {
            ReportError(profileLoadError);
            return;
        }
        EditorTestProfile? current = ActiveProfile;
        ComboBox action = new() { ItemsSource = current is null ? new[] { T("New profile", "Новый профиль") } : new[] { T("New profile", "Новый профиль"), T("Edit selected profile", "Изменить текущий профиль"), T("Clone selected profile", "Копировать текущий профиль") }, SelectedIndex = 0 };
        if (!await EditorDialogs.FormAsync(this, text, T("Test profiles", "Тестовые профили"), EditorDialogs.FormColumn(action), () => true))
        {
            return;
        }
        bool clone = action.SelectedIndex == 2;
        EditorTestProfile? basis = action.SelectedIndex == 0 ? null : current;
        EditorTestProfile? saved = await EditProfileAsync(basis, clone);
        if (saved is not null)
        {
            await SelectProfileAsync(saved);
        }
    }

    private async Task<EditorTestProfile?> EditProfileAsync(EditorTestProfile? existing, bool clone = false, IReadOnlyList<EditorDependency>? dependencies = null)
    {
        if (profileLoadError is not null)
        {
            ReportError(profileLoadError);
            return null;
        }
        FieldEditorTestState? initial = existing?.State;
        TextBox name = new() { Text = existing is null ? "" : clone ? existing.Name + T(" copy", " — копия") : existing.Name };
        string? snapshotPath = existing?.SnapshotPath;
        FieldEditorSaveEntry? selectedSave = null;
        int? targetField = document?.Field.Id ?? existing?.FieldId;
        TextBlock snapshot = Copy(StartingSaveLabel());
        snapshot.MaxWidth = 420;
        TextBlock error = Copy("", Accent);
        CheckBox fresh = new() { Content = T("Enter the selected field from the save's progress", "Войти в выбранное поле с прогрессом сохранения"), IsChecked = existing?.FreshEntry == true };
        Button chooseSave = new() { Content = T("Choose from save bank…", "Выбрать из банка сохранений…") };
        Button clearSave = new() { Content = T("Clear", "Очистить"), IsEnabled = snapshotPath is not null };
        chooseSave.Click += async (_, _) =>
        {
            if (TopLevel.GetTopLevel(chooseSave) is Window window && await PickStartingSaveAsync(window, snapshotPath, ReadStartingSaveBanksAsync) is { } choice)
            {
                selectedSave = choice;
                snapshotPath = choice.Path;
                if (RequiresFreshEntry(choice, targetField))
                {
                    fresh.IsChecked = true;
                }
                RefreshSelectedSave();
            }
        };
        clearSave.Click += (_, _) =>
        {
            snapshotPath = null;
            selectedSave = null;
            fresh.IsChecked = false;
            RefreshSelectedSave();
        };
        TextBox story = Box(initial?.Story);
        ComboBox[] party = PartySlots(initial?.Party);
        StackPanel partyView = Row(party.Select((slot, index) => Labeled($"{T("Slot", "Слот")} {index + 1}", slot)).Cast<Control>().ToArray());
        TextBox bytes = new() { Text = FormatMemory(initial?.Bytes), Watermark = T("address=value, …", "адрес=значение, …") };
        TextBox words = new() { Text = FormatMemory(initial?.Words), Watermark = T("address=value, …", "адрес=значение, …") };
        TextBox dwords = new() { Text = FormatMemory(initial?.Dwords), Watermark = T("address=value, …", "адрес=значение, …") };
        TextBox globals = new() { Text = FormatNamed(initial?.NamedVariables, false), Watermark = T("package:name=value, …", "пакет:имя=значение, …") };
        TextBox locals = new() { Text = FormatNamed(initial?.NamedVariables, true), Watermark = globals.Watermark };
        TextBox triangle = Box(initial?.Spawn?.Triangle);
        TextBox x = Box(initial?.Spawn is { } spawn ? checked((int)spawn.Position.X) : null);
        TextBox y = Box(initial?.Spawn is { } spawnY ? checked((int)spawnY.Position.Y) : null);
        TextBox z = Box(initial?.Spawn is { } spawnZ ? checked((int)spawnZ.Position.Z) : null);
        TextBox direction = Box(initial?.Spawn?.Direction);
        StackPanel form = EditorDialogs.FormColumn(Copy(T("Name", "Название")), name, Copy(T("Starting save (optional)", "Начальное сохранение (необязательно)")), snapshot, Row(chooseSave, clearSave), fresh, Copy(T("Story stage", "Этап сюжета")), story, Copy(T("Party (optional)", "Отряд (необязательно)")), partyView, Copy(T("Native bytes", "Нативные байты")), bytes, Copy(T("Native words", "Нативные слова")), words, Copy(T("Native double words", "Нативные двойные слова")), dwords, Copy(T("World variables of a mod", "Переменные мира мода")), globals, Copy(T("Field variables of a mod", "Переменные поля мода")), locals, Copy(T("Spawn triangle and position (optional)", "Треугольник и позиция входа (необязательно)")), Row(Labeled(T("Triangle", "Треугольник"), triangle), Labeled("X", x), Labeled("Y", y), Labeled("Z", z), Labeled(T("Direction", "Направление"), direction)), error);
        if (dependencies?.Count > 0)
        {
            form.Children.Insert(0, Copy(DependencyLabel(dependencies), Accent));
        }
        EditorTestProfile? result = null;
        bool accepted = await EditorDialogs.FormAsync(this, text, T("Test profile", "Тестовый профиль"), form, () =>
        {
            try
            {
                string label = name.Text?.Trim() ?? "";
                if (label.Length == 0)
                {
                    throw new ArgumentException(T("Enter a profile name.", "Введите имя профиля."));
                }
                string? file = snapshotPath is null ? null : Path.GetFullPath(snapshotPath);
                if (file is not null && !File.Exists(file))
                {
                    throw new FileNotFoundException(T("The starting save does not exist.", "Начальное сохранение не найдено."), file);
                }
                if (selectedSave is { } save && fresh.IsChecked != true && RequiresFreshEntry(save, targetField))
                {
                    throw new ArgumentException(T("Enter the selected field from this save's progress to use a save from another field or the world map.", "Для сохранения из другого поля или с карты мира включите вход в выбранное поле с прогрессом сохранения."));
                }
                int[]? members = ReadParty(party);
                FieldEditorSpawn? placement = ReadPlacement(triangle, x, y, z, direction);
                FieldEditorNamedVariable[] variables = [.. ReadNamed(globals.Text, false), .. ReadNamed(locals.Text, true)];
                FieldEditorTestState state = new(OptionalInt(story.Text, 0, ushort.MaxValue), members, ReadMemory(bytes.Text, 0, byte.MaxValue), ReadMemory(words.Text, 0, ushort.MaxValue), placement, ReadMemory(dwords.Text, int.MinValue, int.MaxValue), variables.Length == 0 ? null : variables);
                bool edited = state is { Story: not null } or { Party: not null } or { Bytes: not null } or { Words: not null } or { Spawn: not null } or { Dwords: not null } or { NamedVariables: not null };
                if (file is not null && fresh.IsChecked != true && edited)
                {
                    throw new ArgumentException(T("Choose fresh field entry to change the starting conditions of a saved world.", "Выберите вход в поле заново, чтобы изменить начальные условия сохранённого мира."));
                }
                result = new(existing is null || clone ? Guid.NewGuid() : existing.Id, label, targetField, file, edited ? state : null, fresh.IsChecked == true);
                profiles = profileStore.Save(result, clone ? null : existing);
                return true;
            }
            catch (Exception exception) when (exception is ArgumentException or IOException or InvalidDataException or UnauthorizedAccessException or FormatException or OverflowException)
            {
                error.Text = exception.Message;
                return false;
            }
        });
        return accepted ? result : null;

        string StartingSaveLabel() => selectedSave is { } save ? DescribeSave(save) : snapshotPath is null ? T("No starting save", "Без начального сохранения") : Path.GetFileName(snapshotPath);

        void RefreshSelectedSave()
        {
            snapshot.Text = StartingSaveLabel();
            clearSave.IsEnabled = snapshotPath is not null;
            error.Text = "";
        }

        static TextBox Box(int? value) => new() { Text = value?.ToString(CultureInfo.InvariantCulture) ?? "", MinWidth = 58 };
    }

    private string DependencyLabel(IReadOnlyList<EditorDependency> dependencies)
    {
        return string.Join(Environment.NewLine, dependencies.Select(dependency => dependency.Source switch
        {
            "party" => dependency.Address < 0 ? T("Party is selected dynamically.", "Отряд читается по вычисляемому ID.") : $"{T("Party membership or slot", "Членство в отряде или слот")} {dependency.Address}",
            "dynamic-party" => T("Handler selects a party slot at runtime.", "Обработчик выбирает слот отряда при выполнении."),
            "dynamic-request" => T("A script request has a dynamically selected handler.", "Один из запросов выбирает обработчик при выполнении."),
            _ when dependency.Address == 256 && dependency.Width == 2 => T("Story stage", "Этап сюжета"),
            _ => $"{T("Native memory", "Нативная память")} {dependency.Address} · {dependency.Width} {T("byte(s)", "байт")}"
        }));
    }

    private static string FormatMemory(IReadOnlyDictionary<int, int>? values) => values is null ? "" : string.Join(", ", values.Select(pair => $"{pair.Key}={pair.Value}"));

    private static string FormatNamed(IEnumerable<FieldEditorNamedVariable>? values, bool local) => values is null ? "" : string.Join(", ", values.Where(value => value.FieldLocal == local).Select(value => $"{value.Package}:{value.Name}={value.Value}"));

    private IEnumerable<FieldEditorNamedVariable> ReadNamed(string? input, bool local)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            yield break;
        }
        HashSet<(string Package, string Name)> used = [];
        foreach (string assignment in input.Split([',', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string[] parts = assignment.Split('=', StringSplitOptions.TrimEntries);
            if (parts.Length != 2 || OptionalInt(parts[1], int.MinValue, int.MaxValue) is not int value)
            {
                throw new ArgumentException($"Expected package:name=value for a named variable: {assignment}");
            }
            string[] identity = parts[0].Split(':', StringSplitOptions.TrimEntries);
            string package = identity.Length == 2 ? identity[0] : mod?.Id ?? "editor-draft";
            string name = identity[^1];
            if (identity.Length > 2 || !FieldScriptVariableState.ValidName(name) || !FieldScriptVariableState.ValidPackage(package) || !used.Add((package, name)))
            {
                throw new ArgumentException($"Expected a unique named variable: {assignment}");
            }
            yield return new(package, name, value, local);
        }
    }

    private static int? OptionalInt(string? text, int min, int max)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }
        if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int number) || number < min || number > max)
        {
            throw new ArgumentException($"Expected an integer between {min} and {max}: {text}");
        }
        return number;
    }

    private ComboBox[] PartySlots(int[]? party)
    {
        string[] russian = ["Скволл", "Зелл", "Ирвин", "Квистис", "Риноа", "Сельфи", "Сейфер", "Эдея"];
        PartyChoice[] choices = [new(null, T("Empty", "Пусто")), .. Enumerable.Range(0, 8).Select(id => new PartyChoice(id, T(GameNames.DefaultName(GameNames.CharacterSubject(id)), russian[id])))];
        return Enumerable.Range(0, 3).Select(index => new ComboBox { ItemsSource = choices, MinWidth = 105, SelectedItem = choices.First(option => option.Id == (party is not null && index < party.Length ? party[index] : null)) }).ToArray();
    }

    private int[]? ReadParty(IReadOnlyList<ComboBox> slots)
    {
        int?[] choices = slots.Select(slot => (slot.SelectedItem as PartyChoice)?.Id).ToArray();
        int[] values = choices.OfType<int>().ToArray();
        if (values.Length == 0)
        {
            return null;
        }
        if (choices.Take(values.Length).Any(choice => choice is null) || values.Length != values.Distinct().Count())
        {
            throw new ArgumentException(T("Choose distinct party members starting from slot 1.", "Выберите разных персонажей, начиная со слота 1."));
        }
        return values;
    }

    private static IReadOnlyDictionary<int, int>? ReadMemory(string? text, int min, int max)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }
        Dictionary<int, int> values = [];
        foreach (string assignment in text.Split([',', '\r', '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            string[] parts = assignment.Split('=', StringSplitOptions.TrimEntries);
            if (parts.Length != 2 || OptionalInt(parts[0], 0, NativeEventMemory.MaximumAddress) is not int address || OptionalInt(parts[1], min, max) is not int value || !values.TryAdd(address, value))
            {
                throw new ArgumentException($"Expected unique memory assignments in address=value form: {assignment}");
            }
        }
        return values;
    }

    private static FieldEditorSpawn? ReadPlacement(TextBox triangle, TextBox x, TextBox y, TextBox z, TextBox direction)
    {
        if (new[] { triangle, x, y, z, direction }.All(box => string.IsNullOrWhiteSpace(box.Text)))
        {
            return null;
        }
        if (OptionalInt(triangle.Text, 0, ushort.MaxValue) is not int index || OptionalInt(x.Text, short.MinValue, short.MaxValue) is not int px || OptionalInt(y.Text, short.MinValue, short.MaxValue) is not int py || OptionalInt(z.Text, short.MinValue, short.MaxValue) is not int pz)
        {
            throw new ArgumentException("Provide a triangle and all three spawn coordinates.");
        }
        return new(index, new(px, py, pz), OptionalInt(direction.Text, 0, byte.MaxValue) ?? 0);
    }
}
