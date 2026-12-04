using System;
using System.Drawing;
using System.Windows.Forms;

internal sealed class TrayApp : ApplicationContext
{
    private readonly NotifyIcon _icon;
    private readonly ContextMenuStrip _menu;
    private readonly ToolStripMenuItem _miUpperOn;
    private readonly ToolStripMenuItem _miLowerOn;
    private readonly ToolStripMenuItem _miBothOn;
    private readonly ToolStripMenuItem _miBothOff;
    private readonly ToolStripMenuItem _miAuto;
    private readonly ToolStripMenuItem _miStatus;
    private readonly System.Windows.Forms.Timer _debounce;
    private readonly System.Windows.Forms.Timer _recheck;
    private readonly System.Windows.Forms.Timer _displayOnCheck;
    private readonly DisplayStateWindow _displayState;
    private AppConfig _cfg;
    private string _lastSignature;
    private bool _lastAcOnline;
    private bool _suppressEvents;
    private bool _forceApplyAfterDebounce;

    public TrayApp(AppConfig cfg)
    {
        _cfg = cfg;
        _menu = new ContextMenuStrip();
        _menu.Opening += MenuOnOpening;

        _miStatus = new ToolStripMenuItem("当前：…");
        _miStatus.Enabled = false;
        _menu.Items.Add(_miStatus);
        _menu.Items.Add(new ToolStripSeparator());

        _miUpperOn = MakeModeItem(HdrMode.UpperOn);
        _miLowerOn = MakeModeItem(HdrMode.LowerOn);
        _miBothOn = MakeModeItem(HdrMode.BothOn);
        _miBothOff = MakeModeItem(HdrMode.BothOff);
        _menu.Items.Add(_miUpperOn);
        _menu.Items.Add(_miLowerOn);
        _menu.Items.Add(_miBothOn);
        _menu.Items.Add(_miBothOff);
        _menu.Items.Add(new ToolStripSeparator());

        _miAuto = new ToolStripMenuItem("自动应用（登录/屏幕重连）");
        _miAuto.Click += AutoOnClick;
        _menu.Items.Add(_miAuto);
        _menu.Items.Add(new ToolStripSeparator());

        ToolStripMenuItem exit = new ToolStripMenuItem("退出");
        exit.Click += ExitOnClick;
        _menu.Items.Add(exit);

        _icon = new NotifyIcon();
        _icon.Text = "DuoHdrTray";
        _icon.Icon = CreateIcon();
        _icon.ContextMenuStrip = _menu;
        _icon.Visible = true;

        _debounce = new System.Windows.Forms.Timer();
        _debounce.Interval = 1800;
        _debounce.Tick += DebounceOnTick;

        _recheck = new System.Windows.Forms.Timer();
        _recheck.Interval = 12000;
        _recheck.Tick += RecheckOnTick;

        // Modern Standby wake usually sends no Resume; re-check when the console display turns back on.
        _displayOnCheck = new System.Windows.Forms.Timer();
        _displayOnCheck.Interval = 2500;
        _displayOnCheck.Tick += DisplayOnCheckOnTick;
        _displayState = new DisplayStateWindow(DisplayStateOnTurnedOn);

        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += SystemEventsOnDisplaySettingsChanged;
        Microsoft.Win32.SystemEvents.PowerModeChanged += SystemEventsOnPowerModeChanged;

        _lastAcOnline = PowerNative.IsAcOnline();
        RefreshMenuChecks(HdrController.Capture());
        _lastSignature = HdrController.GetPanelSignature();

        if (_cfg.AutoApply)
        {
            ApplyNow(true, false);
            _recheck.Start();
        }
        else
        {
            Logger.Info("start AutoApply=0; skip initial apply");
        }
    }

    private ToolStripMenuItem MakeModeItem(HdrMode mode)
    {
        ToolStripMenuItem mi = new ToolStripMenuItem(HdrController.ModeMenuText(mode, null, mode));
        mi.Tag = mode;
        mi.Click += ModeOnClick;
        return mi;
    }

    private void MenuOnOpening(object sender, System.ComponentModel.CancelEventArgs e)
    {
        DisplaySnapshot snap = HdrController.Capture();
        _miStatus.Text = HdrController.FormatStatusLine(snap, _cfg.Mode);
        RefreshMenuChecks(snap);
    }

    private void RefreshMenuChecks(DisplaySnapshot snap)
    {
        if (snap == null)
            snap = HdrController.Capture();

        _miUpperOn.Text = HdrController.ModeMenuText(HdrMode.UpperOn, snap, _cfg.Mode);
        _miLowerOn.Text = HdrController.ModeMenuText(HdrMode.LowerOn, snap, _cfg.Mode);
        _miBothOn.Text = HdrController.ModeMenuText(HdrMode.BothOn, snap, _cfg.Mode);
        _miBothOff.Text = HdrController.ModeMenuText(HdrMode.BothOff, snap, _cfg.Mode);

        _miUpperOn.Enabled = HdrController.ModeSelectable(HdrMode.UpperOn, _cfg.Mode, snap);
        _miLowerOn.Enabled = HdrController.ModeSelectable(HdrMode.LowerOn, _cfg.Mode, snap);
        _miBothOn.Enabled = HdrController.ModeSelectable(HdrMode.BothOn, _cfg.Mode, snap);
        _miBothOff.Enabled = true;

        _miUpperOn.Checked = _cfg.Mode == HdrMode.UpperOn;
        _miLowerOn.Checked = _cfg.Mode == HdrMode.LowerOn;
        _miBothOn.Checked = _cfg.Mode == HdrMode.BothOn;
        _miBothOff.Checked = _cfg.Mode == HdrMode.BothOff;
        _miAuto.Checked = _cfg.AutoApply;
        _miAuto.Enabled = true;

        string tip = "DuoHdrTray · " + AppConfig.ModeDisplayName(_cfg.Mode);
        if (!snap.AcOnline)
            tip += " · 电池";
        if (HdrController.IsAutoSuspended)
            tip += " · 暂停自动";
        if (tip.Length > 63)
            tip = tip.Substring(0, 63);
        _icon.Text = tip;
    }

    private void ModeOnClick(object sender, EventArgs e)
    {
        ToolStripMenuItem mi = sender as ToolStripMenuItem;
        if (mi == null || !(mi.Tag is HdrMode))
            return;
        HdrMode mode = (HdrMode)mi.Tag;

        DisplaySnapshot snap = HdrController.Capture();
        if (!HdrController.ModeSelectable(mode, _cfg.Mode, snap))
        {
            Logger.Info("mode click ignored (not selectable): " + AppConfig.ModeToString(mode));
            return;
        }

        _cfg.Mode = mode;
        _cfg.Save();
        HdrController.ClearFlapAndRejects();
        Logger.Info("mode -> " + AppConfig.ModeToString(mode));
        ApplyNow(false, false);
        RefreshMenuChecks(null);
    }

    private void AutoOnClick(object sender, EventArgs e)
    {
        _cfg.AutoApply = !_cfg.AutoApply;
        _cfg.Save();
        Logger.Info("AutoApply -> " + (_cfg.AutoApply ? "1" : "0"));
        if (_cfg.AutoApply)
            HdrController.ClearFlap();
        RefreshMenuChecks(null);
    }

    private void ApplyNow(bool automatic, bool force)
    {
        try
        {
            _suppressEvents = true;
            ApplyResult r = HdrController.Apply(_cfg.Mode, automatic);
            _lastSignature = string.IsNullOrEmpty(r.PanelSignature)
                ? HdrController.GetPanelSignature()
                : r.PanelSignature;
            if (r.Snapshot != null)
                _lastAcOnline = r.Snapshot.AcOnline;
            if (force)
                Logger.Info("forced apply done");
        }
        catch (Exception ex)
        {
            Logger.Error("Apply exception: " + ex.Message);
        }
        finally
        {
            _suppressEvents = false;
            RefreshMenuChecks(null);
        }
    }

    private void SystemEventsOnDisplaySettingsChanged(object sender, EventArgs e)
    {
        if (_suppressEvents || !_cfg.AutoApply)
            return;
        // do not clear _forceApplyAfterDebounce — power change may have set it
        _debounce.Stop();
        _debounce.Start();
    }

    private void SystemEventsOnPowerModeChanged(object sender, Microsoft.Win32.PowerModeChangedEventArgs e)
    {
        if (_suppressEvents)
            return;

        if (e.Mode == Microsoft.Win32.PowerModes.StatusChange)
        {
            bool ac = PowerNative.IsAcOnline();
            if (ac == _lastAcOnline)
                return;
            Logger.Info("AC change " + (_lastAcOnline ? 1 : 0) + " -> " + (ac ? 1 : 0));
            _lastAcOnline = ac;
            HdrController.ClearSessionRejects();
            if (!_cfg.AutoApply)
                return;
            _forceApplyAfterDebounce = true;
            _debounce.Stop();
            _debounce.Start();
            return;
        }

        if (e.Mode == Microsoft.Win32.PowerModes.Resume)
        {
            if (!_cfg.AutoApply)
                return;
            HdrController.ClearSessionRejects();
            _forceApplyAfterDebounce = true;
            _debounce.Stop();
            _debounce.Start();
        }
    }

    private void DebounceOnTick(object sender, EventArgs e)
    {
        _debounce.Stop();
        if (!_cfg.AutoApply)
        {
            _forceApplyAfterDebounce = false;
            return;
        }

        if (_forceApplyAfterDebounce)
        {
            _forceApplyAfterDebounce = false;
            Logger.Info("power/resume forced apply");
            ApplyNow(true, true);
            return;
        }

        string sig = HdrController.GetPanelSignature();
        if (string.Equals(sig, _lastSignature, StringComparison.Ordinal))
        {
            Logger.Info("display event ignored (signature unchanged)");
            return;
        }
        Logger.Info("display event apply; sig " + _lastSignature + " -> " + sig);
        ApplyNow(true, false);
    }

    private void RecheckOnTick(object sender, EventArgs e)
    {
        _recheck.Stop();
        if (!_cfg.AutoApply)
            return;
        Logger.Info("startup recheck");
        ApplyNow(true, false);
    }

    private void DisplayStateOnTurnedOn()
    {
        if (!_cfg.AutoApply)
            return;
        _displayOnCheck.Stop();
        _displayOnCheck.Start();
    }

    private void DisplayOnCheckOnTick(object sender, EventArgs e)
    {
        _displayOnCheck.Stop();
        if (!_cfg.AutoApply)
            return;
        // Normal automatic apply: reads only when state already matches; FLAP / session-reject still apply.
        Logger.Info("display-on check");
        ApplyNow(true, false);
    }

    private void ExitOnClick(object sender, EventArgs e)
    {
        Shutdown();
    }

    public void Shutdown()
    {
        try
        {
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= SystemEventsOnDisplaySettingsChanged;
            Microsoft.Win32.SystemEvents.PowerModeChanged -= SystemEventsOnPowerModeChanged;
        }
        catch { }
        _debounce.Stop();
        _recheck.Stop();
        _displayOnCheck.Stop();
        _displayState.Dispose();
        _icon.Visible = false;
        _icon.Dispose();
        _menu.Dispose();
        ExitThread();
    }

    private static Icon CreateIcon()
    {
        Bitmap bmp = new Bitmap(16, 16);
        using (Graphics g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.Transparent);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.None;
            using (Brush b = new SolidBrush(Color.FromArgb(30, 30, 30)))
                g.FillRectangle(b, 1, 1, 14, 14);
            using (Brush b = new SolidBrush(Color.FromArgb(0, 180, 120)))
                g.FillRectangle(b, 3, 3, 10, 5);
            using (Brush b = new SolidBrush(Color.FromArgb(80, 80, 80)))
                g.FillRectangle(b, 3, 9, 10, 4);
        }
        IntPtr h = bmp.GetHicon();
        Icon ico = Icon.FromHandle(h);
        Icon clone = (Icon)ico.Clone();
        NativeMethods.DestroyIcon(h);
        bmp.Dispose();
        return clone;
    }

    private static class NativeMethods
    {
        [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
        public static extern bool DestroyIcon(IntPtr hIcon);
    }
}
