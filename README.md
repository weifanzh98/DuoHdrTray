# DuoHdrTray

A tiny Windows tray app that sets HDR **separately for the upper and lower screen** of a dual-screen laptop, and keeps it that way after reboots and display changes.

Built for the **ASUS ROG Zephyrus Duo 16 (GX651AX)**. It is a personal tool shared as-is.

> Unofficial personal tool. Not affiliated with or endorsed by ASUS or Microsoft.

[中文说明见下方](#中文说明)

## The problem

On this laptop both built-in screens are the same panel model (`SDC422C`), and Windows ties them together in awkward ways:

- When the lower screen has HDR on, ASUS ScreenXpert can't change its brightness.
- After a reboot Windows often turns HDR on for the lower screen again, and flips the upper screen to SDR, because both screens share one saved display record.

DuoHdrTray re-applies the HDR combination you picked at logon and whenever the screens change, so you don't have to fix it in Settings every time.

## Features

- Four modes in the tray menu: **Upper on** (upper HDR / lower SDR), **Lower on**, **Both on**, **Both off**. Clicking a mode applies it immediately; clicking the current mode again re-applies it.
- **Auto apply** toggle: applies the mode at startup (plus one re-check 12 s later), when the set of screens changes, after plugging/unplugging AC, after resume from hibernate, and when the screens turn back on (waking from Modern Standby sends no resume event, and Windows tends to re-enable HDR on the lower screen then). No polling.
- Battery-aware: on battery Windows marks HDR as *limited by policy*. The app then skips the write instead of fighting the policy, and greys out modes that can't take effect right now (the selected mode is never greyed out).
- Flap protection: if one screen needs 3 writes within 60 s, automatic apply pauses for that screen. Picking a mode in the menu resumes it.
- Only touches the two built-in panels. External monitors are never changed.
- Uses only the documented display-config API (`DisplayConfigSetDeviceInfo` with `SET_HDR_STATE`). It does not edit the registry, EDID, or vendor software settings.
- Single small exe, no installer, no service, no admin rights. Idle: about 0 CPU and ~30 MB RAM.

## How screens are identified

- Panel identity: the monitor device path contains `#SDC422C#`.
- Upper screen: output technology `INTERNAL` (or `DISPLAYPORT_EMBEDDED`).
- Lower screen: output technology `DISPLAYPORT_EXTERNAL` (0xA).
- If more than one candidate is found for either role, the app changes nothing and logs `ambiguous`.

**Other laptops**: the panel ID and the rules above are hard-coded in `HdrController.cs` (`TryClassify`, `IsUpperTech`, `IsLowerTechWhitelisted`). On different hardware you will need to adjust them; check `guard.log`, which lists every active display path with its `tech=` value.

## Requirements

- Windows 11. Tested on build 26300. The display-config device-info types it uses, 15 and 16 (`GET_ADVANCED_COLOR_INFO_2` / `SET_HDR_STATE`), are not available on older Windows versions; they probably arrived with 24H2 (build 26100), but Microsoft's documentation doesn't state a minimum version, so this is unconfirmed.
- .NET Framework 4.8 (included with Windows 11). The build uses the `csc.exe` that ships with it; no Visual Studio or SDK needed.

## Build

```powershell
.\build.bat
```

Output: `bin\DuoHdrTray.exe`.

## Install / uninstall

```powershell
powershell -ExecutionPolicy Bypass -File install.ps1
```

`install.ps1` builds the exe, stops any running copy, copies it to `%LOCALAPPDATA%\DuoHdrTray\`, writes a default `config.ini` if none exists, adds a `DuoHdrTray.lnk` shortcut to your Startup folder, and starts the app.

```powershell
powershell -ExecutionPolicy Bypass -File uninstall.ps1
```

`uninstall.ps1` stops the app, removes the Startup shortcut, and deletes `%LOCALAPPDATA%\DuoHdrTray\` (including config and log).

## Config

`%LOCALAPPDATA%\DuoHdrTray\config.ini` (the tray menu writes it for you):

| key | values | meaning |
|---|---|---|
| `Mode` | `UpperOn` / `LowerOn` / `BothOn` / `BothOff` | which screens get HDR |
| `AutoApply` | `1` / `0` | re-apply automatically at logon and on display/power changes |

Log: `%LOCALAPPDATA%\DuoHdrTray\guard.log` (rotates at 256 KB to `guard.log.1`).

## Known issues

See [KNOWN-ISSUES.txt](KNOWN-ISSUES.txt) (in Chinese): verified behaviour, what is not yet tested (GPU mode switching, Explorer restart, etc.), quirks that can't be fixed in code, and log keywords for troubleshooting. Highlights:

- In **Upper on** mode the screens may flicker twice at boot: Windows saves one HDR record for both panels, so the app has to correct both screens every boot.
- If you change HDR in Windows Settings (or Win+Alt+B) and the set of screens doesn't change, the app won't immediately undo it. Click the current mode to re-apply.
- The exe is unsigned; Smart App Control in enforced mode can block it at logon (this has happened).

`probe-battery-lower.txt` is a raw read-only snapshot of the HDR flags of all three screens on battery, kept as evidence for the battery-policy logic.

## License

MIT, see [LICENSE](LICENSE).

---

## 中文说明

给 ROG 幻16 双屏版（GX651AX）用的托盘小工具：把上下两块屏的 HDR **分开设置**，重启和屏幕变化后自动按你选的模式恢复。个人工具，按原样分享，非官方，与华硕、微软无关。

**为什么要它**：两块内置屏是同一型号面板（`SDC422C`）。下屏开着 HDR 时，ScreenXpert 调不了下屏亮度；重启后系统常把下屏 HDR 打开、把上屏变成 SDR，因为两块屏共用同一条显示记录。

**功能**
- 托盘菜单四个模式：上开（上 HDR / 下 SDR）、下开、双开、双关。点了立即生效，再点一次当前模式就是重新应用。
- 「自动应用」：启动时应用一次，12 秒后再复查一次；屏幕组合变化、插拔电源、休眠恢复、屏幕熄灭后重新点亮时也会检查（从 Modern Standby 唤醒系统不发恢复通知，而 Windows 这时常把下屏 HDR 打开）。不轮询。
- 电池下系统会把 HDR 标成「受策略限制」，这时程序不硬写，并把暂时无法生效的未选中模式置灰（已选中的模式永不置灰）。
- 同一块屏 60 秒内写入 3 次就暂停该屏的自动应用，手动点一次模式恢复。
- 只动两块内置屏，外接显示器不碰；只用系统公开的显示配置接口，不改注册表、EDID 或厂商软件。
- 单个小 exe，不装服务，不需要管理员权限；空闲时 CPU 约为 0，内存约 30 MB。

**系统要求**：Windows 11，在 build 26300 上测试过。用到的 CCD 类型 15 / 16（`GET_ADVANCED_COLOR_INFO_2` / `SET_HDR_STATE`）在较旧的版本上没有，大概是 24H2（build 26100）起才有，微软文档没写最低版本，未经官方确认。另需 .NET Framework 4.8（Windows 11 自带）。

**构建 / 安装 / 卸载**：`build.bat` 构建到 `bin\`；`install.ps1` 构建并装到 `%LOCALAPPDATA%\DuoHdrTray\`，在「启动」文件夹放快捷方式并启动；`uninstall.ps1` 停止程序、删除快捷方式和安装目录（含配置和日志）。

**配置**：`%LOCALAPPDATA%\DuoHdrTray\config.ini`，`Mode=UpperOn|LowerOn|BothOn|BothOff`，`AutoApply=1|0`；日志是同目录下的 `guard.log`。

**其他机器**：面板型号和上下屏的判断规则写死在 `HdrController.cs` 里，换机器要自己改；`guard.log` 会列出每条显示路径的 `tech=` 值，可以据此调整。

**已知问题和排错**：见 [KNOWN-ISSUES.txt](KNOWN-ISSUES.txt)。
