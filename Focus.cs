namespace LootLedger
{
    using System.Runtime.InteropServices;
    using GameHelper;

    internal static class Focus
    {
        // clicking the panel puts GameHelper's own window in front, that still counts as "in game"
        public static bool GameOrOverlay()
        {
            if (Core.Process.Foreground)
            {
                return true;
            }

            GetWindowThreadProcessId(GetForegroundWindow(), out var pid);
            return pid == (uint)Environment.ProcessId;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);
    }
}
