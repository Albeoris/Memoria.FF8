using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    internal UiElement BuildStatusPortrait()
    {
        UiImage portrait = Portrait(Character);
        portrait.Id = "status-portrait-art";
        if (portrait.Source is { } source)
        {
            portrait.Source = source with { Treatment = UiImageTreatment.FeatheredPortrait };
        }
        return new StatusPortrait(portrait) { Id = "status-portrait" };
    }

    private sealed class StatusPortrait : UiElement
    {
        public StatusPortrait(UiImage portrait)
        {
            Children.Add(portrait);
        }

        public override UiSize Measure(UiSize available)
        {
            const float aspect = 2f / 3;
            float width = float.IsFinite(available.Width) ? available.Width : float.IsFinite(available.Height) ? available.Height * aspect : 240;
            float height = width / aspect;
            if (float.IsFinite(available.Height) && height > available.Height)
            {
                height = available.Height;
                width = height * aspect;
            }
            return ResolveDesiredSize(width, height, available);
        }
    }
}
