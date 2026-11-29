# Bluetooth Music Aggregator · 蓝牙音频接收器

让 Windows 电脑接收手机和平板的蓝牙媒体音频，通过电脑上的耳机或音箱播放。界面支持连接多台设备，分别调节音量，也可以锁定系统默认输出，减少连接另一副耳机时的输出切换。

## 下载与使用

从 [Releases](https://github.com/321462560-bot/Bluetooth-Music_Aggregator/releases) 下载 Windows x64 便携包，完整解压后运行 `BluetoothReceiver.exe`。推荐使用带蓝牙适配器的 Windows 11 x64 电脑。便携包已包含 .NET 桌面运行时。

1. 点击「配对新设备」，在 Windows 蓝牙设置里配对手机或平板。
2. 刷新设备列表，选择「连接选中设备」或「全部连接」，然后在手机上播放音乐。
3. 选择耳机或音箱，需要固定设备时勾选「锁定 Windows 输出」。

左侧的音量和静音针对单台设备，在该设备开始播放且 Windows 提供独立音频会话后可用。右侧的系统音量作用于整个播放设备。锁定的耳机断开时会停止接收，恢复后可手动重新连接。

手机后来连接耳机时，媒体声音可能转到耳机。要继续传到电脑，请在手机控制中心或播放器的「媒体输出」中选回这台电脑。 设备卡片分别显示蓝牙连接和收音状态。若耳机已断开、手机仍在播放但电脑持续无声，请选中该手机并点击「恢复此设备音频」，单独重建它的蓝牙音频连接。

关闭窗口后程序在系统托盘继续运行。再次运行 EXE 可唤回窗口。声音排查工具位于「更多 → 诊断工具」。[快速开始](发行资料/快速开始.txt) · [声音排查](发行资料/声音排查.txt)

## 从源码构建

在 Windows x64 上安装 [global.json](global.json) 指定的 .NET 10 SDK，并在仓库根目录使用 PowerShell 7 执行：

```powershell
./build.ps1 -PackageDirectory (Join-Path $PWD 'dist/BluetoothReceiver-win-x64')
```

脚本先运行行为测试，再生成自包含 EXE、帮助文件和同名 ZIP。每次打包请使用新的目标目录。

单独运行测试：

```powershell
dotnet run --project BluetoothReceiver.Tests -c Release
```

蓝牙连接使用 Windows 的 `AudioPlaybackConnection`，音量控制与输出检测使用 Core Audio 和 NAudio。输出锁定依赖 Windows 音频策略接口，实际路由和多设备播放效果受系统及蓝牙驱动影响。第三方许可见 [NAudio 许可证](NAudio-LICENSE.txt) 和 [发行许可证目录](发行资料/许可证)。
