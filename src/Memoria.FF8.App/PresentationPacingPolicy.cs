namespace Memoria.FF8;

internal static class PresentationPacingPolicy
{
    internal static bool WaitAfterDrawing(int? appliedSoftwareLimit, int requestedLimit, bool immediate, bool offscreen)
    {
        // Variable Draw work spends the current frame's budget before the software wait.
        return immediate && !offscreen && (appliedSoftwareLimit >= 120 || appliedSoftwareLimit == 60 && requestedLimit == 60);
    }

    internal static int SoftwareFrameLimit(int requestedLimit, bool synchronizedToDisplay, int? displayRefreshRate)
    {
        if (synchronizedToDisplay && displayRefreshRate is > 1 && requestedLimit >= displayRefreshRate.Value)
        {
            return 0;
        }
        return requestedLimit;
    }
}
