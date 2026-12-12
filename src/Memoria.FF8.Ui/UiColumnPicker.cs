namespace Memoria.FF8.Ui;

/// <summary>A column-major list with measured name/quantity pairs and whole-column scrolling.</summary>
public sealed class UiColumnPicker : UiElement
{
    private sealed record Item(UiButton Button, UiLabel Name, UiLabel Quantity, UiImage? Image);
    private readonly record struct ItemSize(float Name, float Quantity, float Image);
    private sealed record ColumnLayout(int Rows, float RowHeight, float[] Names, float[] Quantities, float[] Images, float Width);
    private readonly List<Item> items = [];
    private float[] nameWidths = [];
    private float[] quantityWidths = [];
    private float[] imageWidths = [];
    private bool initialRevealed;
    private float arrangedRowHeight;

    public float RowHeight { get; set; } = 26;
    public int MaximumRows { get; set; }
    /// <summary>Tries additional, compact rows before scrolling columns. Other pickers retain their fixed row policy.</summary>
    public bool FitAllColumns { get; set; }
    public float MinimumRowHeight { get; set; } = 26;
    public bool StretchColumns { get; set; }
    public float NameQuantityGap { get; set; } = 8;
    public float ColumnGap { get; set; } = 16;
    public float HorizontalPadding { get; set; } = 8;
    public float ImageSize { get; set; } = 18;
    public float ImageNameGap { get; set; } = 8;
    public bool ReserveImageSpace { get; set; }
    public int FirstVisibleColumn { get; set; }
    public int InitialIndex { get; set; }
    public int RowCount { get; private set; } = 1;
    public Action<int>? FirstColumnChanged { get; set; }
    public Func<int, UiColor?>? ItemTextColor { get; set; }

    public void Add(UiButton button, UiLabel name, UiLabel quantity, UiImage? image = null)
    {
        items.Add(new Item(button, name, quantity, image));
        if (image is not null)
        {
            button.Children.Add(image);
        }
        button.Children.Add(name);
        button.Children.Add(quantity);
        Children.Add(button);
    }

    public override UiSize Measure(UiSize available)
    {
        if (!FitAllColumns || items.Count == 0)
        {
            return base.Measure(available);
        }
        ColumnLayout layout = CalculateLayout(available);
        return ResolveDesiredSize(layout.Width, layout.Rows * layout.RowHeight, available);
    }

    public override void Arrange(UiRect bounds)
    {
        Bounds = bounds;
        ColumnLayout layout = CalculateLayout(new UiSize(bounds.Width, bounds.Height));
        RowCount = layout.Rows;
        nameWidths = layout.Names;
        quantityWidths = layout.Quantities;
        imageWidths = layout.Images;
        arrangedRowHeight = layout.RowHeight;
        int columns = nameWidths.Length;
        FirstVisibleColumn = Math.Clamp(FirstVisibleColumn, 0, Math.Max(0, columns - 1));
        if (StretchColumns)
        {
            int previousFirst = FirstVisibleColumn;
            int last = LastVisibleColumn();
            while (FirstVisibleColumn > 0)
            {
                int previous = FirstVisibleColumn - 1;
                float width = Enumerable.Range(previous, last - previous + 1).Sum(ColumnWidth) + (last - previous) * ColumnGap;
                if (width > Bounds.Width)
                {
                    break;
                }
                FirstVisibleColumn = previous;
            }
            if (previousFirst != FirstVisibleColumn)
            {
                FirstColumnChanged?.Invoke(FirstVisibleColumn);
            }
        }
        if (!initialRevealed && items.Count > 0)
        {
            RevealColumn(Math.Clamp(InitialIndex, 0, items.Count - 1) / RowCount);
            initialRevealed = true;
        }
        int focused = items.FindIndex(item => item.Button.IsFocused);
        if (focused >= 0)
        {
            RevealColumn(focused / RowCount);
        }
        ArrangeItems();
    }

    private ColumnLayout CalculateLayout(UiSize available)
    {
        ItemSize[] sizes = new ItemSize[items.Count];
        for (int index = 0; index < items.Count; index++)
        {
            Item item = items[index];
            float name = item.Name.Measure(new UiSize(float.PositiveInfinity, RowHeight)).Width;
            float quantity = item.Quantity.Measure(new UiSize(float.PositiveInfinity, RowHeight)).Width;
            float image = ReserveImageSpace || item.Image is not null ? ImageSize + ImageNameGap : 0;
            sizes[index] = new ItemSize(name, quantity, image);
        }
        int preferred = float.IsFinite(available.Height) ? Math.Max(1, (int)(available.Height / Math.Max(1, RowHeight))) : Math.Max(1, MaximumRows > 0 ? MaximumRows : items.Count);
        if (MaximumRows > 0)
        {
            preferred = Math.Min(preferred, MaximumRows);
        }
        if (!FitAllColumns)
        {
            return BuildColumns(sizes, preferred, RowHeight);
        }
        int desired = Math.Max(1, Math.Min(items.Count, MaximumRows > 0 ? MaximumRows : preferred));
        int maximum = float.IsFinite(available.Height) ? Math.Max(1, Math.Min(items.Count, (int)(available.Height / Math.Max(1, MinimumRowHeight)))) : desired;
        preferred = Math.Min(desired, maximum);
        float height = float.IsFinite(available.Height) ? Math.Min(RowHeight, available.Height / preferred) : RowHeight;
        ColumnLayout initial = BuildColumns(sizes, preferred, height);
        bool oversized = sizes.Any(size => HorizontalPadding * 2 + size.Image + size.Name + NameQuantityGap + size.Quantity > available.Width);
        if (initial.Width <= available.Width || oversized)
        {
            return initial;
        }
        for (int rows = preferred + 1; rows <= maximum; rows++)
        {
            ColumnLayout candidate = BuildColumns(sizes, rows, Math.Min(RowHeight, MinimumRowHeight));
            if (candidate.Width <= available.Width)
            {
                return candidate;
            }
        }
        return initial;
    }

    private ColumnLayout BuildColumns(ItemSize[] sizes, int rows, float rowHeight)
    {
        int columns = (items.Count + rows - 1) / rows;
        float[] names = new float[columns];
        float[] quantities = new float[columns];
        float[] images = new float[columns];
        for (int index = 0; index < items.Count; index++)
        {
            int column = index / rows;
            names[column] = Math.Max(names[column], sizes[index].Name);
            quantities[column] = Math.Max(quantities[column], sizes[index].Quantity);
            images[column] = Math.Max(images[column], sizes[index].Image);
        }
        float width = names.Select((name, column) => HorizontalPadding * 2 + images[column] + name + NameQuantityGap + quantities[column]).Sum() + Math.Max(0, names.Length - 1) * ColumnGap;
        return new ColumnLayout(rows, rowHeight, names, quantities, images, width);
    }

    private float ColumnWidth(int column) => HorizontalPadding * 2 + imageWidths[column] + nameWidths[column] + NameQuantityGap + quantityWidths[column];

    private int LastVisibleColumn()
    {
        float width = 0;
        int last = FirstVisibleColumn - 1;
        for (int column = FirstVisibleColumn; column < nameWidths.Length; column++)
        {
            float next = ColumnWidth(column) + (column == FirstVisibleColumn ? 0 : ColumnGap);
            if (column > FirstVisibleColumn && width + next > Bounds.Width)
            {
                break;
            }
            width += next;
            last = column;
        }
        return last;
    }

    private void RevealColumn(int column)
    {
        int previous = FirstVisibleColumn;
        if (column < FirstVisibleColumn)
        {
            FirstVisibleColumn = column;
        }
        while (column > LastVisibleColumn())
        {
            FirstVisibleColumn++;
        }
        if (previous != FirstVisibleColumn)
        {
            FirstColumnChanged?.Invoke(FirstVisibleColumn);
        }
    }

    public void EnsureVisible(UiElement element)
    {
        int index = items.FindIndex(item => ReferenceEquals(item.Button, element));
        if (index >= 0 && nameWidths.Length > 0)
        {
            RevealColumn(index / RowCount);
            ArrangeItems();
        }
    }

    public void ScrollColumns(int delta)
    {
        int first = Math.Clamp(FirstVisibleColumn + delta, 0, Math.Max(0, nameWidths.Length - 1));
        if (first != FirstVisibleColumn)
        {
            FirstVisibleColumn = first;
            FirstColumnChanged?.Invoke(first);
            ArrangeItems();
        }
    }

    private void ArrangeItems()
    {
        int last = LastVisibleColumn();
        int visibleColumns = Math.Max(0, last - FirstVisibleColumn + 1);
        float measuredWidth = Enumerable.Range(FirstVisibleColumn, visibleColumns).Sum(ColumnWidth) + Math.Max(0, visibleColumns - 1) * ColumnGap;
        float extraWidth = StretchColumns && visibleColumns > 0 ? Math.Max(0, Bounds.Width - measuredWidth) / visibleColumns : 0;
        float x = Bounds.X;
        for (int column = 0; column < nameWidths.Length; column++)
        {
            bool visible = column >= FirstVisibleColumn && column <= last;
            for (int row = 0; row < RowCount && column * RowCount + row < items.Count; row++)
            {
                Item item = items[column * RowCount + row];
                item.Button.Visible = visible;
                if (!visible)
                {
                    continue;
                }
                UiRect cell = new(x, Bounds.Y + row * arrangedRowHeight, ColumnWidth(column) + extraWidth, arrangedRowHeight);
                item.Button.Arrange(cell);
                item.Image?.Arrange(new UiRect(x + HorizontalPadding, cell.Y + (arrangedRowHeight - ImageSize) / 2, ImageSize, ImageSize));
                float textX = x + HorizontalPadding + imageWidths[column];
                item.Name.Arrange(new UiRect(textX, cell.Y, nameWidths[column] + extraWidth, arrangedRowHeight));
                item.Quantity.Arrange(new UiRect(textX + nameWidths[column] + extraWidth + NameQuantityGap, cell.Y, quantityWidths[column], arrangedRowHeight));
            }
            if (visible)
            {
                x += ColumnWidth(column) + extraWidth + ColumnGap;
            }
        }
    }

    protected override void DrawSelf(IUiCanvas canvas, UiTheme theme)
    {
        if (ItemTextColor is not null)
        {
            for (int index = 0; index < items.Count; index++)
            {
                items[index].Name.Color = ItemTextColor(index);
            }
        }
    }

    public override bool TryNavigate(UiElement origin, UiKey key, out UiElement? target)
    {
        target = null;
        int index = items.FindIndex(item => ReferenceEquals(item.Button, origin));
        if (index < 0 || key is not (UiKey.Up or UiKey.Down or UiKey.Left or UiKey.Right))
        {
            return false;
        }
        int next = key switch
        {
            UiKey.Up => index - 1,
            UiKey.Down => index + 1,
            UiKey.Left => index - RowCount,
            UiKey.Right when (index / RowCount + 1) * RowCount < items.Count => Math.Min(index + RowCount, items.Count - 1),
            _ => -1
        };
        if (next >= 0 && next < items.Count)
        {
            target = items[next].Button;
            EnsureVisible(target);
        }
        return true;
    }
}
