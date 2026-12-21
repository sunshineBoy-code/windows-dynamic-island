# Windows Dynamic Island (Windows 灵动岛)

基于 **Tauri v2 + React + TypeScript + Tailwind CSS + Rust** 开发的 Windows 桌面灵动岛工具。

## 核心特性

- **原生级置顶与不打扰体验**：无边框透明顶置窗体（`WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE`），不在任务栏显示、点击不抢占前台焦点，透明区域自动鼠标穿透，全屏游戏/视频自动隐藏。
- **丝滑弹簧形变动画**：支持休眠胶囊、紧凑媒体播放（含音律波形）、展开大卡片与系统 HUD 瞬态弹出。
- **Windows 媒体联动（SMTC）**：自动同步当前播放曲目、歌手、专辑封面与进度，支持上一首/播放暂停/下一首。
- **系统状态 HUD**：接入 Core Audio 音量读写与电源状态，音量调节与插拔电源时自动弹出提示条。
- **文件暂存区（File Shelf）**：拖拽任意本地文件到灵动岛暂存，支持分类徽章预览与一键打开。
- **专注番茄钟**：内置 25 分钟番茄倒计时，收起后在胶囊边缘持续显示倒计时。

## 本地开发

```powershell
pnpm install
pnpm tauri dev
```

## 打包安装程序

```powershell
pnpm tauri build
```

或推送 `v*` 标签触发 GitHub Actions 自动编译并发布 Windows 安装包（`.exe` / `.msi`）。
