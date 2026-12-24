using System;
using System.Runtime.InteropServices;

namespace Gloam.Interop
{
    /// <summary>The state of the console's screens, as GUID_CONSOLE_DISPLAY_STATE reports it.</summary>
    public enum ScreenPower
    {
        Off = 0,
        On = 1,
        Dimmed = 2,
    }

    /// <summary>
    /// Tells when Windows turns the screens off, on or dim. SystemEvents has no such event:
    /// PowerModeChanged covers sleep only, and the screens turn off without it.
    /// </summary>
    public sealed class ScreenPowerNotification : IDisposable
    {
        private const uint DEVICE_NOTIFY_CALLBACK = 2;
        private const uint PBT_POWERSETTINGCHANGE = 0x8013;
        // POWERBROADCAST_SETTING: the setting's GUID (16 bytes), DataLength (4), then the data.
        private const int DataLengthOffset = 16;
        private const int DataOffset = 20;

        private static readonly Guid ConsoleDisplayState = new("6fe69556-704a-47a0-8f24-c28d936fda47");

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate uint NotifyCallback(IntPtr context, uint type, IntPtr setting);

        [StructLayout(LayoutKind.Sequential)]
        private struct DEVICE_NOTIFY_SUBSCRIBE_PARAMETERS
        {
            public IntPtr Callback;
            public IntPtr Context;
        }

        [DllImport("powrprof.dll")]
        private static extern uint PowerSettingRegisterNotification(
            in Guid settingGuid, uint flags, in DEVICE_NOTIFY_SUBSCRIBE_PARAMETERS recipient, out IntPtr registration);

        [DllImport("powrprof.dll")]
        private static extern uint PowerSettingUnregisterNotification(IntPtr registration);

        // Held for as long as Windows may call it.
        private readonly NotifyCallback _callback;
        private readonly Action<ScreenPower> _changed;
        private IntPtr _registration;

        private ScreenPowerNotification(Action<ScreenPower> changed)
        {
            _changed = changed;
            _callback = OnNotify;
        }

        /// <summary>
        /// Registers <paramref name="changed"/>, which Windows calls on a thread of its own:
        /// once at once with the current state, then on every change. Null when Windows refuses.
        /// </summary>
        public static ScreenPowerNotification? TryRegister(Action<ScreenPower> changed)
        {
            ArgumentNullException.ThrowIfNull(changed);
            var notification = new ScreenPowerNotification(changed);
            var recipient = new DEVICE_NOTIFY_SUBSCRIBE_PARAMETERS
            {
                Callback = Marshal.GetFunctionPointerForDelegate(notification._callback),
            };
            return PowerSettingRegisterNotification(ConsoleDisplayState, DEVICE_NOTIFY_CALLBACK, recipient, out notification._registration) == 0
                ? notification
                : null;
        }

        private uint OnNotify(IntPtr context, uint type, IntPtr setting)
        {
            // An exception must not reach the native caller: it would end the process.
            try
            {
                if (type == PBT_POWERSETTINGCHANGE && setting != IntPtr.Zero &&
                    Marshal.ReadInt32(setting, DataLengthOffset) >= sizeof(int))
                    _changed((ScreenPower)Marshal.ReadInt32(setting, DataOffset));
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceError($"ScreenPowerNotification: {ex}");
            }
            return 0;
        }

        public void Dispose()
        {
            if (_registration == IntPtr.Zero) return;
            _ = PowerSettingUnregisterNotification(_registration);
            _registration = IntPtr.Zero;
            GC.KeepAlive(_callback);
        }
    }
}
