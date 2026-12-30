using System;

namespace BelowZeroMods;

internal static class ExtraIntegration
{
    internal static float RotationDegrees(bool enabled, bool locked, bool control, bool fine, int direction)
    {
        if (!enabled || !locked || !control || direction == 0) return 0;
        return Math.Sign(direction) * (fine ? 5f : 45f);
    }
}
