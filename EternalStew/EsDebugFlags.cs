using System.Diagnostics.CodeAnalysis;

namespace EternalStew
{
    /// <summary>
    /// Central debug toggles to silence noisy logs/HUD details in release builds
    /// while keeping them easily re-enabled for future investigations.
    /// </summary>
    [SuppressMessage("ReSharper", "UnusedMember.Global")]
    public static class EsDebugFlags
    {
        public static bool LogDebug = false;
        public static bool LogChunkRetention = false;
        public static bool ShowDebugHud = false;
    }
}
