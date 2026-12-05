namespace Memoria.FF8.GameUi;

internal enum BattleScanPage
{
    Commands,
    Targets,
    Review
}

internal enum BattleScanMenuAction
{
    Stay,
    Reject,
    OpenTargets,
    ReviewKnownTarget,
    QueueScan,
    ReturnToTargets,
    ReturnToCommands,
    ClosePage
}

internal readonly record struct BattleScanTargetAccess(bool Known, bool CanCast)
{
    internal bool Available => Known || CanCast;
}

internal static class BattleScanMenu
{
    internal static BattleScanMenuAction Confirm(BattleScanPage page, bool anyAvailable, BattleScanTargetAccess? selected = null)
    {
        return page switch
        {
            BattleScanPage.Commands => anyAvailable ? BattleScanMenuAction.OpenTargets : BattleScanMenuAction.Reject,
            BattleScanPage.Review => BattleScanMenuAction.ReturnToTargets,
            BattleScanPage.Targets when selected is { Known: true } => BattleScanMenuAction.ReviewKnownTarget,
            BattleScanPage.Targets when selected is { CanCast: true } => BattleScanMenuAction.QueueScan,
            BattleScanPage.Targets when selected is not null => BattleScanMenuAction.Reject,
            _ => BattleScanMenuAction.Stay
        };
    }

    internal static BattleScanMenuAction Return(BattleScanPage page)
    {
        return page switch
        {
            BattleScanPage.Review => BattleScanMenuAction.ReturnToTargets,
            BattleScanPage.Targets => BattleScanMenuAction.ReturnToCommands,
            _ => BattleScanMenuAction.ClosePage
        };
    }
}
