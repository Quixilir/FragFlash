using System;
using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Threading;

namespace FragFlash
{
    /// <summary>
    /// Holds the game's voice chat key for the player while teammates should hear something.
    /// It uses the normal Windows input functions, and only while CS2 is the active window.
    /// </summary>
    public sealed class TalkKey : IDisposable
    {
        /// <summary>The voice chat key in CS2, unless the player changed it.</summary>
        public const string Default = "Mouse4";
        // The virtual microphone is a little behind the music.
        private const int ReleaseDelayMs = 350;
        // Never longer than this, whatever happens.
        private const int MaximumMs = 60000;

        private readonly DispatcherTimer timer;
        private readonly Func<bool> wanted;
        private readonly Func<string> chosen;
        private Input? held;
        private long heldSince, lastWanted;
        private bool waiting;

        public TalkKey(Func<bool> wanted, Func<string> chosen)
        {
            this.wanted = wanted;
            this.chosen = chosen;
            timer = new DispatcherTimer(TimeSpan.FromMilliseconds(50), DispatcherPriority.Input, (_, _) => Update(), Dispatcher.CurrentDispatcher);
            timer.Stop();
        }

        public bool Enabled
        {
            set
            {
                if (value == timer.IsEnabled) return;
                timer.IsEnabled = value;
                if (!value) Release();
            }
        }

        private void Update()
        {
            long now = Environment.TickCount64;
            bool inGame = WinAPI.GetActiveProcess() == "cs2";
            bool want = wanted();
            if (want) lastWanted = now;
            else waiting = false;

            if (held != null)
            {
                bool tooLong = now - heldSince > MaximumMs;
                if (inGame && !tooLong && now - lastWanted < ReleaseDelayMs) return;
                Release();
                // Do not start again during the same music.
                waiting = tooLong;
                return;
            }
            if (!want || !inGame || waiting || !TryParse(chosen(), out Input input, out int virtualKey)) return;
            // The player is already talking. Letting go for them later would cut them off.
            if ((GetAsyncKeyState(virtualKey) & 0x8000) != 0) return;
            if (!Send(input, false))
            {
                Logger.Log("The talk key could not be pressed. CS2 may be running as administrator.");
                waiting = true;
                return;
            }
            held = input;
            heldSince = now;
            Logger.LogEvent("Talk key", "Pressed " + chosen());
        }

        private void Release()
        {
            if (held is not { } input) return;
            held = null;
            Send(input, true);
            Logger.LogEvent("Talk key", "Released");
        }

        public void Dispose()
        {
            timer.Stop();
            Release();
        }

        /// <summary>The name to save for a key, or null when it cannot be used.</summary>
        public static string NameOf(Key key) => key is Key.None or Key.Escape or Key.LWin or Key.RWin or Key.System or Key.ImeProcessed or Key.DeadCharProcessed
            ? null : key.ToString();

        public static string NameOf(MouseButton button) => button switch
        {
            MouseButton.Middle => "Mouse3",
            MouseButton.XButton1 => "Mouse4",
            MouseButton.XButton2 => "Mouse5",
            // Shooting and aiming.
            _ => null
        };

        /// <summary>The name to show, such as "Mouse 4" or "`".</summary>
        public static string Display(string name)
        {
            if (name.StartsWith("Mouse")) return "Mouse " + name[5..];
            if (!Enum.TryParse(name, out Key key)) return name;
            if (key is >= Key.D0 and <= Key.D9) return ((int)(key - Key.D0)).ToString();
            char character = (char)(MapVirtualKey((uint)KeyInterop.VirtualKeyFromKey(key), 2) & 0x7FFF);
            return character > ' ' && !name.StartsWith("NumPad") ? character.ToString().ToUpper() : name;
        }

        public static bool IsValid(string name) => TryParse(name, out _, out _);

        private static bool TryParse(string name, out Input input, out int virtualKey)
        {
            input = default;
            virtualKey = 0;
            (int code, uint flag, uint data) = name switch
            {
                "Mouse3" => (0x04, 0x20u, 0u),
                "Mouse4" => (0x05, 0x80u, 1u),
                "Mouse5" => (0x06, 0x80u, 2u),
                _ => default
            };
            if (code != 0)
            {
                virtualKey = code;
                input.Mouse.Flags = flag;
                input.Mouse.Data = data;
                return true;
            }
            if (!Enum.TryParse(name, out Key key) || NameOf(key) == null) return false;
            virtualKey = KeyInterop.VirtualKeyFromKey(key);
            // Games look at the position of a key, which is its scan code.
            uint scan = MapVirtualKey((uint)virtualKey, 4);
            if (virtualKey == 0 || (scan & 0xFF) == 0) return false;
            input.Type = 1;
            input.Keyboard.VirtualKey = (ushort)virtualKey;
            input.Keyboard.Scan = (ushort)(scan & 0xFF);
            input.Keyboard.Flags = 8 | ((scan & 0xFF00) != 0 ? 1u : 0);
            return true;
        }

        private static bool Send(Input input, bool up)
        {
            // The "up" flag of a mouse button is twice its "down" flag.
            if (up && input.Type == 0) input.Mouse.Flags *= 2;
            else if (up) input.Keyboard.Flags |= 2;
            return SendInput(1, new[] { input }, Marshal.SizeOf<Input>()) == 1;
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct Input
        {
            [FieldOffset(0)] public uint Type;
            [FieldOffset(8)] public MouseInput Mouse;
            [FieldOffset(8)] public KeyboardInput Keyboard;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MouseInput
        {
            public int X, Y;
            public uint Data, Flags, Time;
            public IntPtr Extra;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct KeyboardInput
        {
            public ushort VirtualKey, Scan;
            public uint Flags, Time;
            public IntPtr Extra;
        }

        [DllImport("user32.dll")]
        private static extern uint SendInput(uint count, Input[] inputs, int size);

        [DllImport("user32.dll")]
        private static extern uint MapVirtualKey(uint code, uint type);

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int virtualKey);
    }
}
