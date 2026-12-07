using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Rendering;

public sealed partial class BattleRenderer
{
    private NativeBattlePilotActorMaterials? pilotActorMaterials;

    private sealed class NativeBattlePilotActorMaterials
    {
        private const int MaximumPolygons = 32768;
        private const int MaximumRetainedSlots = MaximumPolygons * 2;
        private readonly Dictionary<string, ActorBank> actors = new(StringComparer.Ordinal);
        private IReadOnlyList<NativeBattleTextureReplacement>? replacements;
        private INativeBattleEffectTextureSource? source;
        private NativeBattlePrimitiveCapabilities? capabilities;
        private NativeBattlePrimitiveColorState? color;
        private NativeBattleEffectTextureState? textures;
        private long callback;
        private long sourceGeneration;
        private bool filtering;
        private bool devicePalette;
        private int polygonCount;

        internal sealed class ActorBank(NativeBattleEffectTextureState textures)
        {
            internal NativeBattleEffectTextureState Textures = textures;
            internal readonly Dictionary<NativeBattlePilotVisualIdentity, Entry> Materials = [];
        }

        internal readonly record struct Inputs(NativeBattlePcTextureWindowSelection Window, NativeBattlePcTextureWindowPixels Pixels, ulong Uvs, uint WindowBits, ushort Page, ushort Clut, byte Opcode, bool? PassLinear, bool Affine, bool Petrified);
        internal readonly struct Entry(Inputs inputs, NativeBattlePilotTextureMaterial material)
        {
            internal readonly Inputs Inputs = inputs;
            internal readonly NativeBattlePilotTextureMaterial Material = material;
        }
        internal readonly record struct Request(ActorBank Bank, NativeBattlePilotVisualIdentity Identity, Inputs Inputs);

        internal void Begin(long callback, NativeBattleEffectTextureState textures, IReadOnlyList<NativeBattleTextureReplacement>? replacements, INativeBattleEffectTextureSource? source, NativeBattlePrimitiveCapabilities? capabilities, NativeBattlePrimitiveColorState? color, bool filtering, bool devicePalette)
        {
            long generation = source?.Generation ?? 0;
            if ((this.callback != callback && this.callback + 1 != callback) || !ReferenceEquals(this.source, source) || sourceGeneration != generation ||
                this.capabilities != capabilities || this.color != color || this.filtering != filtering || this.devicePalette != devicePalette || !SameOrdinaryModelReplacements(this.replacements, replacements))
            {
                Clear();
            }
            else if (!ReferenceEquals(this.textures?.PresentationTextures, textures.PresentationTextures))
            {
                // Stage animation changes the shared VRAM publication. An actor bank still owns its own palette and source regions.
                int? retainedCapacity = null;
                var currentBanks = textures.PresentationTextures;
                foreach ((string actor, ActorBank previous) in actors)
                {
                    if (currentBanks is not null && currentBanks.TryGetValue(actor, out NativeBattlePresentationTextureBank? current))
                    {
                        if (SameSamplerTexturePublication(previous.Textures, current.Textures))
                        {
                            previous.Textures = current.Textures;
                            continue;
                        }
                        retainedCapacity ??= actors.Values.Sum(static bank => bank.Materials.EnsureCapacity(0));
                        if (retainedCapacity <= MaximumRetainedSlots)
                        {
                            // The publication invalidates the resolved materials. Its actor can reuse the empty storage.
                            polygonCount -= previous.Materials.Count;
                            previous.Materials.Clear();
                            previous.Textures = current.Textures;
                            continue;
                        }
                    }
                    polygonCount -= previous.Materials.Count;
                    retainedCapacity -= previous.Materials.EnsureCapacity(0);
                    actors.Remove(actor);
                }
            }

            this.callback = callback;
            this.textures = textures;
            this.replacements = replacements;
            this.source = source;
            sourceGeneration = generation;
            this.capabilities = capabilities;
            this.color = color;
            this.filtering = filtering;
            this.devicePalette = devicePalette;
        }

        internal Request? ReadRequest(in NativeBattleLogicalCommandView command, NativeBattlePrimitiveDrawMode mode, NativeBattlePreparedPrimitiveFrame frame, bool? passLinear, int stride, int corners, bool affine, bool petrified)
        {
            if (command.ModelTextureOwner?.ActorId is not string actor || command.PresentationActorId != actor || command.TextureSourceOwner is not null ||
                command.SceneCapture is not null || mode.SceneCopyPalette is not null || mode.SampledStagePixels is not null || !command.Pilot.TryGetPosedPolygonOwner(out _) ||
                mode.TexturePage is not ushort page || mode.TextureWindowBits is not uint bits || mode.TextureSelection is not { } window ||
                mode.TexturePixelSnapshot is not int index || frame.LastTextureSnapshots is not { } snapshots || (uint)index >= (uint)snapshots.Length || snapshots[index].SceneCopies is not null)
            {
                return null;
            }

            ActorBank? bank = FindActorBank(actor);
            if (bank is null)
            {
                return null;
            }
            ReadOnlySpan<uint> words = command.WordSpan;
            // The authored UVs determine sampler coverage and the first coordinate also selects source replacements.
            ulong uvs = (ushort)words[2] | (ulong)(ushort)words[2 + stride] << 16 | (ulong)(ushort)words[2 + stride * 2] << 32;
            if (corners == 4)
            {
                uvs |= (ulong)(ushort)words[2 + stride * 3] << 48;
            }
            return new(bank, command.Pilot.Identity, new(window, snapshots[index], uvs, bits, page, (ushort)(words[2] >> 16), command.Opcode, passLinear, affine, petrified));
        }

        internal ActorBank? FindActorBank(string actor)
        {
            if (!actors.TryGetValue(actor, out ActorBank? bank) && textures?.PresentationTextures is { } textureBanks && textureBanks.TryGetValue(actor, out NativeBattlePresentationTextureBank? sourceBank))
            {
                bank = new(sourceBank.Textures);
                actors.Add(actor, bank);
            }
            return bank;
        }

        internal void Remember(in Request request, NativeBattlePilotTextureMaterial material)
        {
            if (polygonCount == MaximumPolygons)
            {
                if (!request.Bank.Materials.ContainsKey(request.Identity))
                {
                    return;
                }
            }
            if (request.Bank.Materials.TryAdd(request.Identity, new(request.Inputs, material)))
            {
                polygonCount++;
            }
            else
            {
                request.Bank.Materials[request.Identity] = new(request.Inputs, material);
            }
        }

        internal void Clear()
        {
            actors.Clear();
            polygonCount = 0;
            textures = null;
            replacements = null;
            source = null;
        }

        private static bool SameOrdinaryModelReplacements(IReadOnlyList<NativeBattleTextureReplacement>? previous, IReadOnlyList<NativeBattleTextureReplacement>? current)
        {
            return ReferenceEquals(previous, current) || (previous ?? []).Where(static replacement => replacement.SourceOwner is null)
                .SequenceEqual((current ?? []).Where(static replacement => replacement.SourceOwner is null));
        }
    }
}
