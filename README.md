# Action Center Wheel

适用于 Windows 10 22H2（内部版本 19045）的通知中心滚轮工具。

A mouse wheel utility for Action Center on Windows 10 22H2 (build 19045).

[下载 v1.0.1 ZIP / Download v1.0.1 ZIP](https://github.com/zsl040720/action-center-wheel/releases/download/v1.0.1/ActionCenterWheel-v1.0.1-win10.zip) · [使用说明 / User guide](使用说明.md)

解压 ZIP。便携运行：双击 `ActionCenterWheel.exe`，在管理界面点 **启动**。安装：运行 `ActionCenterWheel-Setup.msi`，从开始菜单打开 **Action Center Wheel** 管理后台，默认在下次登录时自动启动。两种方式都无需管理员权限，后台没有托盘图标。

Unzip the download. For portable use, double-click `ActionCenterWheel.exe` and select **启动** (Start). For an install, run `ActionCenterWheel-Setup.msi` and open **Action Center Wheel** from the Start menu to manage the background process. It starts automatically at the next sign-in unless you turn that setting off. Neither option requires administrator rights. The background process has no tray icon.

| 鼠标位置 / Pointer location | 向上滚 / Scroll up | 向下滚 / Scroll down |
| --- | --- | --- |
| 任务栏时钟旁的系统通知中心图标 / Action Center icon next to the taskbar clock | 打开通知中心 / Open Action Center | 关闭通知中心 / Close Action Center |
| 通知中心内的快捷操作区 / Quick actions area in Action Center | 展开快捷操作 / Expand quick actions | 折叠快捷操作 / Collapse quick actions |
| 亮度滑块的亮边框内 / Inside the highlighted border of the brightness slider | 每格调亮 5 个百分点 / Increase by 5 percentage points per notch | 每格调暗 5 个百分点 / Decrease by 5 percentage points per notch |

通知、分组控件和可滚动的通知列表保留 Windows 的滚轮行为。快捷操作折叠时，也可以在它上方确认无内容的空白处上滚展开。

Windows still handles the wheel over notifications, group controls, and scrollable notification lists. When quick actions are collapsed, scrolling up over confirmed blank space directly above them also expands them.

## 编译 / Build

在源码目录运行 `Build.cmd`，使用 Windows 自带的 .NET Framework 编译器生成 `ActionCenterWheel.exe`。

Run `Build.cmd` in the source directory to build `ActionCenterWheel.exe` with the .NET Framework compiler included with Windows.

构建 MSI 还需要 [WiX 3.14.1](https://github.com/wixtoolset/wix3/releases/tag/wix3141rtm)。将 WiX 压缩包解压后，在 PowerShell 运行下面的命令。

To build the MSI, extract the [WiX 3.14.1](https://github.com/wixtoolset/wix3/releases/tag/wix3141rtm) binaries, then run this command in PowerShell:

```powershell
.\installer\Build-Installer.ps1 -WixDirectory C:\path\to\wix -ExePath .\ActionCenterWheel.exe -OutputPath .\build\ActionCenterWheel-Setup.msi
```

[MIT License](LICENSE)
