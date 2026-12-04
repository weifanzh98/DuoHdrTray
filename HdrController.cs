using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

internal sealed class PanelTarget
{
    public string Role; // upper | lower
    public CcdNative.LUID AdapterId;
    public uint TargetId;
    public uint OutputTechnology;
    public string DevicePath;
    public string FriendlyName;
}

internal sealed class PanelColor
{
    public bool Ok;
    public uint Value;
    public int ActiveColorMode;
    public bool HdrSupported;
    public bool HdrUserEnabled;
    public bool LimitedByPolicy;
    public bool ActuallyHdr;

    public static PanelColor FromInfo(CcdNative.DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO_2 info, bool ok)
    {
        PanelColor c = new PanelColor();
        c.Ok = ok;
        if (!ok)
            return c;
        c.Value = info.value;
        c.ActiveColorMode = info.activeColorMode;
        c.HdrSupported = info.HighDynamicRangeSupported;
        c.HdrUserEnabled = info.HighDynamicRangeUserEnabled;
        c.LimitedByPolicy = info.AdvancedColorLimitedByPolicy;
        c.ActuallyHdr = info.activeColorMode == 2; // DISPLAYCONFIG_ADVANCED_COLOR_MODE_HDR
        return c;
    }

    /// <summary>Can we newly enable / keep real HDR output on this panel right now?</summary>
    public bool CanAchieveHdrOutput
    {
        get
        {
            if (!Ok)
                return true; // unknown: do not gray
            if (!HdrSupported)
                return false;
            if (LimitedByPolicy && !ActuallyHdr)
                return false;
            return true;
        }
    }

    public bool PolicyBlocksEnable
    {
        get { return Ok && LimitedByPolicy && !ActuallyHdr; }
    }

    public string ActualLabel
    {
        get
        {
            if (!Ok)
                return "?";
            return ActuallyHdr ? "HDR" : "SDR";
        }
    }
}

internal sealed class DisplaySnapshot
{
    public bool Ambiguous;
    public bool AcOnline;
    public string AcLabel;
    public string Signature;
    public PanelTarget Upper;
    public PanelTarget Lower;
    public PanelColor UpperColor;
    public PanelColor LowerColor;
    public List<string> Dump = new List<string>();

    public bool UpperPresent { get { return Upper != null; } }
    public bool LowerPresent { get { return Lower != null; } }
}

internal sealed class ApplyResult
{
    public bool Ambiguous;
    public bool Wrote;
    public string Summary;
    public string PanelSignature;
    public DisplaySnapshot Snapshot;
}

internal static class HdrController
{
    private const int FlapWindowSeconds = 60;
    private const int FlapMaxWrites = 3;

    private static readonly object Gate = new object();
    private static readonly Queue<DateTime> UpperWrites = new Queue<DateTime>();
    private static readonly Queue<DateTime> LowerWrites = new Queue<DateTime>();
    private static bool UpperFlap;
    private static bool LowerFlap;
    private static bool UpperSessionReject;
    private static bool LowerSessionReject;

    public static bool IsAutoSuspended
    {
        get { lock (Gate) { return UpperFlap || LowerFlap; } }
    }

    public static void ClearFlap()
    {
        lock (Gate)
        {
            UpperWrites.Clear();
            LowerWrites.Clear();
            UpperFlap = false;
            LowerFlap = false;
        }
    }

    public static void ClearSessionRejects()
    {
        lock (Gate)
        {
            UpperSessionReject = false;
            LowerSessionReject = false;
        }
    }

    public static void ClearFlapAndRejects()
    {
        lock (Gate)
        {
            UpperWrites.Clear();
            LowerWrites.Clear();
            UpperFlap = false;
            LowerFlap = false;
            UpperSessionReject = false;
            LowerSessionReject = false;
        }
    }

    public static DisplaySnapshot Capture()
    {
        lock (Gate)
        {
            return CaptureUnlocked();
        }
    }

    public static ApplyResult Apply(HdrMode mode, bool isAutomatic)
    {
        lock (Gate)
        {
            ApplyResult result = new ApplyResult();
            DisplaySnapshot snap = CaptureUnlocked();
            result.Snapshot = snap;
            result.PanelSignature = snap.Signature;

            if (snap.Ambiguous)
            {
                result.Ambiguous = true;
                result.Summary = "ambiguous panels; no change | " + string.Join(" || ", snap.Dump.ToArray());
                Logger.Warn(result.Summary);
                return result;
            }

            bool wantUpper, wantLower;
            AppConfig.DesiredHdr(mode, out wantUpper, out wantLower);

            StringBuilder sb = new StringBuilder();
            sb.AppendFormat("mode={0} auto={1} {2}",
                AppConfig.ModeToString(mode), isAutomatic ? 1 : 0, snap.AcLabel);

            if (!snap.UpperPresent)
            {
                sb.Append(" upper=absent");
            }
            else
            {
                bool wrote;
                string detail;
                ApplyOne(snap.Upper, snap.UpperColor, wantUpper, isAutomatic, "upper",
                    ref UpperSessionReject, ref UpperFlap, UpperWrites,
                    out wrote, out detail);
                result.Wrote |= wrote;
                sb.Append(' ').Append(detail);
            }

            if (!snap.LowerPresent)
            {
                sb.Append(" lower=absent");
            }
            else
            {
                bool wrote;
                string detail;
                ApplyOne(snap.Lower, snap.LowerColor, wantLower, isAutomatic, "lower",
                    ref LowerSessionReject, ref LowerFlap, LowerWrites,
                    out wrote, out detail);
                result.Wrote |= wrote;
                sb.Append(' ').Append(detail);
            }

            result.Summary = sb.ToString();
            Logger.Info(result.Summary);
            return result;
        }
    }

    public static string FormatStatusLine(DisplaySnapshot snap, HdrMode mode)
    {
        if (snap == null || snap.Ambiguous)
            return "当前：识别异常（已跳过）";

        bool wantU, wantL;
        AppConfig.DesiredHdr(mode, out wantU, out wantL);

        string u = FormatPanelStatus(snap.UpperPresent, snap.UpperColor, wantU);
        string l = FormatPanelStatus(snap.LowerPresent, snap.LowerColor, wantL);
        string line = string.Format("当前：上 {0} · 下 {1}", u, l);
        if (IsAutoSuspended)
            line += " · 点当前模式可重应用";
        return line;
    }

    public static bool ModeSelectable(HdrMode candidate, HdrMode current, DisplaySnapshot snap)
    {
        if (candidate == current)
            return true; // A: selected never gray
        if (candidate == HdrMode.BothOff)
            return true;
        if (snap == null || snap.Ambiguous)
            return true; // fail open

        bool wantU, wantL;
        AppConfig.DesiredHdr(candidate, out wantU, out wantL);

        if (wantU && snap.UpperPresent && snap.UpperColor != null && !snap.UpperColor.CanAchieveHdrOutput)
            return false;
        if (wantL && snap.LowerPresent && snap.LowerColor != null && !snap.LowerColor.CanAchieveHdrOutput)
            return false;
        return true;
    }

    public static string ModeMenuText(HdrMode mode, DisplaySnapshot snap, HdrMode current)
    {
        string baseText;
        switch (mode)
        {
            case HdrMode.LowerOn: baseText = "下开（上 SDR / 下 HDR）"; break;
            case HdrMode.BothOn: baseText = "双开"; break;
            case HdrMode.BothOff: baseText = "双关"; break;
            default: baseText = "上开（上 HDR / 下 SDR）"; break;
        }
        if (mode == current)
            return baseText;
        if (ModeSelectable(mode, current, snap))
            return baseText;
        return baseText + "（策略限制）";
    }

    public static string GetPanelSignature()
    {
        DisplaySnapshot snap = Capture();
        return snap.Signature;
    }

    private static string FormatPanelStatus(bool present, PanelColor color, bool wantHdr)
    {
        if (!present)
            return "缺";
        if (color == null || !color.Ok)
            return "?";
        string actual = color.ActualLabel;
        if (wantHdr && !color.ActuallyHdr && color.LimitedByPolicy)
            return actual + "（目标HDR·策略暂停）";
        if (wantHdr && !color.ActuallyHdr && color.HdrUserEnabled)
            return actual + "（目标HDR）";
        return actual;
    }

    private static void ApplyOne(
        PanelTarget target,
        PanelColor color,
        bool wantOn,
        bool isAutomatic,
        string role,
        ref bool sessionReject,
        ref bool flap,
        Queue<DateTime> writeTimes,
        out bool wrote,
        out string detail)
    {
        wrote = false;
        detail = role + "=skip";

        if (color == null || !color.Ok)
        {
            detail = role + "=color-fail";
            Logger.Warn("GET_ADVANCED_COLOR_INFO_2 failed for " + role);
            return;
        }

        detail = string.Format(
            "{0}=val:0x{1:X}/mode:{2}/lim:{3}/user:{4}/want:{5}",
            role, color.Value, color.ActiveColorMode, color.LimitedByPolicy ? 1 : 0,
            color.HdrUserEnabled ? 1 : 0, wantOn ? 1 : 0);

        if (!color.HdrSupported)
        {
            detail += "/nosup";
            Logger.Warn(role + " HDR not supported; skip");
            return;
        }

        if (isAutomatic && flap)
        {
            detail += "/flap";
            return;
        }

        if (isAutomatic && sessionReject)
        {
            detail += "/session-reject";
            return;
        }

        // Policy blocks enabling HDR: never write 1, and never write 0 to "fix" it.
        if (wantOn && color.PolicyBlocksEnable)
        {
            detail += "/policy-skip";
            Logger.Info(role + " policy blocks HDR enable; skip SET");
            return;
        }

        bool before = color.HdrUserEnabled;
        if (before == wantOn)
        {
            detail += "/noop";
            return;
        }

        CcdNative.DISPLAYCONFIG_SET_HDR_STATE set = new CcdNative.DISPLAYCONFIG_SET_HDR_STATE();
        set.header.type = CcdNative.DISPLAYCONFIG_DEVICE_INFO_SET_HDR_STATE;
        set.header.size = (uint)Marshal.SizeOf(typeof(CcdNative.DISPLAYCONFIG_SET_HDR_STATE));
        set.header.adapterId = target.AdapterId;
        set.header.id = target.TargetId;
        set.EnableHdr = wantOn;

        int rc = CcdNative.DisplayConfigSetDeviceInfo(ref set);
        wrote = true;
        NoteWrite(writeTimes, ref flap, role);
        Thread.Sleep(300);

        CcdNative.DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO_2 info2;
        bool? after = null;
        if (TryGetColorInfo(target, out info2) && info2.HighDynamicRangeSupported)
            after = info2.HighDynamicRangeUserEnabled;

        // Retry once only when policy was not blocking (battery limited already skipped above).
        if (after.HasValue && after.Value != wantOn && !color.LimitedByPolicy)
        {
            rc = CcdNative.DisplayConfigSetDeviceInfo(ref set);
            NoteWrite(writeTimes, ref flap, role);
            Thread.Sleep(300);
            if (TryGetColorInfo(target, out info2) && info2.HighDynamicRangeSupported)
                after = info2.HighDynamicRangeUserEnabled;
        }

        if (after.HasValue && after.Value != wantOn)
        {
            sessionReject = true;
            detail += "/reject";
            Logger.Warn(string.Format(
                "{0} session reject after SET want={1} after={2}",
                role, wantOn ? 1 : 0, after.Value ? 1 : 0));
        }

        detail += string.Format("/wrote:1/rc:{0}/after:{1}",
            rc, after.HasValue ? (after.Value ? "1" : "0") : "?");

        Logger.Info(string.Format(
            "{0} SET_HDR_STATE want={1} before={2} rc={3} after={4} tech=0x{5:X} value=0x{6:X} activeMode={7} lim={8}",
            role, wantOn ? 1 : 0, before ? 1 : 0, rc,
            after.HasValue ? (after.Value ? "1" : "0") : "?",
            target.OutputTechnology, color.Value, color.ActiveColorMode, color.LimitedByPolicy ? 1 : 0));
    }

    private static void NoteWrite(Queue<DateTime> q, ref bool flap, string role)
    {
        DateTime now = DateTime.UtcNow;
        q.Enqueue(now);
        while (q.Count > 0 && (now - q.Peek()).TotalSeconds > FlapWindowSeconds)
            q.Dequeue();
        if (q.Count >= FlapMaxWrites)
        {
            flap = true;
            Logger.Warn("FLAP: " + role + " auto apply suspended (3 writes / 60s)");
        }
    }

    private static DisplaySnapshot CaptureUnlocked()
    {
        DisplaySnapshot snap = new DisplaySnapshot();
        snap.AcOnline = PowerNative.IsAcOnline();
        snap.AcLabel = PowerNative.AcLabel();
        snap.UpperColor = new PanelColor();
        snap.LowerColor = new PanelColor();

        List<PanelTarget> uppers;
        List<PanelTarget> lowers;
        if (!TryClassify(out uppers, out lowers, snap.Dump))
        {
            snap.Ambiguous = true;
            snap.Signature = "ambiguous";
            return snap;
        }

        if (uppers.Count == 1)
        {
            snap.Upper = uppers[0];
            CcdNative.DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO_2 info;
            bool ok = TryGetColorInfo(snap.Upper, out info);
            snap.UpperColor = PanelColor.FromInfo(info, ok);
        }
        if (lowers.Count == 1)
        {
            snap.Lower = lowers[0];
            CcdNative.DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO_2 info;
            bool ok = TryGetColorInfo(snap.Lower, out info);
            snap.LowerColor = PanelColor.FromInfo(info, ok);
        }

        snap.Signature = BuildSignature(uppers, lowers);
        return snap;
    }

    private static string BuildSignature(List<PanelTarget> uppers, List<PanelTarget> lowers)
    {
        StringBuilder sb = new StringBuilder();
        for (int i = 0; i < uppers.Count; i++)
            sb.AppendFormat("U:{0}/{1}/{2};", uppers[i].AdapterId, uppers[i].TargetId, uppers[i].OutputTechnology);
        for (int i = 0; i < lowers.Count; i++)
            sb.AppendFormat("L:{0}/{1}/{2};", lowers[i].AdapterId, lowers[i].TargetId, lowers[i].OutputTechnology);
        if (sb.Length == 0)
            return "none";
        return sb.ToString();
    }

    private static bool TryClassify(out List<PanelTarget> uppers, out List<PanelTarget> lowers, List<string> dump)
    {
        uppers = new List<PanelTarget>();
        lowers = new List<PanelTarget>();

        CcdNative.DISPLAYCONFIG_PATH_INFO[] paths;
        if (!QueryPaths(out paths))
            return false;

        List<PanelTarget> sdc = new List<PanelTarget>();
        for (int i = 0; i < paths.Length; i++)
        {
            CcdNative.DISPLAYCONFIG_PATH_INFO path = paths[i];
            CcdNative.DISPLAYCONFIG_TARGET_DEVICE_NAME name = new CcdNative.DISPLAYCONFIG_TARGET_DEVICE_NAME();
            name.header.type = CcdNative.DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME;
            name.header.size = (uint)Marshal.SizeOf(typeof(CcdNative.DISPLAYCONFIG_TARGET_DEVICE_NAME));
            name.header.adapterId = path.targetInfo.adapterId;
            name.header.id = path.targetInfo.id;
            int rc = CcdNative.DisplayConfigGetDeviceInfo(ref name);
            string pathStr = rc == 0 ? name.monitorDevicePath : "";
            string friendly = rc == 0 ? name.monitorFriendlyDeviceName : "";
            uint tech = path.targetInfo.outputTechnology;

            dump.Add(string.Format("tech=0x{0:X} path={1} name={2} rc={3}",
                tech, pathStr, friendly, rc));

            if (rc != 0 || string.IsNullOrEmpty(pathStr))
                continue;
            if (pathStr.IndexOf("#SDC422C#", StringComparison.OrdinalIgnoreCase) < 0)
                continue;

            PanelTarget t = new PanelTarget();
            t.AdapterId = path.targetInfo.adapterId;
            t.TargetId = path.targetInfo.id;
            t.OutputTechnology = tech;
            t.DevicePath = pathStr;
            t.FriendlyName = friendly;
            sdc.Add(t);
        }

        List<PanelTarget> fallbackLower = new List<PanelTarget>();
        for (int i = 0; i < sdc.Count; i++)
        {
            PanelTarget t = sdc[i];
            if (IsUpperTech(t.OutputTechnology))
            {
                t.Role = "upper";
                uppers.Add(t);
            }
            else if (IsLowerTechWhitelisted(t.OutputTechnology))
            {
                t.Role = "lower";
                lowers.Add(t);
            }
            else
            {
                t.Role = "sdc-other";
                fallbackLower.Add(t);
                Logger.Warn(string.Format(
                    "SDC422C unexpected tech=0x{0:X} path={1}",
                    t.OutputTechnology, t.DevicePath));
            }
        }

        if (lowers.Count == 0 && fallbackLower.Count == 1)
        {
            PanelTarget t = fallbackLower[0];
            t.Role = "lower";
            lowers.Add(t);
            Logger.Warn(string.Format(
                "lower via fallback tech=0x{0:X} path={1}",
                t.OutputTechnology, t.DevicePath));
        }
        else if (lowers.Count == 0 && fallbackLower.Count > 1)
        {
            return false;
        }

        if (uppers.Count > 1 || lowers.Count > 1)
            return false;
        return true;
    }

    private static bool IsUpperTech(uint tech)
    {
        return tech == CcdNative.DISPLAYCONFIG_OUTPUT_TECHNOLOGY_INTERNAL
            || tech == CcdNative.DISPLAYCONFIG_OUTPUT_TECHNOLOGY_DISPLAYPORT_EMBEDDED;
    }

    private static bool IsLowerTechWhitelisted(uint tech)
    {
        return tech == CcdNative.DISPLAYCONFIG_OUTPUT_TECHNOLOGY_DISPLAYPORT_EXTERNAL;
    }

    private static bool QueryPaths(out CcdNative.DISPLAYCONFIG_PATH_INFO[] paths)
    {
        paths = new CcdNative.DISPLAYCONFIG_PATH_INFO[0];
        uint pathCount;
        uint modeCount;
        int rc = CcdNative.GetDisplayConfigBufferSizes(CcdNative.QDC_ONLY_ACTIVE_PATHS, out pathCount, out modeCount);
        if (rc != 0)
        {
            Logger.Error("GetDisplayConfigBufferSizes rc=" + rc);
            return false;
        }
        paths = new CcdNative.DISPLAYCONFIG_PATH_INFO[pathCount];
        CcdNative.DISPLAYCONFIG_MODE_INFO[] modes = new CcdNative.DISPLAYCONFIG_MODE_INFO[modeCount];
        rc = CcdNative.QueryDisplayConfig(CcdNative.QDC_ONLY_ACTIVE_PATHS, ref pathCount, paths, ref modeCount, modes, IntPtr.Zero);
        if (rc != 0)
        {
            Logger.Error("QueryDisplayConfig rc=" + rc);
            paths = new CcdNative.DISPLAYCONFIG_PATH_INFO[0];
            return false;
        }
        if (pathCount != paths.Length)
        {
            CcdNative.DISPLAYCONFIG_PATH_INFO[] trimmed = new CcdNative.DISPLAYCONFIG_PATH_INFO[pathCount];
            Array.Copy(paths, trimmed, pathCount);
            paths = trimmed;
        }
        return true;
    }

    private static bool TryGetColorInfo(PanelTarget target, out CcdNative.DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO_2 info)
    {
        info = new CcdNative.DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO_2();
        info.header.type = CcdNative.DISPLAYCONFIG_DEVICE_INFO_GET_ADVANCED_COLOR_INFO_2;
        info.header.size = (uint)Marshal.SizeOf(typeof(CcdNative.DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO_2));
        info.header.adapterId = target.AdapterId;
        info.header.id = target.TargetId;
        int rc = CcdNative.DisplayConfigGetDeviceInfo(ref info);
        return rc == 0;
    }
}
