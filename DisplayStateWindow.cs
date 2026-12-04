using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

/// <summary>
/// Hidden window that receives GUID_CONSOLE_DISPLAY_STATE notifications and calls back
/// when the console display goes from off to on (e.g. waking from Modern Standby,
/// which usually does not raise a Resume event).
/// </summary>
internal sealed class DisplayStateWindow : NativeWindow, IDisposable
{
    private const int WM_POWERBROADCAST = 0x0218;
    private const int PBT_POWERSETTINGCHANGE = 0x8013;
    private const int DEVICE_NOTIFY_WINDOW_HANDLE = 0;
    private static readonly Guid ConsoleDisplayState = new Guid("6FE69556-704A-47A0-8F24-C28D936FDA47");

    private readonly Action _turnedOn;
    private IntPtr _notify;
    private int _lastState = -1; // 0 = off, 1 = on, 2 = dimmed; -1 = not yet known

    public DisplayStateWindow(Action turnedOn)
    {
        _turnedOn = turnedOn;
        CreateHandle(new CreateParams());
        Guid g = ConsoleDisplayState;
        _notify = RegisterPowerSettingNotification(Handle, ref g, DEVICE_NOTIFY_WINDOW_HANDLE);
        if (_notify == IntPtr.Zero)
            Logger.Warn("RegisterPowerSettingNotification failed err=" + Marshal.GetLastWin32Error());
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_POWERBROADCAST
            && m.WParam.ToInt64() == PBT_POWERSETTINGCHANGE
            && m.LParam != IntPtr.Zero)
        {
            POWERBROADCAST_SETTING s = (POWERBROADCAST_SETTING)Marshal.PtrToStructure(
                m.LParam, typeof(POWERBROADCAST_SETTING));
            if (s.PowerSetting == ConsoleDisplayState && s.DataLength >= 4)
            {
                int prev = _lastState;
                _lastState = s.Data;
                // Registration delivers the current state once (prev = -1): ignore it.
                if (prev == 0 && s.Data != 0)
                {
                    try { _turnedOn(); }
                    catch (Exception ex) { Logger.Error("display-on callback: " + ex.Message); }
                }
            }
        }
        base.WndProc(ref m);
    }

    public void Dispose()
    {
        if (_notify != IntPtr.Zero)
        {
            UnregisterPowerSettingNotification(_notify);
            _notify = IntPtr.Zero;
        }
        if (Handle != IntPtr.Zero)
            DestroyHandle();
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct POWERBROADCAST_SETTING
    {
        public Guid PowerSetting;
        public uint DataLength;
        public int Data; // DWORD for GUID_CONSOLE_DISPLAY_STATE
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr RegisterPowerSettingNotification(IntPtr hRecipient, ref Guid powerSettingGuid, int flags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterPowerSettingNotification(IntPtr handle);
}
