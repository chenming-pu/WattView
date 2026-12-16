# WattView · 假睡眠

**关掉屏幕和机箱灯，让 Windows 继续跑后台任务。** 适合把电脑放在卧室，夜里还要下载、渲染或跑计算的人。点月亮进入假睡眠，按 **Ctrl + Alt + F10** 恢复。

WattView is a Windows desktop utility that keeps background jobs running with the displays off. It supports optional RGB control for specific hardware and tracks CPU and GPU power. The interface is in Simplified Chinese.

<p align="center">
  <img src="docs/night.png" width="435" alt="假睡眠控制面板，含安静运行、后台计算和只关灯三档">
  <img src="docs/monitor.png" width="303" alt="WattView 功耗监测窗口，点击左上角的月亮进入假睡眠">
</p>

*图中为启用灯控时的界面示例。截图使用测试读数。*

## 从源码运行

需要 64 位 Windows、.NET Framework 4.8 和 PowerShell。使用系统自带的 C# 编译器，无需 Visual Studio。下面的标准构建可以离线完成，不安装驱动，也不操作 RGB 设备。

```powershell
git clone https://github.com/chenming-pu/WattView.git
Set-Location WattView
.\Build.ps1 -Test
.\out\WattView\WattView.exe
```

1. **首次试用**　右键窗口，选「假睡眠设置」，点「预览 20 秒」。也可以直接运行同目录的 `假睡眠.exe`。预览结束后程序会自动恢复。
2. **进入**　点标题旁或极简小条左侧的月亮。默认几秒后请求显示器待机，系统保持运行。移动鼠标可以临时亮屏，闲置约 12 秒后会再次关屏。
3. **恢复**　按 **Ctrl + Alt + F10**，或点同一处的「恢复」。也可以再次打开 `假睡眠.exe`。退出功耗监测小窗后，仍能从系统托盘的月亮图标退出假睡眠。

**关屏不会锁定 Windows。** 离开电脑时如需保护会话，请另外按 **Win + L**。若已锁屏，先解锁再使用恢复快捷键。

## 选一档适合后台任务的模式

| 模式 | 接通电源时的行为 | 适合 |
| --- | --- | --- |
| 安静运行 | 处理器最大状态 55%，暂停 CPU 加速 | 下载、同步和轻量任务 |
| 后台计算 | 处理器最大状态 85%，暂停 CPU 加速 | 希望保留更多 CPU 性能的任务 |
| 只关灯 | 保留原电源计划和声音，仍可选择关屏 | 需要原有性能的任务 |

这些百分比是 Windows 处理器电源设置。实际功耗、噪声和计算速度取决于硬件和负载。程序保留现有温控曲线，不控制风扇转速。前两档会创建临时电源计划，退出时切回先前的计划。如果期间手动选择了其他计划，程序会保留手动选择。

静音、定时恢复和显卡功耗上限默认关闭。定时恢复不创建系统唤醒任务。显卡限功耗只针对检测到的 RTX 5080，需管理员确认，只尝试向下调整，预览会跳过。建议先用默认选项。

## 可选的机箱灯与显卡灯

灯控针对 **ASUS TUF GAMING B650E-E WIFI** 的三路 ARGB 接口和 **Gigabyte GeForce RTX 5080 Aero OC**。仅在对应硬件上使用。每路按 120 个逻辑灯位配置。退出时将风扇灯与显卡灯设为**白色常亮**，不会还原原先的动态灯效。程序不调用奥创或 Aura SDK，也不接管键盘、耳机或内存灯。

从 [OpenRGB 发布页](https://openrgb.org/releases.html) 获取 1.1 版 Windows x86 64-bit Portable ZIP，然后在仓库根目录执行以下命令。按需修改文件路径。

```powershell
.\Build.ps1 -Test -OpenRgbZip "$HOME\Downloads\OpenRGB_1.1_Windows_64_8e16de2.zip"
.\out\WattView-RGB\WattView.exe
```

构建脚本校验 ZIP、可执行文件和两份设备清单的 SHA-256。请保留输出目录中的「组件」文件夹。程序首次使用时在本机配置灯位。切换构建版本前，请先退出假睡眠和正在运行的 WattView。

- 「测试风扇灯」会先亮蓝灯约 6 秒，再熄灭约 16 秒，最后切回白光。此测试不会关屏或改变风扇转速。
- 若退出后风扇灯未亮，右键功耗监测窗口，选「重新点亮风扇灯」。灯控命令返回成功只表示软件执行完毕，实际效果需观察硬件。
- [OpenRGB](https://codeberg.org/OpenRGB/OpenRGB/src/tag/release_1.1) 是独立的外部程序，仓库不包含其二进制文件或驱动。第三方软件沿用各自的许可。

## 功耗监测

![极简模式，显示功率、温度和 CPU 频率](docs/mini.png)

点击大号功率数字进入极简模式。CPU 功率使用 Windows 的 RAPL 计数器，显卡功率使用 NVIDIA NVML。设备缺少必要读数时显示横线，暂停累计。整机功率和电费是估算值，详见[估算方法和局限](docs/power.md)。可以独立使用假睡眠，无需打开监测窗口。

## 恢复与本地数据

- `%LOCALAPPDATA%\BedroomNight` 存放选项、运行日志和恢复记录。异常退出时，辅助进程会尝试恢复。若仍有 `restore.json`，保留它并重新打开假睡眠程序以重试。
- `%LOCALAPPDATA%\WattView` 存放功耗设置和每天的汇总。程序不会上传这些记录。请勿将本机日志、设备路径或 OpenRGB 自动生成的配置直接贴进公开问题。
- [BedroomNight](BedroomNight) 是 WinForms 假睡眠程序，[WattView](WattView) 是 WPF 小窗。两者通过本地事件和恢复记录同步状态。`Build.ps1 -Test` 使用隔离的测试目录、模拟硬件和测试账本，不会关屏或切换电源计划。

## 许可证

本项目的原创代码采用 [MIT License](LICENSE)。
