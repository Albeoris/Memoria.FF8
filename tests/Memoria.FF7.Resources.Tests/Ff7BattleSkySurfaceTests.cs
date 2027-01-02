using System.Buffers.Binary;
using System.Numerics;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources.Tests;

public sealed class Ff7BattleSkySurfaceTests
{
    [Fact]
    public void OriginalSkyLayersUseSignedDisplacementsBeforeProjection()
    {
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(directory), "Select the original FFVII installation.");
        var installation = Ff7Installation.Discover(directory!);
        foreach (bool outer in new[] { false, true })
        {
            Ff7BattleSkySurface layer = Ff7PcExecutableData.LoadBattleSkySurface(installation, outer);
            Assert.Equal(216, layer.Mesh.Vertices.Length);
            Assert.Equal(192, layer.Mesh.Faces.Length);
            Assert.Equal(new Vector3(-2, 1, 2), layer.Vertex(215, 0));
            Assert.Equal(new Vector3(-170, 1, 169), layer.Vertex(215, Ff7BattlePrimaryEffects.ZeroSkyExpansion(4096 / 15)));
            Assert.Equal(new Vector3(-659, 1, 658), layer.Vertex(215, Ff7BattlePrimaryEffects.ZeroSkyExpansion(7 * 4096 / 15)));
            Assert.Equal(new Vector3(-673, 1, 672), layer.Vertex(215, Ff7BattlePrimaryEffects.ZeroSkyExpansion(14 * 4096 / 15)));
        }
        byte[] mesh = File.ReadAllBytes(Path.Combine(installation.DataDirectory, "battle", "sky_a.lmd"));
        Assert.Throws<InvalidDataException>(() => Ff7PcExecutableData.ReadBattleSkySurface(mesh, new byte[216 * 8 - 1]));
        Assert.Throws<InvalidDataException>(() => Ff7PcExecutableData.ReadBattleSkySurface(mesh, new byte[217 * 8]));
    }

    [Fact]
    public void ReplacingOneDisplacementTableLeavesTheOtherLayerIndependent()
    {
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(directory), "Select the original FFVII installation.");
        var original = Ff7Installation.Discover(directory!);
        string path = Path.GetTempFileName();
        try
        {
            byte[] data = new byte[216 * 8];
            BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(215 * 8), -20);
            File.WriteAllBytes(path, data);
            var modded = original.WithReplacements(new Dictionary<string, string> { ["battle/sky_b.ply"] = path });
            var inner = Ff7PcExecutableData.LoadBattleSkySurface(modded, outer: false);
            var outer = Ff7PcExecutableData.LoadBattleSkySurface(modded, outer: true);
            Assert.Equal(new Vector3(-12, 1, 2), inner.Vertex(215, 2048));
            Assert.Equal(new Vector3(-338, 1, 337), outer.Vertex(215, 2048));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
