namespace Memoria.FF8.Ui;

/// <summary>A column-major list with measured name/quantity pairs and whole-column scrolling.</summary>
public sealed class UiColumnPicker : UiElement
{
    private sealed record Item(UiButton Button, UiLabel Name, UiLabel Quantity, UiImage? Image);
    private readonly List<Item> items = [];
    private float[] nameWidths = [];
    private float[] quantityWidths = [];
    private float[] imageWidths = [];
    private bool initialRevealed;

    public float RowHeight { get; set; } = 26;
    public int MaximumRows { get; set; }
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

    public override void Arrange(UiRect bounds)
    {
        Bounds = bounds;
        RowCount = Math.Max(1, (int)(bounds.Height / Math.Max(1, RowHeight)));
        if (MaximumRows > 0)
        {
            RowCount = Math.Min(RowCount, MaximumRows);
        }
        int columns = (items.Count + RowCount - 1) / RowCount;
        nameWidths = new float[columns];
        quantityWidths = new float[columns];
        imageWidths = new float[columns];
        for (int index = 0; index < items.Count; index++)
        {
            int column = index / RowCount;
            nameWidths[column] = Math.Max(nameWidths[column], items[index].Name.Measure(new UiSize(float.PositiveInfinity, RowHeight)).Width);
            quantityWidths[column] = Math.Max(quantityWidths[column], items[index].Quantity.Measure(new UiSize(float.PositiveInfinity, RowHeight)).Width);
            if (ReserveImageSpace || items[index].Image is not null)
            {
                imageWidths[column] = ImageSize + ImageNameGap;
            }
        }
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
                UiRect cell = new(x, Bounds.Y + row * RowHeight, ColumnWidth(column) + extraWidth, RowHeight);
                item.Button.Arrange(cell);
                item.Image?.Arrange(new UiRect(x + HorizontalPadding, cell.Y + (RowHeight - ImageSize) / 2, ImageSize, ImageSize));
                float textX = x + HorizontalPadding + imageWidths[column];
                item.Name.Arrange(new UiRect(textX, cell.Y, nameWidths[column] + extraWidth, RowHeight));
                item.Quantity.Arrange(new UiRect(textX + nameWidths[column] + extraWidth + NameQuantityGap, cell.Y, quantityWidths[column], RowHeight));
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
