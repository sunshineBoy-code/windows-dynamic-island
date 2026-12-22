# Pillux

基于 **C# + WPF (.NET 8)** 开发的原生 Windows 桌面顶部光影胶囊效率工具。

## 核心特性

- **原生像素级透明穿透 & 顶部自动收纳**：空闲时贴紧屏幕顶端收缩为纤薄微光细条，支持 5 套 macOS 浅/深色毛玻璃主题（冰川白、星光暖白、深空黑、深空石墨、午夜钛金属），悬停或按全局快捷键（默认 `Alt + I`）瞬间展开，支持多显示器异构 DPI 精准居中与全屏自动隐藏。
- **多 AI 编程助手实时会话监控**：原生支持 Antigravity、Claude Code、Codex CLI、Cursor、Windsurf、Trae、VS Code，实时解析当前任务标题、模型名、Token/缓存命中率、任务步骤进度条与清单、可折叠思考过程、本轮改动文件及工具调用时间线，支持分栏/全宽阅读切换与顶部呼吸微光提示。
- **媒体联动与视听增强**：支持汽水音乐 / 网易云 / Spotify / 浏览器等 SMTC 播放进度实时同步与点击跳转、按需启停的 WASAPI 真实音频频谱律动、专辑封面动态取色。
- **双栏 Master-Detail 隐私剪贴板**：支持文本、图片与文件列表历史记录及原样还原，自动过滤密码管理器隐私内容；支持 640px 低内存缩略图预览、离线 WinRT OCR 识字、一键转入文件中转站、星标置顶与原子持久化。
- **文件中转站（File Shelf）**：自动监听浏览器下载完成并入站，支持拖入暂存、拖出到微信/浏览器/桌面、异步一键打包 ZIP 及重启持久化恢复。
- **系统洞察与常用工具**：实时 CPU 折线与上传/下载网速、内存环形压力表与工作集一键清理、基于 Win32 `GetExtendedTcpTable` 的零开销 TCP 监听端口查看、进程管理（带二次确认）、常用应用启动器、5 槽位防抖自动保存便签、全屏缓存式屏幕吸管取色器、一键截图与麦克风静音。
- **安全应用内更新**：支持 GitHub Release 检查、SHA256 完整性校验、可写目录静默热替换及受限目录自动回退中文安装向导。

## 快捷键

- `Alt + I`（可自定义）：全局展开 / 收起 Pillux
- `Alt + Shift + V`（可开关）：直达剪贴板历史并聚焦搜索框
- `Alt + Shift + N`（可开关）：直达快捷便签
- `Ctrl + 1~6`：面板内快速切换 6 个功能页
- `Esc`：收起面板
- 顶部细条上滚动鼠标滚轮：快捷调节系统音量

## 本地编译与测试

需要 [.NET 8 SDK](https://dotnet.microsoft.com/zh-cn/download/dotnet/8.0)：

```powershell
dotnet run
```

运行核心服务测试：

```powershell
dotnet run --project tests\DynamicIsland.Tests\DynamicIsland.Tests.csproj
```

发布独立单文件可执行程序：

```powershell
dotnet publish DynamicIsland.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true
```
