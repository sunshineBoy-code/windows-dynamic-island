import React, { useEffect, useRef, useState } from "react";
import { AnimatePresence, motion } from "framer-motion";
import { listen } from "@tauri-apps/api/event";
import {
  Battery,
  BatteryCharging,
  Disc3,
  FileText,
  FolderOpen,
  Music,
  Pause,
  Play,
  RotateCcw,
  SkipBack,
  SkipForward,
  Timer,
  Trash2,
  UploadCloud,
  Volume2,
  VolumeX,
  X,
} from "lucide-react";
import { useTauriBridge } from "../hooks/useTauriBridge";
import type { ExpandedTab } from "../types";

const SPRING_TRANSITION = {
  type: "spring" as const,
  stiffness: 420,
  damping: 34,
  mass: 0.78,
};

function formatTime(secs: number): string {
  const safe = Math.max(0, Math.floor(secs));
  const m = Math.floor(safe / 60);
  const s = safe % 60;
  return `${m}:${s.toString().padStart(2, "0")}`;
}

function getExtBadgeColor(ext: string): string {
  const upper = ext.toUpperCase();
  if (upper === "PDF") return "bg-rose-500/20 text-rose-300 border-rose-500/30";
  if (["PNG", "JPG", "JPEG", "WEBP", "SVG"].includes(upper))
    return "bg-sky-500/20 text-sky-300 border-sky-500/30";
  if (["ZIP", "RAR", "7Z"].includes(upper))
    return "bg-amber-500/20 text-amber-300 border-amber-500/30";
  if (["FIG", "PSD", "AI"].includes(upper))
    return "bg-violet-500/20 text-violet-300 border-violet-500/30";
  return "bg-emerald-500/20 text-emerald-300 border-emerald-500/30";
}

export const DynamicIsland: React.FC = () => {
  const {
    media,
    system,
    shelfFiles,
    hud,
    isDragOver,
    mediaControl,
    setVolume,
    openFile,
    removeShelfFile,
    clearShelf,
    updateHitbox,
  } = useTauriBridge();

  const [isExpanded, setIsExpanded] = useState(false);
  const [activeTab, setActiveTab] = useState<ExpandedTab>("media");
  const [clock, setClock] = useState(() =>
    new Date().toLocaleTimeString("zh-CN", { hour: "2-digit", minute: "2-digit" })
  );

  // 番茄钟状态
  const [pomodoroSecs, setPomodoroSecs] = useState(25 * 60);
  const [pomodoroRunning, setPomodoroRunning] = useState(false);

  const shellRef = useRef<HTMLDivElement | null>(null);
  const hoverTimerRef = useRef<number | null>(null);
  const leaveTimerRef = useRef<number | null>(null);

  // 监听托盘菜单“展开 / 收起”快捷事件
  useEffect(() => {
    if (typeof window === "undefined" || !("__TAURI_INTERNALS__" in window)) return;
    let unlisten: (() => void) | undefined;
    listen("island-toggle-expand", () => {
      setIsExpanded((prev) => !prev);
    }).then((fn) => {
      unlisten = fn;
    });
    return () => {
      unlisten?.();
    };
  }, []);

  // 更新时钟
  useEffect(() => {
    const id = window.setInterval(() => {
      setClock(
        new Date().toLocaleTimeString("zh-CN", { hour: "2-digit", minute: "2-digit" })
      );
    }, 10000);
    return () => window.clearInterval(id);
  }, []);

  // 番茄钟计时器
  useEffect(() => {
    if (!pomodoroRunning) return;
    const id = window.setInterval(() => {
      setPomodoroSecs((prev) => {
        if (prev <= 1) {
          setPomodoroRunning(false);
          return 0;
        }
        return prev - 1;
      });
    }, 1000);
    return () => window.clearInterval(id);
  }, [pomodoroRunning]);

  // 拖拽文件经过时自动展开并切到文件暂存区
  useEffect(() => {
    if (isDragOver) {
      setIsExpanded(true);
      setActiveTab("shelf");
    }
  }, [isDragOver]);

  // 实时同步胶囊的视觉包围盒给 Rust，用于精确控制鼠标穿透热区
  useEffect(() => {
    const el = shellRef.current;
    if (!el) return;

    const syncRect = () => {
      const r = el.getBoundingClientRect();
      updateHitbox({
        x: Math.floor(r.left) - 4,
        y: Math.floor(r.top) - 4,
        width: Math.ceil(r.width) + 8,
        height: Math.ceil(r.height) + 8,
      });
    };

    syncRect();
    const ro = new ResizeObserver(syncRect);
    ro.observe(el);
    const id = window.setInterval(syncRect, 250);
    return () => {
      ro.disconnect();
      window.clearInterval(id);
    };
  }, [isExpanded, activeTab, hud, media.hasSession, pomodoroRunning, updateHitbox]);

  const handleMouseEnter = () => {
    if (leaveTimerRef.current) {
      window.clearTimeout(leaveTimerRef.current);
      leaveTimerRef.current = null;
    }
    if (!isExpanded && !hoverTimerRef.current) {
      hoverTimerRef.current = window.setTimeout(() => {
        hoverTimerRef.current = null;
        setIsExpanded(true);
      }, 220);
    }
  };

  const handleMouseLeave = () => {
    if (hoverTimerRef.current) {
      window.clearTimeout(hoverTimerRef.current);
      hoverTimerRef.current = null;
    }
    if (!isExpanded || isDragOver) return;
    leaveTimerRef.current = window.setTimeout(() => {
      setIsExpanded(false);
    }, 650);
  };

  const showHudPill = !isExpanded && hud !== null;
  const showCompactMedia = !isExpanded && !showHudPill && media.hasSession;

  const progressPercent =
    media.durationSecs > 0
      ? Math.min(100, Math.max(0, (media.positionSecs / media.durationSecs) * 100))
      : 0;

  return (
    <div className="w-full h-full flex justify-center items-start pt-2 pointer-events-none">
      <motion.div
        ref={shellRef}
        layout
        transition={SPRING_TRANSITION}
        onMouseEnter={handleMouseEnter}
        onMouseLeave={handleMouseLeave}
        onClick={() => {
          if (!isExpanded) setIsExpanded(true);
        }}
        className="island-shell pointer-events-auto text-white overflow-hidden cursor-pointer"
        style={{
          borderRadius: isExpanded ? 26 : 9999,
          width: isExpanded
            ? 468
            : showHudPill
              ? 248
              : showCompactMedia
                ? pomodoroRunning
                  ? 326
                  : 256
                : pomodoroRunning
                  ? 214
                  : 158,
        }}
      >
        <AnimatePresence mode="wait" initial={false}>
          {/* 1. 系统 HUD 瞬态提示（音量 / 充电） */}
          {showHudPill && hud && (
            <motion.div
              key="hud"
              initial={{ opacity: 0, scale: 0.92 }}
              animate={{ opacity: 1, scale: 1 }}
              exit={{ opacity: 0, scale: 0.92 }}
              transition={{ duration: 0.16 }}
              className="h-10 px-4 flex items-center gap-3"
            >
              {hud.kind === "volume" ? (
                hud.isMuted ? (
                  <VolumeX className="w-4 h-4 text-rose-400 shrink-0" />
                ) : (
                  <Volume2 className="w-4 h-4 text-sky-400 shrink-0" />
                )
              ) : hud.isCharging ? (
                <BatteryCharging className="w-4 h-4 text-emerald-400 shrink-0" />
              ) : (
                <Battery className="w-4 h-4 text-amber-300 shrink-0" />
              )}

              <div className="flex-1 h-1.5 rounded-full bg-white/15 overflow-hidden">
                <motion.div
                  className={
                    hud.kind === "volume"
                      ? "h-full rounded-full bg-gradient-to-r from-sky-400 to-violet-400"
                      : "h-full rounded-full bg-gradient-to-r from-emerald-400 to-teal-300"
                  }
                  initial={false}
                  animate={{ width: `${hud.value}%` }}
                  transition={{ type: "spring", stiffness: 360, damping: 30 }}
                />
              </div>
              <span className="text-xs font-medium tabular-nums text-white/90 w-9 text-right">
                {hud.value}%
              </span>
            </motion.div>
          )}

          {/* 2. 紧凑媒体播放胶囊 */}
          {showCompactMedia && (
            <motion.div
              key="compact-media"
              initial={{ opacity: 0 }}
              animate={{ opacity: 1 }}
              exit={{ opacity: 0 }}
              transition={{ duration: 0.15 }}
              className="h-10 px-3 flex items-center justify-between gap-2.5"
            >
              <div className="flex items-center gap-2 min-w-0">
                <div className="w-6 h-6 rounded-md overflow-hidden bg-gradient-to-br from-indigo-500 via-purple-500 to-pink-500 shrink-0 flex items-center justify-center shadow-inner">
                  {media.thumbnailBase64 ? (
                    <img
                      src={media.thumbnailBase64}
                      alt="cover"
                      className="w-full h-full object-cover"
                    />
                  ) : (
                    <Disc3
                      className={`w-3.5 h-3.5 text-white ${media.isPlaying ? "animate-spin" : ""}`}
                    />
                  )}
                </div>
                <div className="min-w-0">
                  <div className="text-[12px] font-medium leading-tight truncate text-white/95">
                    {media.title}
                  </div>
                </div>
              </div>

              <div className="flex items-center gap-2.5 shrink-0">
                {pomodoroRunning && (
                  <span className="text-[11px] font-semibold tabular-nums text-orange-400 bg-orange-500/15 px-1.5 py-0.5 rounded-full">
                    {formatTime(pomodoroSecs)}
                  </span>
                )}
                {/* 动态音律波形 */}
                <div className="flex items-end gap-[2.5px] h-3.5 px-0.5">
                  <span
                    className={`w-[2.5px] h-full rounded-full bg-sky-400 origin-bottom ${
                      media.isPlaying ? "eq-bar-1" : "scale-y-30 opacity-40"
                    }`}
                  />
                  <span
                    className={`w-[2.5px] h-full rounded-full bg-violet-400 origin-bottom ${
                      media.isPlaying ? "eq-bar-2" : "scale-y-50 opacity-40"
                    }`}
                  />
                  <span
                    className={`w-[2.5px] h-full rounded-full bg-fuchsia-400 origin-bottom ${
                      media.isPlaying ? "eq-bar-3" : "scale-y-35 opacity-40"
                    }`}
                  />
                  <span
                    className={`w-[2.5px] h-full rounded-full bg-indigo-400 origin-bottom ${
                      media.isPlaying ? "eq-bar-4" : "scale-y-25 opacity-40"
                    }`}
                  />
                </div>
              </div>
            </motion.div>
          )}

          {/* 3. 休眠胶囊态 */}
          {!isExpanded && !showHudPill && !showCompactMedia && (
            <motion.div
              key="idle"
              initial={{ opacity: 0 }}
              animate={{ opacity: 1 }}
              exit={{ opacity: 0 }}
              transition={{ duration: 0.15 }}
              className="h-9 px-3.5 flex items-center justify-between gap-2"
            >
              <div className="flex items-center gap-2">
                <span className="w-2 h-2 rounded-full bg-emerald-400 shadow-[0_0_8px_rgba(52,211,153,0.85)]" />
                <span className="text-[12px] font-medium tracking-wide text-white/85">
                  {clock}
                </span>
              </div>
              {pomodoroRunning ? (
                <span className="text-[11px] font-semibold tabular-nums text-orange-400">
                  🍅 {formatTime(pomodoroSecs)}
                </span>
              ) : (
                <span className="text-[11px] text-white/45">灵动岛</span>
              )}
            </motion.div>
          )}

          {/* 4. 展开态大卡片 */}
          {isExpanded && (
            <motion.div
              key="expanded"
              initial={{ opacity: 0, y: -6 }}
              animate={{ opacity: 1, y: 0 }}
              exit={{ opacity: 0, y: -6 }}
              transition={{ duration: 0.18 }}
              className="p-4 cursor-default"
              onClick={(e) => e.stopPropagation()}
            >
              {/* 顶部导航栏与系统状态 */}
              <div className="flex items-center justify-between mb-3.5">
                <div className="flex items-center gap-1 bg-white/[0.06] p-0.5 rounded-full border border-white/[0.06]">
                  <button
                    onClick={() => setActiveTab("media")}
                    className={`flex items-center gap-1.5 px-2.5 py-1 rounded-full text-[11px] font-medium transition-colors ${
                      activeTab === "media"
                        ? "bg-white/15 text-white"
                        : "text-white/55 hover:text-white/85"
                    }`}
                  >
                    <Music className="w-3 h-3" />
                    媒体
                  </button>
                  <button
                    onClick={() => setActiveTab("shelf")}
                    className={`flex items-center gap-1.5 px-2.5 py-1 rounded-full text-[11px] font-medium transition-colors ${
                      activeTab === "shelf"
                        ? "bg-white/15 text-white"
                        : "text-white/55 hover:text-white/85"
                    }`}
                  >
                    <FolderOpen className="w-3 h-3" />
                    暂存区
                    {shelfFiles.length > 0 && (
                      <span className="px-1 rounded-full bg-violet-500/40 text-[10px] text-violet-200">
                        {shelfFiles.length}
                      </span>
                    )}
                  </button>
                  <button
                    onClick={() => setActiveTab("timer")}
                    className={`flex items-center gap-1.5 px-2.5 py-1 rounded-full text-[11px] font-medium transition-colors ${
                      activeTab === "timer"
                        ? "bg-white/15 text-white"
                        : "text-white/55 hover:text-white/85"
                    }`}
                  >
                    <Timer className="w-3 h-3" />
                    专注
                  </button>
                </div>

                <div className="flex items-center gap-2.5 text-[11px] text-white/65">
                  {system.batteryPercent >= 0 && (
                    <div className="flex items-center gap-1">
                      {system.isCharging ? (
                        <BatteryCharging className="w-3.5 h-3.5 text-emerald-400" />
                      ) : (
                        <Battery className="w-3.5 h-3.5 text-white/75" />
                      )}
                      <span className="tabular-nums">{system.batteryPercent}%</span>
                    </div>
                  )}
                  <button
                    onClick={() => setIsExpanded(false)}
                    className="w-5 h-5 rounded-full bg-white/[0.08] hover:bg-white/15 flex items-center justify-center text-white/70 transition-colors"
                    title="收起"
                  >
                    <X className="w-3 h-3" />
                  </button>
                </div>
              </div>

              {/* Tab 1: 媒体播放器 */}
              {activeTab === "media" && (
                <div className="space-y-3">
                  <div className="flex items-center gap-3.5">
                    <div className="w-14 h-14 rounded-xl overflow-hidden bg-gradient-to-br from-indigo-600 via-violet-600 to-fuchsia-500 shrink-0 flex items-center justify-center shadow-lg border border-white/10">
                      {media.thumbnailBase64 ? (
                        <img
                          src={media.thumbnailBase64}
                          alt="album"
                          className="w-full h-full object-cover"
                        />
                      ) : (
                        <Disc3
                          className={`w-7 h-7 text-white/90 ${
                            media.isPlaying ? "animate-spin" : ""
                          }`}
                        />
                      )}
                    </div>
                    <div className="min-w-0 flex-1">
                      <div className="text-[14px] font-semibold text-white truncate">
                        {media.title}
                      </div>
                      <div className="text-[12px] text-white/55 truncate mt-0.5">
                        {media.artist || "Windows 媒体会话"}
                      </div>
                      <div className="mt-2.5">
                        <div className="h-1.5 w-full rounded-full bg-white/12 overflow-hidden">
                          <div
                            className="h-full rounded-full bg-gradient-to-r from-sky-400 via-violet-400 to-fuchsia-400 transition-all duration-500"
                            style={{ width: `${progressPercent}%` }}
                          />
                        </div>
                        <div className="flex justify-between text-[10px] text-white/40 tabular-nums mt-1">
                          <span>{formatTime(media.positionSecs)}</span>
                          <span>{formatTime(media.durationSecs)}</span>
                        </div>
                      </div>
                    </div>
                  </div>

                  {/* 播放控制 + 系统音量滑块 */}
                  <div className="flex items-center justify-between pt-1">
                    <div className="flex items-center gap-2">
                      <button
                        onClick={() => mediaControl("previous")}
                        className="w-8 h-8 rounded-full hover:bg-white/10 flex items-center justify-center text-white/80 transition-colors"
                        title="上一首"
                      >
                        <SkipBack className="w-4 h-4 fill-current" />
                      </button>
                      <button
                        onClick={() => mediaControl("play_pause")}
                        className="w-9 h-9 rounded-full bg-white text-black hover:bg-white/90 flex items-center justify-center shadow-md transition-transform active:scale-95"
                        title={media.isPlaying ? "暂停" : "播放"}
                      >
                        {media.isPlaying ? (
                          <Pause className="w-4 h-4 fill-current" />
                        ) : (
                          <Play className="w-4 h-4 fill-current ml-0.5" />
                        )}
                      </button>
                      <button
                        onClick={() => mediaControl("next")}
                        className="w-8 h-8 rounded-full hover:bg-white/10 flex items-center justify-center text-white/80 transition-colors"
                        title="下一首"
                      >
                        <SkipForward className="w-4 h-4 fill-current" />
                      </button>
                    </div>

                    <div className="flex items-center gap-2 w-36">
                      {system.isMuted || system.volume === 0 ? (
                        <VolumeX className="w-3.5 h-3.5 text-white/55 shrink-0" />
                      ) : (
                        <Volume2 className="w-3.5 h-3.5 text-white/70 shrink-0" />
                      )}
                      <input
                        type="range"
                        min={0}
                        max={100}
                        value={system.isMuted ? 0 : system.volume}
                        onChange={(e) => setVolume(Number(e.target.value))}
                        className="island-slider w-full"
                      />
                      <span className="text-[10px] tabular-nums text-white/55 w-7 text-right">
                        {system.isMuted ? 0 : system.volume}%
                      </span>
                    </div>
                  </div>
                </div>
              )}

              {/* Tab 2: 文件暂存区 (File Shelf) */}
              {activeTab === "shelf" && (
                <div className="space-y-2.5">
                  <div
                    className={`rounded-2xl border border-dashed p-3 transition-colors ${
                      isDragOver
                        ? "border-violet-400 bg-violet-500/15"
                        : "border-white/15 bg-white/[0.03]"
                    }`}
                  >
                    {shelfFiles.length === 0 ? (
                      <div className="py-5 flex flex-col items-center justify-center text-center gap-1.5">
                        <UploadCloud className="w-6 h-6 text-white/40" />
                        <div className="text-xs text-white/70">
                          将任意文件拖放到这里暂存
                        </div>
                        <div className="text-[10px] text-white/40">
                          点击卡片可快速打开文件
                        </div>
                      </div>
                    ) : (
                      <div className="grid grid-cols-3 gap-2 max-h-28 overflow-y-auto pr-0.5">
                        {shelfFiles.map((file) => (
                          <div
                            key={file.id}
                            onClick={() => openFile(file.path)}
                            className="group relative rounded-xl bg-white/[0.06] hover:bg-white/[0.12] border border-white/[0.08] p-2 cursor-pointer transition-colors"
                          >
                            <button
                              onClick={(e) => {
                                e.stopPropagation();
                                removeShelfFile(file.id);
                              }}
                              className="opacity-0 group-hover:opacity-100 absolute top-1.5 right-1.5 w-4 h-4 rounded-full bg-black/60 flex items-center justify-center text-white/70 hover:text-white transition-opacity"
                            >
                              <X className="w-2.5 h-2.5" />
                            </button>
                            <div className="flex items-center justify-between mb-1.5">
                              <span
                                className={`text-[9px] font-semibold px-1.5 py-0.5 rounded border ${getExtBadgeColor(
                                  file.ext
                                )}`}
                              >
                                {file.ext.slice(0, 4)}
                              </span>
                              <FileText className="w-3 h-3 text-white/35" />
                            </div>
                            <div
                              className="text-[11px] font-medium text-white/90 truncate"
                              title={file.name}
                            >
                              {file.name}
                            </div>
                            <div className="text-[9px] text-white/45 mt-0.5">
                              {file.sizeLabel}
                            </div>
                          </div>
                        ))}
                      </div>
                    )}
                  </div>

                  {shelfFiles.length > 0 && (
                    <div className="flex justify-between items-center text-[11px] text-white/45">
                      <span>继续拖入可追加文件</span>
                      <button
                        onClick={clearShelf}
                        className="flex items-center gap-1 px-2.5 py-1 rounded-full bg-white/[0.07] hover:bg-rose-500/25 hover:text-rose-200 text-white/70 transition-colors"
                      >
                        <Trash2 className="w-3 h-3" />
                        清空
                      </button>
                    </div>
                  )}
                </div>
              )}

              {/* Tab 3: 专注番茄钟 */}
              {activeTab === "timer" && (
                <div className="flex items-center justify-between px-2 py-3">
                  <div>
                    <div className="text-[11px] text-orange-300/85 font-medium">
                      🍅 番茄专注计时
                    </div>
                    <div className="text-3xl font-bold tracking-tight tabular-nums text-white mt-1">
                      {formatTime(pomodoroSecs)}
                    </div>
                  </div>
                  <div className="flex items-center gap-2">
                    <button
                      onClick={() => setPomodoroRunning((v) => !v)}
                      className="px-4 py-2 rounded-full bg-orange-500 hover:bg-orange-400 text-white text-xs font-semibold transition-colors shadow-lg shadow-orange-500/25"
                    >
                      {pomodoroRunning ? "暂停" : "开始专注"}
                    </button>
                    <button
                      onClick={() => {
                        setPomodoroRunning(false);
                        setPomodoroSecs(25 * 60);
                      }}
                      className="w-8 h-8 rounded-full bg-white/10 hover:bg-white/15 flex items-center justify-center text-white/80 transition-colors"
                      title="重置"
                    >
                      <RotateCcw className="w-3.5 h-3.5" />
                    </button>
                  </div>
                </div>
              )}
            </motion.div>
          )}
        </AnimatePresence>
      </motion.div>
    </div>
  );
};
