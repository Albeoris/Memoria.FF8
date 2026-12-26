using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8;

internal static class EmbeddedEffect
{
    public static Effect Load(GraphicsDevice device, string name)
    {
        using Stream stream = typeof(EmbeddedEffect).Assembly.GetManifestResourceStream($"Memoria.FF8.Shaders.{name}.mgfxo") ?? throw new InvalidOperationException($"Missing GPU effect {name}.");
        using MemoryStream bytes = new();
        stream.CopyTo(bytes);
        return new Effect(device, bytes.ToArray());
    }
}
