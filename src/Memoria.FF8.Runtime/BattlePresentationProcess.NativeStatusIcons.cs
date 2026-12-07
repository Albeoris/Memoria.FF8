namespace Memoria.FF8.Runtime;

public sealed partial class BattlePresentationProcess
{
    public IReadOnlyList<(ushort Page, ushort Clut, byte U, byte V)> ReadInitialStatusIconTextures()
    {
        if (!HasBattleEntry || resources.NativeGraphics?.Rules is not { StatusIcons: { } icons } rules)
        {
            return [];
        }
        ushort saved = 0;
        uint battle = 0;
        foreach (NativeBattleModelEntryFacts actor in hostedEntryFacts.Values)
        {
            if (actor.Active && !actor.Hidden)
            {
                saved |= actor.SavedStatus;
                battle |= actor.BattleStatus;
            }
        }
        return NativeBattleStatusIcons.ReadInitialTextures(icons, rules.Project(saved, battle));
    }

    private (NativeBattleGraphicsState Graphics, NativeBattleGraphicsModel Model) AdvanceNativeStatusIcons(NativeBattleGraphicsState graphics, BattleModelOwner owner, NativeBattleGraphicsModel model)
    {
        NativeBattleStatusIconStep step = NativeBattleStatusIcons.Advance50A165(model, graphics.Flags, this.resources.NativeGraphics!.Rules.StatusIcons, ReadAnchor, NativePilotModelIdentity(0x5711C0, owner), this.resources.NativeGraphics.Rules.ShowStatusDuringEffects);
        foreach (NativeBattleModuleDraw icon in step.Draws)
        {
            NativeBattleCameraProjection projection = NativeCamera?.Projection ?? throw new NotSupportedException("Native5710D0 status icons require the prior published camera projection.");
            NativeBattleModuleDraw draw = icon.PilotIdentity.HasValue && projection.View is not null && !NativeBattlePilotVisualGeometry.CanCaptureWorld(projection)
                ? icon with { PilotIdentity = null }
                : icon;
            NativeBattleModulePacketBatch batch = NativeBattleModulePackets.EmitSprite571DC0(draw, projection, NativeCamera!.Roll, 17, 2);
            int drawIndex = graphics.ModuleDraws.Length;
            graphics = graphics with { ModuleDraws = graphics.ModuleDraws.Add(draw) };
            graphics = AppendNativeModulePacketBatch(graphics, batch, drawIndex, null);
        }
        return (graphics, step.Model);

        NativeBattleVector ReadAnchor(NativeBattleGraphicsModel current)
        {
            NativeBattlePoseSource source = NativeGraphicsPoseResource(graphics, owner).PoseSource ?? throw new NotSupportedException("Native5710D0 status icons require the current502170 skeleton/pose source.");
            return NativeBattlePoseMatrices.ReadBone(current, source, 0xF0, 0x1000);
        }
    }
}
