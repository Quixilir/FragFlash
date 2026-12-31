using System;
using Microsoft.Win32;

namespace FragFlash
{
    /// <summary>Starts the program with Windows, hidden in the tray.</summary>
    public static class Autostart
    {
        public const string Argument = "--tray";
        private const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string Name = "FragFlash";

        public static bool Enabled
        {
            get
            {
                using RegistryKey key = Registry.CurrentUser.OpenSubKey(Key);
                return key?.GetValue(Name) != null;
            }
            set
            {
                using RegistryKey key = Registry.CurrentUser.CreateSubKey(Key);
                if (value) key.SetValue(Name, $"\"{Environment.ProcessPath}\" {Argument}");
                else key.DeleteValue(Name, false);
            }
        }
    }
}
