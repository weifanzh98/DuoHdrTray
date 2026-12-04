using System.Runtime.InteropServices;

internal static class PowerNative
{
    [StructLayout(LayoutKind.Sequential)]
    public struct SYSTEM_POWER_STATUS
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public int BatteryLifeTime;
        public int BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll")]
    private static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS sps);

    /// <summary>true = AC online, false = battery/unknown treated as not AC.</summary>
    public static bool IsAcOnline()
    {
        SYSTEM_POWER_STATUS sps;
        if (!GetSystemPowerStatus(out sps))
            return true; // fail open: do not invent battery gate
        return sps.ACLineStatus == 1;
    }

    public static string AcLabel()
    {
        SYSTEM_POWER_STATUS sps;
        if (!GetSystemPowerStatus(out sps))
            return "AC=?";
        if (sps.ACLineStatus == 1)
            return "AC=1";
        if (sps.ACLineStatus == 0)
            return "AC=0";
        return "AC=?";
    }
}
