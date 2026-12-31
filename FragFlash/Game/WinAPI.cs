using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;

namespace FragFlash
{
    public static class WinAPI
    {
        //Used to get Handle for Foreground Window
        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern IntPtr GetForegroundWindow();

        //Used to get ID of any Window
        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern int GetWindowThreadProcessId(IntPtr hWnd, out int lpdwProcessId);
        public delegate bool WindowEnumProc(IntPtr hwnd, IntPtr lparam);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool EnumChildWindows(IntPtr hwnd, WindowEnumProc callback, IntPtr lParam);
        private static readonly object ForegroundCacheLock = new object();
        private static IntPtr cachedForegroundWindow;
        private static int cachedForegroundProcessId;
        private static string cachedForegroundProcess = "";

        [DllImport("user32.dll")]
        private static extern bool GetClientRect(IntPtr hwnd, out Rectangle area);

        [DllImport("user32.dll")]
        private static extern bool ClientToScreen(IntPtr hwnd, ref Point location);

        /// <summary>Gets where CS2 is on the screen, if it is the active window.</summary>
        public static bool TryGetGameArea(out Rectangle area)
        {
            area = Rectangle.Empty;
            IntPtr window = GetForegroundWindow();
            if (GetActiveProcess() != "cs2" || !GetClientRect(window, out area)) return false;

            Point corner = Point.Empty;
            if (!ClientToScreen(window, ref corner)) return false;
            // The client area starts at 0,0, so right and bottom equal width and height.
            area.Location = corner;
            return area.Width > 0 && area.Height > 0;
        }

        public static string GetActiveProcess()
        {
            IntPtr foregroundWindow = GetForegroundWindow();
            int processId = GetWindowProcessId(foregroundWindow);
            lock (ForegroundCacheLock)
            {
                if (foregroundWindow == cachedForegroundWindow && processId == cachedForegroundProcessId)
                    return cachedForegroundProcess;

                cachedForegroundWindow = foregroundWindow;
                cachedForegroundProcessId = processId;
                try
                {
                    cachedForegroundProcess = GetProcessName(foregroundWindow, processId);
                }
                catch (ArgumentException) { cachedForegroundProcess = ""; }
                catch (InvalidOperationException) { cachedForegroundProcess = ""; }
                catch (Win32Exception) { cachedForegroundProcess = ""; }
                return cachedForegroundProcess;
            }
        }

        private static string GetProcessName(IntPtr window, int processId)
        {
            if (processId <= 0) return "";

            using Process foregroundProcess = Process.GetProcessById(processId);
            string processName = foregroundProcess.ProcessName;
            if (!string.Equals(processName, "ApplicationFrameHost", StringComparison.OrdinalIgnoreCase))
                return processName;

            string childProcessName = null;
            EnumChildWindows(foregroundProcess.MainWindowHandle, (childWindow, _) =>
            {
                int childProcessId = GetWindowProcessId(childWindow);
                if (childProcessId <= 0) return true;

                try
                {
                    using Process childProcess = Process.GetProcessById(childProcessId);
                    if (!string.Equals(childProcess.ProcessName, "ApplicationFrameHost", StringComparison.OrdinalIgnoreCase))
                        childProcessName = childProcess.ProcessName;
                }
                catch (ArgumentException) { }
                catch (InvalidOperationException) { }

                return true;
            }, IntPtr.Zero);

            return childProcessName ?? processName;
        }

        private static int GetWindowProcessId(IntPtr hwnd)
        {
            int pid;
            GetWindowThreadProcessId(hwnd, out pid);
            return pid;
        }

    }
}
