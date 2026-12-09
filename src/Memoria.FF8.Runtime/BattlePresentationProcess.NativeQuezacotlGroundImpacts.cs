namespace Memoria.FF8.Runtime;

public sealed partial class BattlePresentationProcess
{
    private NativeBattleGraphicsState AdvanceNativeQuezacotlGroundImpacts(NativeBattleGraphicsState graphics)
    {
        NativeBattleEffectMemory memory = NativeEffectMemory ?? throw new InvalidDataException("Native6C8430 lost its effect memory.");
        NativeBattleOriginalEffectState effect = graphics.OriginalEffect ?? throw new InvalidDataException("Native6C8430 lost its effect binding.");
        NativeBattleEffectTaskPool pool = effect.Pools.Single(candidate => candidate.DescriptorAddress == NativeBattleQuezacotlGroundImpact.Descriptor);
        NativeBattleQuezacotlGroundImpact.Bind(memory, pool);
        NativeBattleModuleResource sprite = effect.Binding.NativeQuezacotlResources?.GroundImpactSprite ?? throw new NotSupportedException("Native6C8430 requires its projected sprite at 12AE400.");
        NativeBattleCameraState camera = NativeCamera ?? throw new NotSupportedException("Native6C8430 requires its retained camera.");
        NativeBattleCameraProjection projection = camera.Projection ?? throw new NotSupportedException("Native6C8430 requires its retained projection.");
        NativeBattlePackedMatrix32 view = camera.CapturePackedView1D97778();
        bool paused = (memory.QuezacotlPause ?? throw new NotSupportedException("Native6C8430 requires its retained pause flag.")) != 0;
        NativeBattlePrimitiveFrame frame = graphics.PrimitiveFrame ?? throw new InvalidDataException("Native6C8430 lost its ordering frame.");
        NativeBattleFileStaging staging = NativeFileStaging ?? throw new NotSupportedException("Native6C8430 requires its retained sprite scratch storage.");
        using NativeBattleEffectArenaTransaction arena = new(memory.Arena ?? throw new InvalidDataException("Native6C8430 lost its draw arena."));
        using NativeBattleTaskCallerOperation caller = new(arena, effect.Pools);
        using NativeBattleLogicalOrderingTransaction ordering = new(frame.Pending);
        memory = memory with { Arena = arena.View };
        NativeBattleEffectTaskStep stepped = pool.Advance((current, index) =>
        {
            NativeBattleModulePoolTask task = current.Slots[index];
            if (task.Callback != NativeBattleQuezacotlGroundImpact.Callback)
            {
                throw new InvalidDataException("Native Quezacotl ground impact descriptor contains an unexpected callback.");
            }
            NativeBattleVector position = new(unchecked((short)task.ReadWord(12)), unchecked((short)task.ReadWord(14)), unchecked((short)task.ReadWord(16)));
            ushort age = task.ReadWord(18);
            memory = NativeBattleModuleSpriteSetup.Setup571BC0(memory, view, position, unchecked((short)age), 2048, -512);
            const int temporaryLength = NativeBattleModuleSpriteDrawing.TemporaryLength;
            NativeBattleTemporaryAllocation allocation = NativeBattleTemporaryMemory.Allocate5082B0(staging, temporaryLength);
            staging = NativeBattleModuleSpriteTemporary.Begin571C80(allocation.Staging, allocation.Address, sprite.Address, 0).Write(allocation.Address + 4, BitConverter.GetBytes(age));
            NativeBattleEffectArena temporary = NativeBattleTemporaryMemory.ReadView(staging, allocation.Address, temporaryLength);
            NativeBattleModuleSpriteDraw drawn = NativeBattleModuleSpriteDrawing.Draw571C80(memory, temporary, _ => sprite, projection, camera.Roll, pilotIdentity: NativeBattlePilotVisualLifetimes.Identity(116, task) with { ResourceGeneration = sprite.Address });
            NativeBattleQuezacotlPacketWrite written = NativeBattleQuezacotlPacketArena.AppendOrderedWrites(drawn.Memory, effect, ordering.View, drawn.Batch);
            memory = written.Memory;
            effect = written.Effect;
            staging = NativeBattleTemporaryMemory.PublishView(staging, allocation.Address, drawn.Temporary180, temporaryLength);
            staging = NativeBattleTemporaryMemory.Release5082D0(staging, temporaryLength);
            if (paused)
            {
                return new(current, 0);
            }
            age++;
            task.WriteWord(18, age);
            return new(current, age >= 8 ? 2 : 0);
        });
        memory = NativeBattleQuezacotlGroundImpact.PublishHead(memory, stepped.Pool);
        caller.PreparePrefix();
        NativeBattleLogicalOrdering pending = FreezeNativeQuezacotlOrderingPublication(ordering.Freeze(), provisionalQuezacotlOrdering, provisionalQuezacotlOrderingTransaction);
        caller.Complete(pending);
        NativeFileStaging = staging;
        NativeEffectMemory = memory with { Arena = caller.SourceArena };
        graphics = graphics with { OriginalEffect = effect, PrimitiveFrame = frame with { Pending = pending } };
        PublishNativeQuezacotlGraphics(graphics);
        return graphics;
    }
}
