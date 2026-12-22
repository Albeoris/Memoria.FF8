using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.GameUi;
using Memoria.FF8.Ui;

namespace Memoria.FF8;

internal sealed partial class Ff7Scene
{
    private MonoGameUiCanvas? caitSlotCanvas;
    private UiImageSource[]? caitSlotImages;
    private UiRect caitSlotBounds;

    private void ReadCaitSlots(Ff7BattleSession battle, bool mouseClicked)
    {
        if (semanticInput.Cancel)
        {
            battle.CancelCaitSlots();
            pendingLimitConfirm = false;
            return;
        }
        pendingLimitConfirm |= semanticInput.Confirm || mouseClicked && caitSlotBounds.Contains(pointerState.X, pointerState.Y);
    }

    private UiImageSource[] CaitSlotImages()
    {
        if (caitSlotImages is not null && ReferenceEquals(dialogueCanvas, caitSlotCanvas))
        {
            return caitSlotImages;
        }
        ReleaseCaitSlotImages();
        caitSlotCanvas = dialogueCanvas ?? throw new InvalidOperationException("The Slots HUD requires a presentation canvas.");
        PcTextureImage[] symbols = Ff7PcExecutableData.LoadCaitSlotImages(installation);
        caitSlotImages = new UiImageSource[symbols.Length];
        for (int index = 0; index < symbols.Length; index++)
        {
            PcTextureImage symbol = symbols[index];
            int previous = Array.IndexOf(symbols, symbol, 0, index);
            if (previous >= 0)
            {
                caitSlotImages[index] = caitSlotImages[previous];
                continue;
            }
            int id = Interlocked.Increment(ref nextNamingPortrait);
            caitSlotCanvas.RegisterHostImage(id, UploadTexture(symbol.Width, symbol.Height, ArtworkColors(symbol)));
            caitSlotImages[index] = new(UiImageKind.HostArtwork, id);
        }
        return caitSlotImages;
    }

    private void ReleaseCaitSlotImages()
    {
        if (caitSlotImages is not null)
        {
            foreach (UiImageSource image in caitSlotImages.Distinct())
            {
                if (image.Kind == UiImageKind.HostArtwork)
                {
                    caitSlotCanvas!.UnregisterHostImage(image.Id);
                }
            }
            caitSlotImages = null;
        }
        caitSlotCanvas = null;
        caitSlotBounds = default;
    }

    internal static UiRect DrawCaitSlots(IUiCanvas canvas, UiTheme theme, BattleHudLayout layout, float textScale, Ff7BattleSession battle, ReadOnlySpan<UiImageSource> images, string title, string prompt)
    {
        UiRect panel = layout.Rect(362, 215, 236, 177);
        theme.Panel(canvas, panel, title, UiTheme.DefaultCaptionFontSize * layout.Scale * textScale);
        Ff7CaitSlotsState reels = battle.CaitSlots;
        for (int reel = 0; reel < 3; reel++)
        {
            float left = 384 + reel * 64;
            float offset = (reels.Position(reel) & 7) * 12;
            UiRect window = layout.Rect(left, 241, 64, 96);
            canvas.Fill(window, new(18, 19, 30));
            canvas.PushClip(window);
            try
            {
                if (offset > 0)
                {
                    canvas.Image(images[reel * 6 + battle.CaitSlotSymbol(reel, -1)], layout.Rect(left, 145 + offset, 64, 96));
                }
                canvas.Image(images[reel * 6 + battle.CaitSlotSymbol(reel, 0)], layout.Rect(left, 241 + offset, 64, 96));
            }
            finally
            {
                canvas.PopClip();
            }
            UiColor marker = reel < reels.Stops ? new(119, 222, 164) : reel == reels.Stops ? new(255, 215, 97) : theme.Muted;
            canvas.Fill(layout.Rect(left + 3, 340, 58, 3), marker);
        }
        if (reels.Stops < 3)
        {
            canvas.AlignedText(prompt, 18 * layout.Scale * textScale, layout.Rect(370, 350, 220, 30), reels.Delay == 0 ? theme.Foreground : theme.Muted, UiAlignment.Center);
        }
        return panel;
    }
}
