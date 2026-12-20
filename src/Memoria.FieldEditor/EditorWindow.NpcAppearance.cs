using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Memoria.FF8;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Mods;
using Memoria.FF8.Platform.FieldEditing;

namespace Memoria.FieldEditor;

internal sealed partial class EditorWindow
{
    private sealed class NpcAppearancePicker : IAsyncDisposable
    {
        private sealed record SourceActor(string Label, FieldScriptActorModel Model)
        {
            public override string ToString() => Label;
        }

        private sealed record ModelItem(int Id, FieldModel Model, PresentationClip[] Clips, WriteableBitmap? Thumbnail);

        private readonly EditorWindow owner;
        private readonly EditorDocument selected;
        private readonly FieldChoice[] fields;
        private readonly TextBox fieldSearch = new() { Name = "NpcFieldSearch" };
        private readonly ComboBox donor = new() { Name = "NpcField", HorizontalAlignment = HorizontalAlignment.Stretch, MaxDropDownHeight = 250 };
        private readonly TextBox modelSearch = new() { Name = "NpcModelSearch" };
        private readonly ListBox models = new() { Name = "NpcModel", Height = 225 };
        private readonly ComboBox copy = new() { Name = "NpcCopyAppearance", HorizontalAlignment = HorizontalAlignment.Stretch };
        private readonly ComboBox idle = new() { Name = "NpcIdle", Width = 152 };
        private readonly ComboBox walk = new() { Name = "NpcWalk", Width = 152 };
        private readonly ComboBox run = new() { Name = "NpcRun", Width = 152 };
        private readonly ComboBox role = new() { Name = "NpcPreviewClip", Width = 116 };
        private readonly CheckBox play = new() { Name = "NpcAnimate", IsChecked = true };
        private readonly Image preview = new() { Name = "NpcPreview", Width = 292, Height = 219 };
        private readonly TextBlock message = Copy("", Accent);
        private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1d / 15) };
        private readonly Stopwatch clock = new();
        private readonly ModelPreviewCamera camera = new();
        private readonly WriteableBitmap frame = CreateBitmap(292, 219);
        private ModelItem[] available = [];
        private FieldChoice? chosenField;
        private ModelItem? chosenModel;
        private FieldScriptActorModel? requested;
        private Task loading = Task.CompletedTask;
        private int revision;
        private bool updating;

        public NpcAppearancePicker(EditorWindow owner, EditorDocument selected, FieldScriptActorModel? original)
        {
            this.owner = owner;
            this.selected = selected;
            requested = original;
            fields = owner.fieldCatalog.Any(field => field.Id == selected.Field.Id) ? owner.fieldCatalog.ToArray() : [new(selected.Field.Id, selected.Field.Name, null), .. owner.fieldCatalog];
            fieldSearch.Watermark = T("Search by field name or ID", "Поиск по названию или ID поля");
            modelSearch.Watermark = T("Model name or number", "Имя или номер модели");
            donor.ItemsSource = fields;
            donor.SelectedItem = fields.FirstOrDefault(field => field.Id == (original?.FieldId ?? selected.Field.Id));
            copy.PlaceholderText = T("Copy appearance from an actor…", "Скопировать внешность актёра…");
            copy.ItemsSource = SourceActors().ToArray();
            copy.IsEnabled = copy.ItemCount != 0;
            models.ItemTemplate = new FuncDataTemplate<ModelItem>((item, _) => item is null ? null : Row(new Image { Width = 76, Height = 57, Source = item.Thumbnail },
                new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { Copy($"{item.Id} · {item.Model.Name}"), Copy($"{T("Clips", "Анимации")} · {item.Clips.Length}") } }));
            role.ItemsSource = new[] { T("Idle", "Покой"), T("Walk", "Шаг"), T("Run", "Бег") };
            role.SelectedIndex = 0;
            play.Content = T("Play", "Играть");
            Slider angle = new() { Minimum = -180, Maximum = 180, Value = 20, Width = 164 };
            camera.SetView((float)angle.Value * MathF.PI / 180, 0.13f);
            angle.ValueChanged += (_, _) =>
            {
                camera.SetView((float)angle.Value * MathF.PI / 180, 0.13f);
                Render();
            };
            timer.Tick += (_, _) => Render();
            play.IsCheckedChanged += (_, _) => SetPlayback();
            role.SelectionChanged += (_, _) => Restart();
            ComboBox[] slots = [idle, walk, run];
            foreach (ComboBox slot in slots)
            {
                slot.SelectionChanged += (_, _) =>
                {
                    if (!updating && slot.SelectedIndex >= 0)
                    {
                        role.SelectedIndex = Array.IndexOf(slots, slot);
                        Restart();
                    }
                };
            }
            fieldSearch.TextChanging += (_, _) =>
            {
                if (updating)
                {
                    return;
                }
                string query = fieldSearch.Text?.Trim() ?? "";
                FieldChoice[] matches = fields.Where(field => field.Matches(query)).ToArray();
                FieldChoice? exact = matches.FirstOrDefault(field => field.Id.ToString(CultureInfo.InvariantCulture) == query);
                updating = true;
                EditorSelection.ShowMatches(donor, matches, exact?.Id ?? chosenField?.Id, field => field.Id);
                updating = false;
                if (exact is not null && exact != chosenField)
                {
                    SelectField(null, debounce: true);
                }
                else
                {
                    RefreshSelection();
                }
            };
            donor.SelectionChanged += (_, _) =>
            {
                if (!updating)
                {
                    SelectField(null);
                }
            };
            copy.SelectionChanged += (_, _) =>
            {
                if (copy.SelectedItem is SourceActor actor)
                {
                    updating = true;
                    fieldSearch.Text = "";
                    donor.ItemsSource = fields;
                    donor.SelectedItem = fields.FirstOrDefault(field => field.Id == (actor.Model.FieldId ?? selected.Field.Id));
                    copy.SelectedItem = null;
                    updating = false;
                    SelectField(actor.Model);
                }
            };
            modelSearch.TextChanging += (_, _) =>
            {
                if (!updating)
                {
                    FilterModels(chosenModel?.Id);
                    RefreshSelection();
                }
            };
            models.SelectionChanged += (_, _) =>
            {
                if (!updating)
                {
                    SelectModel(models.SelectedItem as ModelItem);
                }
            };
            StackPanel catalog = new() { Width = 328, Spacing = 6, Children = { fieldSearch, donor, modelSearch, models } };
            StackPanel animation = new() { Width = 292, Spacing = 6, Children = { copy, preview, Row(Copy(T("Rotation", "Поворот")), angle), Row(role, play) } };
            View = EditorDialogs.FormColumn(Row(catalog, animation),
                Row(Labeled(T("Idle clip", "Покой"), idle), Labeled(T("Walk clip", "Шаг"), walk), Labeled(T("Run clip", "Бег"), run)), message);
            View.Width = 635;
            View.DetachedFromVisualTree += (_, _) => timer.Stop();
        }

        public StackPanel View { get; }

        private string T(string english, string russian) => owner.T(english, russian);

        public Task InitializeAsync()
        {
            SelectField(requested);
            return loading;
        }

        public FieldScriptActorModel ReadModel()
        {
            if (donor.SelectedItem is not FieldChoice field || models.SelectedItem is not ModelItem model || idle.SelectedItem is not PresentationClip standing || walk.SelectedItem is not PresentationClip walking || run.SelectedItem is not PresentationClip running)
            {
                throw new InvalidDataException(T("Choose a field model and three playable clips.", "Выберите модель поля и три доступные анимации."));
            }
            return new()
            {
                FieldId = field.Id == selected.Field.Id ? null : field.Id,
                ModelId = model.Id,
                IdleAnimation = standing.Id,
                WalkAnimation = walking.Id,
                RunAnimation = running.Id,
                VisualAsset = requested?.ModelId == model.Id ? requested.VisualAsset : null
            };
        }

        private IEnumerable<SourceActor> SourceActors()
        {
            foreach (FieldScriptActor actor in selected.Npcs)
            {
                if (actor.Model is { } model)
                {
                    yield return new($"{actor.DisplayName ?? actor.Name} · {actor.Name}", model);
                }
            }
            HashSet<int> live = [];
            foreach (FieldEditorActor actor in owner.inspected?.Actors ?? [])
            {
                if (actor.Package is not null || !actor.Active || actor.ModelId is < 0 or >= ushort.MaxValue)
                {
                    continue;
                }
                FieldActorPatch? patch = selected.Presentation.Actor(actor.ObjectId);
                if (patch?.BattleEnemyId is not null)
                {
                    continue;
                }
                FieldScriptActorModel model = patch is null
                    ? new() { ModelId = actor.ModelId, IdleAnimation = actor.IdleAnimation ?? actor.AnimationId, WalkAnimation = actor.WalkAnimation ?? 1, RunAnimation = actor.RunAnimation ?? 2 }
                    : new() { FieldId = patch.Model.FieldId, ModelId = patch.Model.ModelId, IdleAnimation = patch.AnimationId, WalkAnimation = patch.AnimationId, RunAnimation = patch.AnimationId };
                live.Add(actor.ObjectId);
                yield return new($"{selected.Field.ObjectName(actor.ObjectId, owner.text)} · {actor.ObjectId}", model);
            }
            foreach (IGrouping<int, EditorSite> actor in selected.Field.Sites.Where(site => site.Kind == EditorSiteKind.Model && !live.Contains(site.ObjectId) && selected.Field.Handlers[site.ScriptPointer].Slot == 0).GroupBy(site => site.ObjectId))
            {
                if (actor.Select(selected.Parameter).Distinct().ToArray() is [int slot] && slot is >= 0 and < ushort.MaxValue)
                {
                    string label = $"{selected.Field.ObjectName(actor.Key, owner.text)} · {actor.Key} · {T("Initial model", "Начальная модель")}";
                    yield return new(label, new() { ModelId = slot, WalkAnimation = 1, RunAnimation = 2 });
                }
            }
        }

        private void SelectField(FieldScriptActorModel? wanted, bool debounce = false)
        {
            chosenField = donor.SelectedItem as FieldChoice;
            requested = wanted;
            updating = true;
            modelSearch.Text = "";
            ClearModels();
            updating = false;
            SelectModel(null);
            message.Text = T("Loading field models…", "Загружаем модели поля…");
            loading = LoadAsync(loading, ++revision, chosenField, debounce);
        }

        private async Task LoadAsync(Task previous, int version, FieldChoice? field, bool debounce)
        {
            try
            {
                await Task.WhenAll(previous, debounce ? Task.Delay(180, owner.lifetime.Token) : Task.CompletedTask);
                if (version != revision)
                {
                    return;
                }
                if (field is null || owner.assets is not { } assets)
                {
                    message.Text = T("Choose an available field.", "Выберите доступное поле.");
                    return;
                }
                var loaded = await Task.Run(() =>
                {
                    IReadOnlyList<FieldModel> source = assets.LoadField(field.Id).Models;
                    return source.Select((model, id) =>
                    {
                        PresentationClip[] clips = model.Animations.Take(byte.MaxValue + 1).Select((animation, slot) => (animation.Frames.Count, slot)).Where(item => item.Count > 0)
                            .Select(item => new PresentationClip(item.slot, $"{item.slot} · {item.Count} {T("frames", "кадр.")}")).ToArray();
                        return (id, model, clips, thumbnail: clips.Length > 0 ? Thumbnail(model, clips[0].Id) : null);
                    }).Where(item => item.clips.Length > 0).ToArray();
                }, owner.lifetime.Token);
                if (version == revision)
                {
                    available = loaded.Select(item => new ModelItem(item.id, item.model, item.clips, item.thumbnail is { } pixels ? Fill(CreateBitmap(96, 72), pixels) : null)).ToArray();
                    ModelItem? initial = requested is null ? available.FirstOrDefault() : available.FirstOrDefault(item => item.Id == requested.ModelId);
                    FilterModels(initial?.Id);
                    SelectModel(initial);
                }
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException or ArgumentException or NotSupportedException or InvalidOperationException or OverflowException)
            {
                if (version == revision)
                {
                    message.Text = exception.Message;
                }
            }
            catch (OperationCanceledException) when (owner.lifetime.IsCancellationRequested)
            {
            }
        }

        private void FilterModels(int? selectedId)
        {
            string query = modelSearch.Text?.Trim() ?? "";
            ModelItem[] matches = available.Where(item => item.Model.Name.Contains(query, StringComparison.OrdinalIgnoreCase) || item.Id.ToString(CultureInfo.InvariantCulture) == query).ToArray();
            updating = true;
            EditorSelection.ShowMatches(models, matches, selectedId, item => item.Id);
            updating = false;
        }

        private void SelectModel(ModelItem? model)
        {
            chosenModel = model;
            PresentationClip[] clips = model?.Clips ?? [];
            FieldScriptActorModel? source = requested?.ModelId == model?.Id ? requested : null;
            updating = true;
            Choose(idle, source?.IdleAnimation ?? 0);
            Choose(walk, source?.WalkAnimation ?? 1);
            Choose(run, source?.RunAnimation ?? 2);
            updating = false;
            role.SelectedIndex = 0;
            clock.Reset();
            RefreshSelection();

            void Choose(ComboBox picker, int slot)
            {
                picker.ItemsSource = clips;
                picker.SelectedItem = clips.FirstOrDefault(clip => clip.Id == slot) ?? (source is null ? clips.FirstOrDefault() : null);
            }
        }

        private void RefreshSelection()
        {
            bool fieldVisible = donor.SelectedItem is not null;
            models.IsEnabled = fieldVisible;
            modelSearch.IsEnabled = fieldVisible;
            bool modelVisible = fieldVisible && models.SelectedItem is not null;
            idle.IsEnabled = modelVisible;
            walk.IsEnabled = modelVisible;
            run.IsEnabled = modelVisible;
            message.Text = !fieldVisible ? T("Choose a field or clear the field filter.", "Выберите поле или очистите поиск поля.")
                : !modelVisible ? T("Choose a playable model or clear the model filter.", "Выберите модель с анимациями или очистите поиск модели.")
                : "";
            SetPlayback();
            Render();
        }

        private void Restart()
        {
            clock.Reset();
            SetPlayback();
            Render();
        }

        private void SetPlayback()
        {
            if (play.IsChecked == true && donor.SelectedItem is not null && models.SelectedItem is not null)
            {
                clock.Start();
                timer.Start();
            }
            else
            {
                clock.Stop();
                timer.Stop();
            }
        }

        private void Render()
        {
            ComboBox clip = role.SelectedIndex switch { 1 => walk, 2 => run, _ => idle };
            if (donor.SelectedItem is null || models.SelectedItem is not ModelItem item || clip.SelectedItem is not PresentationClip animation)
            {
                preview.Source = null;
                return;
            }
            try
            {
                preview.Source = Fill(frame, Draw(item.Model, animation.Id, camera, (float)clock.Elapsed.TotalSeconds, 292, 219));
                preview.InvalidateVisual();
            }
            catch (Exception exception) when (exception is InvalidDataException or ArgumentException or NotSupportedException or InvalidOperationException or OverflowException)
            {
                preview.Source = null;
                timer.Stop();
                message.Text = exception.Message;
            }
        }

        private static byte[]? Thumbnail(FieldModel model, int clip)
        {
            try
            {
                return Draw(model, clip, new(), 0, 96, 72);
            }
            catch (Exception exception) when (exception is InvalidDataException or ArgumentException or NotSupportedException or InvalidOperationException or OverflowException)
            {
                // A failed thumbnail leaves the entry selectable with diagnostics in its full preview.
                return null;
            }
        }

        private static byte[] Draw(FieldModel model, int slot, ModelPreviewCamera camera, float seconds, int width, int height)
        {
            float phase = seconds * ModelExchange.FramesPerSecond % model.Animations[slot].Frames.Count;
            return ModelPreviewRenderer.RenderFieldActor(null, model, camera, ModelPreviewRenderer.FieldPreviewActor(slot, phase), ModelPreviewRenderer.Measure(model, slot), width, height);
        }

        private static WriteableBitmap CreateBitmap(int width, int height) => new(new PixelSize(width, height), new Vector(96, 96), PixelFormat.Rgba8888, AlphaFormat.Opaque);

        private static WriteableBitmap Fill(WriteableBitmap bitmap, byte[] rgba)
        {
            using ILockedFramebuffer target = bitmap.Lock();
            int stride = target.Size.Width * 4;
            for (int y = 0; y < target.Size.Height; y++)
            {
                Marshal.Copy(rgba, y * stride, target.Address + y * target.RowBytes, stride);
            }
            return bitmap;
        }

        private void ClearModels()
        {
            timer.Stop();
            models.ItemsSource = null;
            foreach (ModelItem item in available)
            {
                item.Thumbnail?.Dispose();
            }
            available = [];
        }

        public async ValueTask DisposeAsync()
        {
            ++revision;
            await loading;
            ClearModels();
            preview.Source = null;
            frame.Dispose();
        }
    }
}
