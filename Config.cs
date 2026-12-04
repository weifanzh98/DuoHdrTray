using System;
using System.IO;
using System.Text;

internal enum HdrMode
{
    UpperOn,
    LowerOn,
    BothOn,
    BothOff
}

internal sealed class AppConfig
{
    public HdrMode Mode = HdrMode.UpperOn;
    public bool AutoApply = true;

    public static string AppDir
    {
        get
        {
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "DuoHdrTray");
        }
    }

    public static string ConfigPath
    {
        get { return Path.Combine(AppDir, "config.ini"); }
    }

    public static string LogPath
    {
        get { return Path.Combine(AppDir, "guard.log"); }
    }

    public static AppConfig Load()
    {
        AppConfig cfg = new AppConfig();
        if (!File.Exists(ConfigPath))
            return cfg;

        string[] lines = File.ReadAllLines(ConfigPath, Encoding.UTF8);
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i].Trim();
            if (line.Length == 0 || line[0] == '#' || line[0] == ';')
                continue;
            int eq = line.IndexOf('=');
            if (eq <= 0)
                continue;
            string key = line.Substring(0, eq).Trim();
            string val = line.Substring(eq + 1).Trim();
            if (string.Equals(key, "Mode", StringComparison.OrdinalIgnoreCase))
            {
                HdrMode parsed;
                if (TryParseMode(val, out parsed))
                    cfg.Mode = parsed;
                else
                    Logger.Warn("config Mode invalid: " + val);
            }
            else if (string.Equals(key, "Enabled", StringComparison.OrdinalIgnoreCase)
                     || string.Equals(key, "AutoApply", StringComparison.OrdinalIgnoreCase))
            {
                cfg.AutoApply = IsTruthy(val);
            }
        }
        return cfg;
    }

    public void Save()
    {
        Directory.CreateDirectory(AppDir);
        string text = string.Format(
            "# DuoHdrTray\r\nMode={0}\r\nAutoApply={1}\r\n",
            ModeToString(Mode),
            AutoApply ? "1" : "0");
        string tmp = ConfigPath + ".tmp";
        File.WriteAllText(tmp, text, new UTF8Encoding(false));
        if (File.Exists(ConfigPath))
            File.Delete(ConfigPath);
        File.Move(tmp, ConfigPath);
    }

    public static bool TryParseMode(string s, out HdrMode mode)
    {
        mode = HdrMode.UpperOn;
        if (string.IsNullOrEmpty(s))
            return false;
        switch (s.Trim().ToLowerInvariant())
        {
            case "upperon":
            case "upper":
            case "上开":
                mode = HdrMode.UpperOn;
                return true;
            case "loweron":
            case "lower":
            case "下开":
                mode = HdrMode.LowerOn;
                return true;
            case "bothon":
            case "双开":
                mode = HdrMode.BothOn;
                return true;
            case "bothoff":
            case "双关":
                mode = HdrMode.BothOff;
                return true;
            default:
                return false;
        }
    }

    public static string ModeToString(HdrMode mode)
    {
        switch (mode)
        {
            case HdrMode.LowerOn: return "LowerOn";
            case HdrMode.BothOn: return "BothOn";
            case HdrMode.BothOff: return "BothOff";
            default: return "UpperOn";
        }
    }

    public static string ModeDisplayName(HdrMode mode)
    {
        switch (mode)
        {
            case HdrMode.LowerOn: return "下开";
            case HdrMode.BothOn: return "双开";
            case HdrMode.BothOff: return "双关";
            default: return "上开";
        }
    }

    public static void DesiredHdr(HdrMode mode, out bool upperOn, out bool lowerOn)
    {
        switch (mode)
        {
            case HdrMode.LowerOn:
                upperOn = false;
                lowerOn = true;
                break;
            case HdrMode.BothOn:
                upperOn = true;
                lowerOn = true;
                break;
            case HdrMode.BothOff:
                upperOn = false;
                lowerOn = false;
                break;
            default:
                upperOn = true;
                lowerOn = false;
                break;
        }
    }

    private static bool IsTruthy(string val)
    {
        if (string.IsNullOrEmpty(val))
            return false;
        val = val.Trim();
        return val == "1"
            || string.Equals(val, "true", StringComparison.OrdinalIgnoreCase)
            || string.Equals(val, "yes", StringComparison.OrdinalIgnoreCase)
            || string.Equals(val, "on", StringComparison.OrdinalIgnoreCase);
    }
}
