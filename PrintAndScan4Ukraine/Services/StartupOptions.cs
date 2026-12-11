using System.Runtime.InteropServices;

namespace PrintAndScan4Ukraine.Services
{
    /// <summary>
    /// Options captured once at process start. Holding Shift while the
    /// application starts reveals support/troubleshooting menu items.
    /// </summary>
    public sealed class StartupOptions
    {
        private const int VkShift = 0x10;

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);

        public bool ShowSupportMenu { get; init; }

        public static StartupOptions Detect() => new()
        {
            // Physical key state: GetKeyState depends on messages the new
            // process has not received yet, so it misses keys held at launch.
            ShowSupportMenu = (GetAsyncKeyState(VkShift) & 0x8000) != 0
        };

        /// <summary>For tests and for callers that do not use the container.</summary>
        public static StartupOptions Default { get; } = new();
    }
}
