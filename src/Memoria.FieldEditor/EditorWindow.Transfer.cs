using Avalonia.Controls;
using Memoria.FF8.Assets;
using Memoria.FF8.Platform.FieldEditing;

namespace Memoria.FieldEditor;

internal sealed partial class EditorWindow
{
    internal static FieldEditorSpawn? TransferPoint(FieldEditorTriangle triangle, FieldEditorGroundHit hit)
    {
        if (triangle.Locked || hit.Triangle != triangle.Id || triangle.Id is < 0 or > ushort.MaxValue)
        {
            return null;
        }
        // MAPJUMP3 takes integer coordinates. Rounding an edge hit may put it outside the selected floor.
        float x = MathF.Round(hit.Position.X);
        float y = MathF.Round(hit.Position.Y);
        FieldWalkmesh floor = new([new WalkmeshTriangle(Point(triangle.A), Point(triangle.B), Point(triangle.C), -1, -1, -1)]);
        if (!floor.TryPosition(x, y, out var location, out _) || !Valid(x) || !Valid(y) || !Valid(MathF.Round(location.Z)))
        {
            return null;
        }
        return new(triangle.Id, new(x, y, MathF.Round(location.Z)));

        static bool Valid(float value) => value is >= short.MinValue and <= short.MaxValue;
        static System.Numerics.Vector3 Point(FieldEditorPoint point) => new(point.X, point.Y, point.Z);
    }

    private Task ComposeTransferAsync(EditorDocument selected, TextBox body)
    {
        if (ActionInsertion(body.Text ?? "", body.CaretIndex).BeforeTransfer)
        {
            return ChooseAnswerDestinationAsync(selected, body);
        }
        return ChooseTransferAsync(selected, body, transfer => InsertSceneBlock(body, transfer));
    }

    private Task ChooseAnswerDestinationAsync(EditorDocument selected, TextBox body)
    {
        return ChooseTransferAsync(selected, body, transfer =>
        {
            body.Text = EditorChoiceExtension.SetDestination(body.Text ?? "", transfer);
            body.CaretIndex = body.Text.Length;
        });
    }

    private async Task ChooseTransferAsync(EditorDocument selected, TextBox body, Action<string> apply)
    {
        Window owner = (Window?)TopLevel.GetTopLevel(body) ?? this;
        if (gameDirectory is not { } installation || ResolveEngine() is not { } executable)
        {
            throw new InvalidOperationException(T("Open the editor from the launcher to preview a destination.", "Откройте редактор из лаунчера для просмотра поля назначения."));
        }
        TextBox filter = new() { Name = "TransferSearch", Watermark = T("Location name or field number", "Название локации или номер поля") };
        ListBox destinations = new() { Name = "TransferFields", Height = 220 };
        filter.TextChanged += (_, _) => Search();
        Search();
        if (!await EditorDialogs.FormAsync(owner, text, T("Choose a destination to preview", "Выберите поле для предпросмотра"), EditorDialogs.FormColumn(filter, destinations), () => destinations.SelectedItem is FieldChoice) || destinations.SelectedItem is not FieldChoice destination)
        {
            return;
        }

        using EditorViewport map = new() { Name = "TransferPreview", Width = 640, Height = 360, Tool = EditorViewportTool.Rotate };
        using CancellationTokenSource cancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        CancellationToken token = cancellation.Token;
        FieldEditorPlayHost? preview = null;
        FieldEditorScene? scene = null;
        FieldEditorSpawn? target = null;
        FieldEditorSpawn[] floors = [];
        ComboBox levels = new() { Name = "TransferLevel", Width = 355 };
        TextBox direction = IntegerBox(0);
        direction.Name = "TransferDirection";
        TextBlock hint = Copy(T("Opening the destination…", "Открываем поле назначения…"));
        TextBlock details = Copy("");
        TextBlock error = Copy("", Accent);
        StackPanel form = EditorDialogs.FormColumn(Heading(destination.ToString()), map, hint, details, Row(Labeled(T("Floor and coordinates", "Уровень и координаты"), levels), Labeled(T("Facing (0–255)", "Направление (0–255)"), direction)), error);
        form.Width = 650;
        string? staging = null;
        int revision = 0;
        map.InspectPointer += (x, y) => _ = PickAsync(x, y);
        levels.SelectionChanged += (_, _) => _ = ProjectAsync();
        map.RotatePointer += point =>
        {
            if (map.HeadingAt(point) is int facing)
            {
                direction.Text = facing.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
        };
        direction.TextChanged += (_, _) =>
        {
            map.Facing = byte.TryParse(direction.Text, out byte angle) ? angle : null;
            map.InvalidateVisual();
        };
        Task loading = OpenAsync();
        try
        {
            await EditorDialogs.FormAsync(owner, text, T("Arrival point", "Точка появления"), form, Commit);
        }
        finally
        {
            cancellation.Cancel();
            await loading;
            try
            {
                if (preview is not null)
                {
                    await preview.DisposeAsync();
                }
            }
            finally
            {
                if (staging is not null)
                {
                    EditorStaging.Remove(staging);
                }
            }
        }

        void Search()
        {
            string query = filter.Text?.Trim() ?? "";
            destinations.ItemsSource = fieldCatalog.Where(field => field.Matches(query)).OrderByDescending(field => field.Id.ToString(System.Globalization.CultureInfo.InvariantCulture) == query).ToArray();
            destinations.SelectedIndex = 0;
        }

        async Task OpenAsync()
        {
            try
            {
                staging = await Task.Run(StageDraft, token);
                FieldEditorPlayStart start = new(executable, installation, destination.Id, null, selected.Field.Language, options.ModelSourceDirectory, options.GraphicsBackend, options.MediaToolsDirectory, DraftModsDirectory(staging)) { IsAuthoringPreview = true };
                preview = await Task.Run(() => FieldEditorPlayHost.StartAsync(start, token), token);
                for (int attempt = 0; attempt < 75; attempt++)
                {
                    FieldEditorPlayStatus status = await preview.GetStatusAsync(token);
                    if (status.Error is { Length: > 0 } failure)
                    {
                        throw new InvalidDataException(failure);
                    }
                    if (status.ReadyForInitialPreview || attempt == 74 && status.CanInspect)
                    {
                        preview.SetPaused(true);
                        FieldEditorScene? loaded = await preview.InspectAsync(token);
                        if (loaded?.FieldId != destination.Id || preview.ReadFrame() is not { } frame)
                        {
                            throw new InvalidDataException(T("The preview did not open the chosen field.", "Не удалось показать выбранное поле."));
                        }
                        map.Show(frame);
                        map.Walkmesh = await ProjectMeshAsync(preview, loaded, token);
                        map.InvalidateVisual();
                        scene = loaded;
                        hint.Text = T("Click an open triangle. Choose the floor if several overlap. Drag the ring to turn the arrow.", "Щёлкните по доступному треугольнику. При наложении выберите уровень. Потяните кольцо, чтобы повернуть стрелку.");
                        details.Text = status.SourceLayoutReason is null
                            ? T("Checks the walkmesh and locks in this preview. Events can change access.", "Проверяются сетка и блокировки в предпросмотре. События могут менять доступ.")
                            : T("Layout preview. Only geometry is available. Event locks must be checked in play.", "Предпросмотр макета. Доступна только геометрия. Проверьте блокировки событий в игре.");
                        return;
                    }
                    await Task.Delay(80, token);
                }
                throw new TimeoutException(T("The destination did not become available.", "Поле назначения не открылось вовремя."));
            }
            catch (Exception exception)
            {
                hint.Text = exception.Message;
            }
        }

        async Task PickAsync(int x, int y)
        {
            if (preview is null || scene is null)
            {
                return;
            }
            levels.ItemsSource = null;
            ClearPoint();
            int request = ++revision;
            try
            {
                FieldEditorPick? pick = await preview.PickAsync(x, y, token);
                if (token.IsCancellationRequested || request != revision)
                {
                    return;
                }
                floors = (pick?.Ground ?? []).Select(hit => scene.Triangles.FirstOrDefault(triangle => triangle.Id == hit.Triangle) is { } triangle ? TransferPoint(triangle, hit) : null).OfType<FieldEditorSpawn>().DistinctBy(spawn => spawn.Position).ToArray();
                if (floors.Length == 0)
                {
                    error.Text = T("Outside the walkmesh or blocked. Click inside an open triangle.", "Точка вне сетки или заблокирована. Щёлкните внутри доступного треугольника.");
                    return;
                }
                levels.ItemsSource = floors.Select(spawn => $"△ {spawn.Triangle} · X {spawn.Position.X} · Y {spawn.Position.Y} · Z {spawn.Position.Z}").ToArray();
                levels.SelectedIndex = 0;
            }
            catch (Exception exception)
            {
                error.Text = exception.Message;
            }
        }

        void ClearPoint()
        {
            target = null;
            map.Target = null;
            map.CanRotateTarget = false;
            map.InvalidateVisual();
        }

        async Task ProjectAsync()
        {
            int request = ++revision;
            ClearPoint();
            if (levels.SelectedIndex < 0 || preview is null)
            {
                return;
            }
            FieldEditorSpawn spawn = floors[levels.SelectedIndex];
            FieldEditorPoint point = spawn.Position;
            try
            {
                FieldEditorScreenPoint?[]? projection = await preview.ProjectBatchAsync([point, point with { X = point.X + 96 }, point with { Y = point.Y + 96 }], token);
                if (token.IsCancellationRequested || request != revision)
                {
                    return;
                }
                if (projection is not [{ } center, { } x, { } y])
                {
                    throw new InvalidDataException(T("Choose a point visible in the preview.", "Выберите видимую в предпросмотре точку."));
                }
                error.Text = "";
                target = spawn;
                map.Target = center;
                map.Facing = byte.TryParse(direction.Text, out byte angle) ? angle : null;
                map.FacingBasis = (new(x.X - center.X, x.Y - center.Y), new(y.X - center.X, y.Y - center.Y));
                map.CanRotateTarget = true;
                map.InvalidateVisual();
            }
            catch (Exception exception)
            {
                error.Text = exception.Message;
            }
        }

        bool Commit()
        {
            if (target is not { } spawn || !byte.TryParse(direction.Text, out byte facing))
            {
                error.Text = T("Choose an accessible point and a direction from 0 to 255.", "Выберите доступную точку и направление от 0 до 255.");
                return false;
            }
            FieldEditorPoint p = spawn.Position;
            string transfer = FormattableString.Invariant($"transfer {destination.Id} {spawn.Triangle} {(int)p.X} {(int)p.Y} {(int)p.Z} {facing}");
            try
            {
                apply(transfer);
                return true;
            }
            catch (InvalidDataException exception)
            {
                error.Text = exception.Message;
                return false;
            }
        }
    }

    private static async Task<IReadOnlyList<EditorProjectedTriangle>> ProjectMeshAsync(FieldEditorPlayHost source, FieldEditorScene scene, CancellationToken token)
    {
        FieldEditorPoint[] points = scene.Triangles.SelectMany(triangle => new[] { triangle.A, triangle.B, triangle.C }).Distinct().ToArray();
        Dictionary<FieldEditorPoint, FieldEditorScreenPoint?> projection = [];
        foreach (FieldEditorPoint[] batch in points.Chunk(8192))
        {
            FieldEditorScreenPoint?[]? screen = await source.ProjectBatchAsync(batch, token);
            if (screen is null || screen.Length != batch.Length)
            {
                throw new InvalidDataException("Unable to project the field walkmesh.");
            }
            for (int i = 0; i < batch.Length; i++)
            {
                projection.Add(batch[i], screen[i]);
            }
        }
        List<EditorProjectedTriangle> mesh = [];
        foreach (FieldEditorTriangle triangle in scene.Triangles)
        {
            if (projection[triangle.A] is { } a && projection[triangle.B] is { } b && projection[triangle.C] is { } c)
            {
                mesh.Add(new(a, b, c, triangle.Locked));
            }
        }
        return mesh;
    }
}
