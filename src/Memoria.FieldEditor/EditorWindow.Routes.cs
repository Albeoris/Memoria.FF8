using Avalonia;
using Avalonia.Controls;
using Memoria.FF8.Platform.FieldEditing;

namespace Memoria.FieldEditor;

internal sealed partial class EditorWindow
{
    private readonly StackPanel routeInspector = new() { Spacing = 6 };
    private int waypointOperation = -1;
    private int waypointIndex = -1;

    private EditorWaypoint? SelectedWaypoint
    {
        get
        {
            if (document is not { } selected || site is not { Kind: EditorSiteKind.Move } route || waypointOperation != route.Operation || waypointIndex < 0)
            {
                return null;
            }
            IReadOnlyList<EditorWaypoint> points = selected.Waypoints(route);
            return waypointIndex < points.Count ? points[waypointIndex] : null;
        }
    }

    private void RefreshRouteInspector()
    {
        routeInspector.Children.Clear();
        routeInspector.IsVisible = false;
        inspectorBody.IsVisible = true;
        if (document is not { } selected || site is not { Kind: EditorSiteKind.Move } route)
        {
            waypointOperation = -1;
            waypointIndex = -1;
            return;
        }
        IReadOnlyList<EditorWaypoint> points = selected.Waypoints(route);
        if (selected.IsRoutePointRemoved(route) && points.Count == 0)
        {
            routeInspector.IsVisible = true;
            inspectorBody.IsVisible = false;
            routeInspector.Children.Add(Copy(T("This movement point was removed from the draft.", "Эта точка движения удалена из черновика.")));
            return;
        }
        if (points.Count == 0)
        {
            waypointOperation = route.Operation;
            waypointIndex = -1;
            return;
        }
        routeInspector.IsVisible = true;
        if (waypointOperation != route.Operation || waypointIndex >= points.Count)
        {
            waypointOperation = route.Operation;
            waypointIndex = -1;
        }
        ComboBox picker = new() { ItemsSource = new[] { T("Existing destination", "Исходная цель") }.Concat(points.Select((_, index) => $"{T("Waypoint", "Точка")} {index + 1}")).ToArray(), SelectedIndex = waypointIndex + 1 };
        picker.SelectionChanged += (_, _) => WhenReady(async () =>
        {
            waypointIndex = picker.SelectedIndex - 1;
            RefreshRouteInspector();
            await ProjectSiteAsync();
        });
        routeInspector.Children.Add(Labeled(T("Route point", "Точка маршрута"), picker));
        if (SelectedWaypoint is not { } point)
        {
            inspectorBody.IsVisible = !selected.IsRoutePointRemoved(route);
            return;
        }
        inspectorBody.IsVisible = false;
        TextBox[] coordinates = [IntegerBox(point.X), IntegerBox(point.Y), IntegerBox(point.Z)];
        Grid axes = new() { ColumnDefinitions = new("*,*,*") };
        for (int index = 0; index < coordinates.Length; index++)
        {
            AddToGrid(axes, Labeled("XYZ"[index].ToString(), coordinates[index]), index, 0);
        }
        routeInspector.Children.Add(axes);
        TextBox distance = IntegerBox(point.StopDistance);
        routeInspector.Children.Add(Labeled(T("Stopping distance", "Дистанция остановки"), distance));
        routeInspector.Children.Add(Action(T("Apply point", "Применить точку"), async () =>
        {
            EnsureVisualEdit();
            EditorWaypoint[] edited = selected.Waypoints(route).ToArray();
            edited[waypointIndex] = new(RequiredInt(coordinates[0].Text, short.MinValue, short.MaxValue), RequiredInt(coordinates[1].Text, short.MinValue, short.MaxValue), RequiredInt(coordinates[2].Text, short.MinValue, short.MaxValue), RequiredInt(distance.Text, 0, short.MaxValue));
            selected.SetWaypoints(route, edited);
            await DraftChangedAsync();
        }));
        Button earlier = Action("↑", () => ReorderWaypointAsync(-1));
        earlier.IsEnabled = waypointIndex > 0;
        ToolTip.SetTip(earlier, T("Earlier in this route segment", "Раньше в этом участке маршрута"));
        Button later = Action("↓", () => ReorderWaypointAsync(1));
        later.IsEnabled = waypointIndex + 1 < points.Count;
        ToolTip.SetTip(later, T("Later in this route segment", "Позже в этом участке маршрута"));
        routeInspector.Children.Add(Row(earlier, later, Action(T("Remove point", "Удалить точку"), RemoveWaypointAsync)));
    }

    private async Task InsertWaypointAsync(FieldEditorPick hit)
    {
        EnsureVisualEdit();
        if (document is { } selected && site is { Kind: EditorSiteKind.Move } route && hit.Position is { } point)
        {
            List<EditorWaypoint> values = selected.Waypoints(route).ToList();
            int index = SelectedWaypoint is not null ? waypointIndex + 1 : values.Count;
            values.Insert(index, new(NativeCoordinate(point.X), NativeCoordinate(point.Y), NativeCoordinate(point.Z), 0));
            selected.SetWaypoints(route, values);
            waypointOperation = route.Operation;
            waypointIndex = index;
            await DraftChangedAsync();
        }
    }

    private async Task ProjectRoutePointsAsync(FieldEditorPlayHost current, EditorDocument selected, EditorSite route)
    {
        List<EditorSite> segment = [route];
        while (selected.Field.RouteNeighbor(segment[0], -1) is { } earlier)
        {
            segment.Insert(0, earlier);
        }
        while (selected.Field.RouteNeighbor(segment[^1], 1) is { } later)
        {
            segment.Add(later);
        }
        List<FieldEditorPoint> points = [];
        foreach (EditorSite move in segment)
        {
            points.AddRange(selected.Waypoints(move).Select(point => new FieldEditorPoint(point.X, point.Y, point.Z)));
            if (!selected.IsRoutePointRemoved(move))
            {
                points.Add(new(selected.Value(move, 0), selected.Value(move, 1), selected.Value(move, 2)));
            }
        }
        if (points.Count > 1)
        {
            FieldEditorScreenPoint?[]? projection = await current.ProjectBatchAsync(points.ToArray(), lifetime.Token);
            if (current == host && document == selected && site == route)
            {
                viewport.RoutePoints = projection ?? [];
            }
        }
    }

    private async Task ReorderWaypointAsync(int step)
    {
        EnsureVisualEdit();
        if (document is not { } selected || site is not { Kind: EditorSiteKind.Move } route || SelectedWaypoint is null)
        {
            return;
        }
        EditorWaypoint[] points = selected.Waypoints(route).ToArray();
        int next = waypointIndex + step;
        if ((uint)next < points.Length)
        {
            (points[waypointIndex], points[next]) = (points[next], points[waypointIndex]);
            selected.SetWaypoints(route, points);
            waypointIndex = next;
            await DraftChangedAsync();
        }
    }

    private async Task RemoveWaypointAsync()
    {
        EnsureVisualEdit();
        if (document is { } selected && site is { Kind: EditorSiteKind.Move } route && SelectedWaypoint is not null)
        {
            List<EditorWaypoint> points = selected.Waypoints(route).ToList();
            points.RemoveAt(waypointIndex);
            selected.SetWaypoints(route, points);
            waypointIndex = Math.Min(waypointIndex, points.Count - 1);
            await DraftChangedAsync();
        }
    }

    private void AppendRouteContext(ContextMenu menu, EditorDocument selected, EditorSite route, FieldEditorPick pick)
    {
        MenuItem insert = new() { Header = T("Insert route point here", "Вставить точку маршрута здесь"), IsEnabled = pendingSource is null };
        insert.Click += (_, _) => WhenReady(() => InsertWaypointAsync(pick));
        menu.Items.Add(insert);
        if (SelectedWaypoint is null && !selected.IsRoutePointRemoved(route))
        {
            MenuItem remove = new() { Header = T("Remove selected point", "Удалить выбранную точку"), IsEnabled = pendingSource is null };
            remove.Click += (_, _) => WhenReady(async () =>
            {
                EnsureVisualEdit();
                selected.RemoveRoutePoint(route);
                await DraftChangedAsync();
            });
            menu.Items.Add(remove);
            foreach (int direction in new[] { -1, 1 })
            {
                if (selected.Field.RouteNeighbor(route, direction) is { } peer && selected.Waypoints(route).Count == 0 && selected.Waypoints(peer).Count == 0 && !selected.IsRoutePointRemoved(peer))
                {
                    MenuItem reorder = new() { Header = direction < 0 ? T("Move point earlier", "Переместить точку раньше") : T("Move point later", "Переместить точку позже"), IsEnabled = pendingSource is null };
                    reorder.Click += (_, _) => WhenReady(async () =>
                    {
                        EnsureVisualEdit();
                        selected.ReorderRoutePoints(route, peer);
                        site = peer;
                        await DraftChangedAsync();
                    });
                    menu.Items.Add(reorder);
                }
            }
        }
    }
}
