# Windows Dynamic Island (Windows 灵动岛)

基于 **C# + WPF (.NET 8)** 开发的原生 Windows 桌面灵动岛工具。

## 为什么选择原生 WPF？

- **零延迟原生透明穿透**：基于 Windows DWM 像素级透明渲染，胶囊外区域自动穿透，胶囊内点击、悬停、滑块拖动与文件拖放 100% 瞬间响应。
- **原生 Windows 系统接入**：直接调用 WinRT SMTC 媒体控制、Core Audio 音量接口与 Win32 电源/全屏检测 API，内存占用低、启动秒开。
- **开箱即用**：提供独立单文件 `DynamicIsland.exe`，无需额外安装 .NET 运行时，双击即可运行。

## 核心功能

- **多状态流畅过渡**：休眠胶囊态、紧凑媒体播放态（带动态音律波形）、展开大卡片、音量/充电瞬态 HUD。
- **媒体联动控制**：自动识别 Spotify、网易云音乐、浏览器视频等当前播放曲目、专辑封面与进度，支持切歌与暂停。
- **系统音量与电量**：支持在岛内直接拖动调节系统音量；调节系统音量或插拔电源时自动弹出 HUD 提示。
- **文件暂存区（File Shelf）**：拖拽任意本地文件到灵动岛暂存，支持类型标签展示、点击快速打开与一键清空。
- **专注番茄钟**：内置 25 分钟番茄倒计时，收起后在胶囊边缘持续显示。
- **全屏自动避让**：全屏游戏或看视频时自动隐藏，退出全屏后自动恢复。

## 本地编译与运行

需要安装 [.NET 8 SDK](https://dotnet.microsoft.com/zh-cn/download/dotnet/8.0)：

```powershell
dotnet run
```

发布独立单文件可执行程序：

```powershell
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true
```
