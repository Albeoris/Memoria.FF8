namespace Memoria.FF8.Ui.Tests;

public sealed class UiColumnPickerTests
{
    [Trait("Category", "GameplayRegression")]
    [Theory]
    [InlineData(true, 4)]
    [InlineData(false, 4)]
    public void FittingAllColumnsRetainsThePreferredRowsWhenThereIsRoom(bool fit, int expectedRows)
    {
        UiColumnPicker picker = CreateAdaptivePicker(fit);
        picker.Arrange(new UiRect(0, 0, 1000, 320));
        Assert.Equal(expectedRows, picker.RowCount);
        Assert.All(picker.Children, row => Assert.True(row.Visible));
    }

    [Trait("Category", "GameplayRegression")]
    [Theory]
    [InlineData(true, 6, 16)]
    [InlineData(false, 4, 12)]
    public void AdditionalCompactRowsAreOptInAndKeepTypeAndNavigation(bool fit, int expectedRows, int visible)
    {
        UiColumnPicker picker = CreateAdaptivePicker(fit);
        picker.Arrange(new UiRect(0, 0, 700, 240));
        Assert.Equal(expectedRows, picker.RowCount);
        Assert.Equal(visible, picker.Children.Count(row => row.Visible));
        Assert.All(picker.Children.Where(row => row.Visible), row => Assert.True(row.Bounds.Height >= 40));
        Assert.True(picker.TryNavigate(picker.Children[0], UiKey.Right, out UiElement? target));
        Assert.Same(picker.Children[expectedRows], target);
        Assert.All(picker.Children.SelectMany(row => row.Children).OfType<UiLabel>(), label => Assert.Equal(30, label.FontSize));
    }

    [Trait("Category", "GameplayRegression")]
    [Fact]
    public void UnavoidableOverflowKeepsReadableRowsAndCanRevealEveryMove()
    {
        UiColumnPicker picker = CreateAdaptivePicker(true);
        picker.Arrange(new UiRect(0, 0, 250, 160));
        Assert.Equal(4, picker.RowCount);
        Assert.Contains(picker.Children, row => !row.Visible);
        foreach (UiElement row in picker.Children)
        {
            picker.EnsureVisible(row);
            Assert.True(row.Visible);
            Assert.True(row.Bounds.Height >= 40);
            Assert.True(row.Bounds.Right <= picker.Bounds.Right);
        }
    }

    private static UiColumnPicker CreateAdaptivePicker(bool fit)
    {
        UiColumnPicker picker = new() { MaximumRows = 4, RowHeight = 60, MinimumRowHeight = 40, FitAllColumns = fit, HorizontalPadding = 8, ColumnGap = 8, NameQuantityGap = 0 };
        for (int index = 0; index < 16; index++)
        {
            picker.Add(new UiButton(), new UiLabel { Text = $"Move {index}", Width = 180, FontSize = 30 }, new UiLabel { Width = 0, FontSize = 30 });
        }
        return picker;
    }

    [Trait("Category", "GameplayRegression")]
    [Fact]
    public void AdaptiveMeasurementAdvertisesFullContentHeightWithoutChangingArrangedFocusGeometry()
    {
        UiColumnPicker picker = CreateAdaptivePicker(true);
        picker.Arrange(new UiRect(0, 0, 1000, 320));
        UiRect original = picker.Children[5].Bounds;
        Assert.Equal(240, picker.Measure(new UiSize(700, 320)).Height);
        Assert.Equal(4, picker.RowCount);
        Assert.Equal(original, picker.Children[5].Bounds);
        picker.Arrange(new UiRect(0, 0, 700, 240));
        Assert.Equal(6, picker.RowCount);
        Assert.All(picker.Children, row => Assert.True(row.Visible));
    }

    [Fact]
    public void IconColumnsMeasureWholeRowsAndKeepReadableGapsWithoutStretchingArtwork()
    {
        UiColumnPicker picker = new() { RowHeight = 26, NameQuantityGap = 0 };
        UiButton[] rows = [new(), new(), new()];
        UiImage[] icons = [new(), new(), new()];
        for (int index = 0; index < rows.Length; index++)
        {
            picker.Add(rows[index], new UiLabel { Text = "Ability", Width = 80 }, new UiLabel { Width = 0 }, icons[index]);
        }
        picker.Arrange(new(10, 20, 300, 52));
        Assert.Equal(2, picker.RowCount);
        Assert.Equal(18, icons[0].Bounds.Width);
        Assert.Equal(18, icons[0].Bounds.Height);
        UiLabel name = Assert.IsType<UiLabel>(rows[0].Children[1]);
        Assert.Equal(8, name.Bounds.X - icons[0].Bounds.Right);
        Assert.Equal(8, icons[0].Bounds.X - rows[0].Bounds.X);
        Assert.Equal(8, rows[0].Bounds.Right - name.Bounds.Right);
        Assert.Equal(16, rows[2].Bounds.X - rows[0].Bounds.Right);
        Assert.Equal(rows[0].Bounds.Y + 4, icons[0].Bounds.Y);
    }

    [Fact]
    public void ColumnsMeasureNamesAndQuantitiesIndependentlyAndKeepTheRequestedGutters()
    {
        UiColumnPicker picker = new() { RowHeight = 26 };
        UiLabel firstName = new() { Text = "Fire", Width = 40 };
        UiLabel firstQuantity = new() { Text = "100", Width = 12 };
        UiLabel secondName = new() { Text = "Thundaga", Width = 80 };
        UiLabel secondQuantity = new() { Text = "10000", Width = 24 };
        UiLabel thirdName = new() { Text = "Ice", Width = 32 };
        UiLabel thirdQuantity = new() { Text = "100", Width = 16 };
        UiButton first = new();
        UiButton second = new();
        UiButton third = new();
        picker.Add(first, firstName, firstQuantity);
        picker.Add(second, secondName, secondQuantity);
        picker.Add(third, thirdName, thirdQuantity);
        picker.Arrange(new(10, 20, 232, 52));
        Assert.Equal(2, picker.RowCount);
        Assert.Equal(80, firstName.Bounds.Width);
        Assert.Equal(firstQuantity.Bounds.X, secondQuantity.Bounds.X);
        Assert.Equal(8, firstQuantity.Bounds.X - firstName.Bounds.Right);
        Assert.Equal(24, firstQuantity.Bounds.Width);
        Assert.Equal(8, firstName.Bounds.X - first.Bounds.X);
        Assert.Equal(8, first.Bounds.Right - firstQuantity.Bounds.Right);
        Assert.Equal(16, third.Bounds.X - first.Bounds.Right);
        Assert.Equal(first.Bounds.Y, third.Bounds.Y);
        Assert.Equal(first.Bounds.Bottom, second.Bounds.Y);
        Assert.False(picker.Focusable);
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(1.5f)]
    [InlineData(2f)]
    public void EverySelectionEnclosesBothLabelsWithSymmetricScaledPadding(float scale)
    {
        UiColumnPicker picker = new() { RowHeight = 26 * scale, HorizontalPadding = 8 * scale };
        UiButton button = new();
        UiLabel name = new() { Text = "Blizzaga", Width = 80 * scale };
        UiLabel quantity = new() { Text = "24", Width = 20 * scale };
        picker.Add(button, name, quantity);
        picker.Arrange(new(10, 20, 300 * scale, 52 * scale));
        UiRect selection = button.Bounds.Inset(3);
        Assert.Equal(8 * scale, name.Bounds.X - button.Bounds.X);
        Assert.Equal(name.Bounds.X - button.Bounds.X, button.Bounds.Right - quantity.Bounds.Right);
        Assert.True(name.Bounds.X > selection.X + 3);
        Assert.True(quantity.Bounds.Right < selection.Right);
        Assert.Equal(button.Bounds.Y, name.Bounds.Y);
        Assert.Equal(button.Bounds.Bottom, quantity.Bounds.Bottom);
    }

    [Fact]
    public void ArrowsFollowColumnFlowAndRevealWholeColumnsThroughTheSharedView()
    {
        (UiColumnPicker picker, UiButton[] buttons, UiView view) = Create();
        Assert.True(view.Focus(buttons[0]));
        Assert.Equal(0, picker.FirstVisibleColumn);
        Assert.False(buttons[4].Visible);
        Assert.True(view.Key(UiKey.Down));
        Assert.Same(buttons[1], view.FocusedElement);
        Assert.True(view.Key(UiKey.Down));
        Assert.Same(buttons[2], view.FocusedElement);
        Assert.True(view.Key(UiKey.Right));
        Assert.Same(buttons[4], view.FocusedElement);
        Assert.Equal(1, picker.FirstVisibleColumn);
        Assert.False(buttons[0].Visible);
        Assert.True(buttons[4].Visible);
        Assert.True(buttons[4].Bounds.Right <= picker.Bounds.Right);
        Assert.True(view.Key(UiKey.Left));
        Assert.Same(buttons[2], view.FocusedElement);
        Assert.True(view.Key(UiKey.Left));
        Assert.Same(buttons[0], view.FocusedElement);
        Assert.Equal(0, picker.FirstVisibleColumn);
        Assert.True(view.Key(UiKey.Up));
        Assert.Same(buttons[0], view.FocusedElement);
    }

    [Fact]
    public void InitialSelectionAndTheIncompleteFinalColumnRemainReachable()
    {
        (UiColumnPicker picker, UiButton[] buttons, UiView view) = Create(5, 4);
        Assert.Equal(1, picker.FirstVisibleColumn);
        Assert.True(view.Focus(buttons[3]));
        Assert.True(view.Key(UiKey.Right));
        Assert.Same(buttons[4], view.FocusedElement);
        Assert.True(view.Key(UiKey.Right));
        Assert.Same(buttons[4], view.FocusedElement);
        Assert.True(view.Key(UiKey.Up));
        Assert.Same(buttons[3], view.FocusedElement);
    }

    [Fact]
    public void ColumnScrollingRevealsOverflowWithoutChangingTheSelectionOrItemOrder()
    {
        (UiColumnPicker picker, UiButton[] buttons, UiView view) = Create();
        Assert.True(view.Focus(buttons[0]));
        picker.ScrollColumns(1);
        Assert.Equal(1, picker.FirstVisibleColumn);
        Assert.False(buttons[0].Visible);
        Assert.True(buttons[4].Visible);
        Assert.Equal(buttons, picker.Children);
        picker.ScrollColumns(-100);
        Assert.Equal(0, picker.FirstVisibleColumn);
        Assert.True(buttons[0].Visible);
    }

    [Trait("Category", "GameplayRegression")]
    [Theory]
    [InlineData(128)]
    [InlineData(1024)]
    public void LargeCatalogMeasuresEveryLabelOncePerPassAndKeepsTheFinalSelectionReachable(int count)
    {
        UiColumnPicker picker = new() { MaximumRows = 4, RowHeight = 60, MinimumRowHeight = 40, FitAllColumns = true };
        for (int index = 0; index < count; index++)
        {
            string name = index == 0 ? new string('W', 200) : $"Move {index}";
            picker.Add(new UiButton(), new UiLabel { Text = name, FontSize = 30 }, new UiLabel { Text = "7", FontSize = 30 });
        }
        CountingCanvas canvas = new();
        UiView view = new(picker);
        view.Resize(400, 240);
        view.Draw(canvas, new UiTheme());
        canvas.Measurements = 0;
        picker.Measure(new UiSize(400, 240));
        Assert.Equal(count * 2, canvas.Measurements);
        canvas.Measurements = 0;
        picker.Arrange(new UiRect(0, 0, 400, 240));
        Assert.Equal(count * 2, canvas.Measurements);
        picker.EnsureVisible(picker.Children[^1]);
        Assert.True(picker.Children[^1].Visible);
        Assert.True(picker.Children[^1].Bounds.Right <= picker.Bounds.Right);
        Assert.Equal(4, picker.RowCount);
        Assert.True(picker.TryNavigate(picker.Children[^2], UiKey.Down, out UiElement? next));
        Assert.Same(picker.Children[^1], next);
    }

    private sealed class CountingCanvas : IUiCanvas
    {
        public int Measurements { get; set; }

        public UiSize MeasureText(string text, float fontSize, float maximumWidth)
        {
            Measurements++;
            return new UiSize(text.Length * fontSize / 2, fontSize);
        }

        public void Fill(UiRect bounds, UiColor color)
        {
        }

        public void Text(string text, float fontSize, UiRect bounds, UiColor color)
        {
        }

        public void Text(string text, float fontSize, UiRect bounds, UiColor color, UiAlignment verticalAlignment)
        {
        }

        public void MenuPointer(UiRect bounds)
        {
        }

        public void Image(UiImageSource source, UiRect bounds)
        {
        }

        public void Line(float x1, float y1, float x2, float y2, UiColor color, float thickness)
        {
        }

        public void PushClip(UiRect bounds)
        {
        }

        public void PopClip()
        {
        }
    }

    private static (UiColumnPicker Picker, UiButton[] Buttons, UiView View) Create(int count = 6, int initial = 0)
    {
        UiColumnPicker picker = new() { RowHeight = 26, InitialIndex = initial };
        UiButton[] buttons = new UiButton[count];
        for (int index = 0; index < count; index++)
        {
            buttons[index] = new UiButton();
            picker.Add(buttons[index], new UiLabel { Text = "Magic", Width = 40 }, new UiLabel { Text = "100", Width = 20 });
        }
        UiView view = new(picker);
        view.Resize(192, 52);
        return (picker, buttons, view);
    }
}
