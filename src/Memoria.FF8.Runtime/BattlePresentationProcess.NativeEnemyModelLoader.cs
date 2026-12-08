using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

public sealed partial class BattlePresentationProcess
{
    private bool TryPollNativeEnemyModel(ref NativeBattleGraphicsState graphics, NativeBattleModelLoader loader, out int remaining)
    {
        remaining = 0;
        if (loader.Task is not { Callback: 0x507120 or 0x507F80 } task)
        {
            return false;
        }
        NativeBattleModelTextureCache cache = NativeModelTextureCache ?? throw new NotSupportedException("Native enemy load requires its eleven physical resource rows.");
        NativeBattleModelCpuResources cpu = NativeModelCpuResources ?? throw new NotSupportedException("Native enemy load requires its retained heap cursor and row aliases.");
        NativeBattleFileStaging staging = NativeFileStaging ?? NativeBattleFileStaging.Unknown();
        if (task.Phase == 0 && task.Callback == 0x507120)
        {
            bool hosted = cache.PresentationActors is not null;
            NativeBattleModelDatSource? target = hosted && cache.Rows[cache.SelectHostedLoadAlias(task, task.Owner)].Kind == 0 ? FindAuthoredHostedEnemyCloneSource(graphics, task.Owner, task.ModelId) : null;
            int existing = -1;
            BattleModelOwner? sharedOwner = null;
            for (int index = 0; index < NativeBattleModelResourceRowAddress.NativeRowCount; index++)
            {
                if (cache.Rows[index] is not { Kind: 3 } row || row.ModelId != task.ModelId)
                {
                    continue;
                }
                if (hosted)
                {
                    if (target is null || cache.PresentationActors!.GetValueOrDefault(index) is not { } candidateOwner || candidateOwner == task.Owner ||
                        FindAuthoredHostedEnemyCloneSource(graphics, candidateOwner, task.ModelId) is not { } source ||
                        graphics.ActorModels.Get(candidateOwner).ActiveResourceRow100 != index || source.FileId != target.FileId || source.Name != target.Name ||
                        !source.Bytes.AsSpan().SequenceEqual(target.Bytes.AsSpan()))
                    {
                        continue;
                    }
                    sharedOwner = candidateOwner;
                }
                existing = index;
                break;
            }
            if (existing >= 0)
            {
                NativeBattleModelTextureCacheLoad clone = hosted ? cache.CloneHostedEnemy(task, existing) : cache.LoadEnemy(task.ModelId, new("unused-shared-pack", []));
                (cpu, staging) = NativeBattleModelEnemyHeap.Clone(cpu, staging, clone.ResourceIndex, existing);
                RequireHostedModelLoadAlias(cpu, clone.Cache, clone.ResourceIndex, task.Owner, 3, task.ModelId);
                if (sharedOwner is not null)
                {
                    NativeBattleEffectMemory memory = NativeEffectMemory!;
                    NativeBattleEffectTextureState textures = memory.Textures!;
                    int allocation = clone.Cache.Rows[clone.ResourceIndex].EnemyTextureAllocationId!.Value;
                    textures = textures.ClonePresentationEnemyTexture(ReadGraphicsPresentationId(sharedOwner), ReadGraphicsPresentationId(task.Owner), allocation);
                    NativeEffectMemory = memory with { Textures = textures };
                }
                NativeModelCpuResources = cpu;
                NativeFileStaging = staging;
                NativeModelTextureCache = clone.Cache;
                BindNativeEnemyModel(ref graphics, task, clone.ResourceIndex, clone.Binding);
                NativeModelLoader = new(null);
                return true;
            }
            if (hosted)
            {
                ReleaseHostedEnemyTexture(task.Owner);
            }
        }
        if (task.Callback != 0x507F80 || task.Phase != 1 || NativeEffectIoResult < 0)
        {
            return false;
        }
        int shared = -1;
        int destination = -1;
        for (int index = 0; index < cache.Rows.Length; index++)
        {
            if (cache.Rows[index] is { Kind: 3, ModelId: 142 })
            {
                shared = index;
            }
            if (destination < 0 && cache.Rows[index].Kind == 0)
            {
                destination = index;
            }
        }
        if (cache.PresentationRoster is not null)
        {
            destination = cache.SelectHostedLoadAlias(task, task.Owner);
        }
        if (destination < 0)
        {
            throw new NotSupportedException("Native507F80 has no free resource row.");
        }
        int owner = shared >= 0 ? shared : cpu.LastModel142Row ?? throw new NotSupportedException("Native507F80 has no actually retained model142 row.");
        NativeBattleModelTextureBinding binding = cache.Rows[owner].Binding ?? throw new NotSupportedException("Native507F80 model142 material binding remains unknown.");
        NativeBattleModelFileSelection file = task.File ?? throw new InvalidDataException("Native507F80 has no completed source file.");
        NativeBattleModelDatSource dat = task.ResourceSource ?? new(task.ModelId, false, 0, file.FileId, file.Name, staging.ReadDat(NativeBattleFileStaging.Address));
        (cpu, staging) = NativeBattleModelEnemyHeap.Load(cpu, staging, dat, destination, owner, true);
        cache = cache with
        {
            Rows = cache.Rows.SetItem(destination, cache.Rows[destination] with { Kind = 3, ModelId = 143, TextureMask = 0, Binding = binding, EnemyTextureAllocationId = null }),
            PresentationActors = cache.PresentationActors?.SetItem(destination, task.Owner)
        };
        RequireHostedModelLoadAlias(cpu, cache, destination, task.Owner, 3, task.ModelId);
        NativeModelCpuResources = cpu;
        NativeFileStaging = staging;
        NativeModelTextureCache = cache;
        BindNativeEnemyModel(ref graphics, task, destination, binding);
        NativeModelLoader = new(null);
        return true;
    }

    private NativeBattleModelDatSource? FindAuthoredHostedEnemyCloneSource(NativeBattleGraphicsState graphics, BattleModelOwner owner, byte modelId)
    {
        if (owner is not BattleEnemyActorModel enemy || !graphics.NativeBindings.TryEncodeExactActor(owner, graphics.ActorModels, out byte originalSlot))
        {
            return null;
        }

        NativeBattleGraphicsBinding? binding;
        if (hostedModelRegistry?.Loads.TryGetValue(enemy, out HostedModelLoadAdmission? admission) == true)
        {
            binding = admission.UsesOriginalSceneResource && admission.Load.OriginalSlot?.Offset == originalSlot ? admission.Binding : null;
        }
        else
        {
            binding = this.resources.NativeGraphics!.Bindings.SingleOrDefault(candidate => candidate.ActorId == enemy.Actor.ActorId && candidate.ModelId == modelId);
        }
        return binding is { } loaded && loaded.ModelId == modelId && loaded.Resource.ModelLoadSources is { } sources
            ? sources.SingleOrDefault(source => source.ModelId == modelId && !source.Linked && source.Selector == 0 && source.FileId == NativeBattleArchiveFile.EnemyModelFileId(modelId))
            : null;
    }

    private void ReleaseHostedEnemyTexture(BattleModelOwner owner, int? expectedAllocation = null)
    {
        NativeBattleEffectMemory memory = NativeEffectMemory!;
        NativeBattleEffectTextureState textures = memory.Textures!;
        string id = ReadGraphicsPresentationId(owner);
        if (expectedAllocation is int expected && textures.RequirePresentationTexture(id).EnemyAllocationId is int current && current != expected)
        {
            throw new InvalidDataException("Native5080D0 retirement disagrees with its shared enemy texture allocation.");
        }
        NativeBattleEffectTextureState released = textures.ReleasePresentationEnemyTexture(id);
        if (!ReferenceEquals(textures, released))
        {
            NativeEffectMemory = memory with { Textures = released };
        }
    }

    private void ReserveNativeEnemyResource(NativeBattleModelLoadTask task, NativeBattleModelTextureLoad upload)
    {
        NativeBattleModelTextureCache cache = NativeModelTextureCache!;
        NativeBattleModelTextureCacheLoad load = cache.LoadEnemy(task.ModelId, task.OriginalTexturePack!, cache.PresentationRoster is null ? null : task.Owner);
        if (load.Upload is null || load.Upload.AllocatedSlots != upload.AllocatedSlots || !load.Binding.PaletteRows.SequenceEqual(upload.Binding.PaletteRows))
        {
            throw new InvalidDataException("Native507120 material allocation changed while its singleton task was executing.");
        }
        NativeBattleModelCpuResources cpu = NativeModelCpuResources!;
        RequireHostedModelLoadAlias(cpu, load.Cache, load.ResourceIndex, task.Owner, 3, task.ModelId);
        NativeBattleModelDatSource source = task.ResourceSource ?? new(task.ModelId, false, task.Selector, task.File!.FileId, task.File.Name, NativeFileStaging!.ReadDat(NativeBattleFileStaging.Address));
        byte slot = 255;
        if (source.Section(9) != source.Section(10))
        {
            byte occupied = cpu.EnemyLinkedSlots ?? throw new NotSupportedException("Native507120 requires its retained linked sound slot mask.");
            for (byte index = 0; index < 3; index++)
            {
                if ((occupied & (1 << index)) == 0)
                {
                    slot = index;
                    cpu = cpu with { EnemyLinkedSlots = unchecked((byte)(occupied | (1 << index))) };
                    break;
                }
            }
        }
        NativeModelCpuResources = cpu with { Rows = cpu.Rows.SetItem(load.ResourceIndex, cpu.Rows[load.ResourceIndex] with { LinkedPhysicalIndex36 = slot }) };
        NativeModelTextureCache = load.Cache;
        NativeModelLoader = NativeModelLoader! with { Task = task with { EnemyResourceIndex = load.ResourceIndex } };
    }

    private void CompleteNativeEnemyResource(ref NativeBattleGraphicsState graphics, NativeBattleModelResourceBind bind)
    {
        int row = bind.Task.EnemyResourceIndex ?? throw new InvalidDataException("Native507120 completion has no actually allocated resource row.");
        RequireHostedModelLoadAlias(NativeModelCpuResources!, NativeModelTextureCache!, row, bind.Task.Owner, 3, bind.Task.ModelId);
        if (NativeModelTextureCache!.PresentationRoster is not null)
        {
            RequireHostedModelLoadBinding(NativeModelTextureCache, bind, NativeModelTextureCache.Rows[row].Binding!);
        }
        (NativeModelCpuResources, NativeFileStaging) = NativeBattleModelEnemyHeap.Load(NativeModelCpuResources!, NativeFileStaging!, bind.PreparedDat, row, null, false);
        BindNativeEnemyModel(ref graphics, bind.Task, row, bind.TextureBinding);
    }

    private void BindNativeEnemyModel(ref NativeBattleGraphicsState graphics, NativeBattleModelLoadTask task, int row, NativeBattleModelTextureBinding binding)
    {
        NativeBattleGraphicsModel model = graphics.ActorModels.Get(task.Owner);
        graphics = graphics with { ActorModels = graphics.ActorModels.Set(task.Owner, model with { ActiveResourceRow100 = row, OriginalResourceRow104 = row, ActiveStagedResourceRow100 = null, TextureResourceIndex = row, BodyTextureSlots = binding, TextureAllocationMask = NativeModelTextureCache!.Rows[row].TextureMask, ResourceMagicId = null, ResourceRenzokukenTargetBank = null }) };
    }
}
