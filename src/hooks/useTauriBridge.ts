import { useCallback, useEffect, useRef, useState } from "react";
import { invoke } from "@tauri-apps/api/core";
import { listen } from "@tauri-apps/api/event";
import type { HudNotification, MediaInfo, ShelfFile, SystemStatus } from "../types";

const isTauriRuntime = () =>
  typeof window !== "undefined" && "__TAURI_INTERNALS__" in window;

const MOCK_MEDIA: MediaInfo = {
  hasSession: true,
  title: "Midnight City",
  artist: "M83",
  isPlaying: true,
  thumbnailBase64: null,
  positionSecs: 84,
  durationSecs: 243,
};

const MOCK_SYSTEM: SystemStatus = {
  volume: 72,
  isMuted: false,
  batteryPercent: 86,
  isCharging: false,
};

function formatFileSize(bytes: number): string {
  if (bytes <= 0) return "File";
  if (bytes < 1024) return `${bytes} B`;
  if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} KB`;
  return `${(bytes / (1024 * 1024)).toFixed(1)} MB`;
}

export function useTauriBridge() {
  const [media, setMedia] = useState<MediaInfo>(
    isTauriRuntime()
      ? {
          hasSession: false,
          title: "未在播放媒体",
          artist: "打开音乐或浏览器视频即可联动",
          isPlaying: false,
          thumbnailBase64: null,
          positionSecs: 0,
          durationSecs: 0,
        }
      : MOCK_MEDIA
  );
  const [system, setSystem] = useState<SystemStatus>(MOCK_SYSTEM);
  const [shelfFiles, setShelfFiles] = useState<ShelfFile[]>(
    isTauriRuntime()
      ? []
      : [
          { id: "1", name: "Brief.pdf", path: "Brief.pdf", ext: "PDF", sizeLabel: "1.2 MB" },
          { id: "2", name: "Cover.png", path: "Cover.png", ext: "PNG", sizeLabel: "3.4 MB" },
          { id: "3", name: "Assets.zip", path: "Assets.zip", ext: "ZIP", sizeLabel: "14.8 MB" },
        ]
  );
  const [hud, setHud] = useState<HudNotification | null>(null);
  const [isDragOver, setIsDragOver] = useState(false);

  const hudTimerRef = useRef<number | null>(null);
  const prevVolRef = useRef<number | null>(null);
  const prevMutedRef = useRef<boolean | null>(null);
  const prevChargingRef = useRef<boolean | null>(null);

  const triggerHud = useCallback((next: HudNotification) => {
    setHud(next);
    if (hudTimerRef.current) window.clearTimeout(hudTimerRef.current);
    hudTimerRef.current = window.setTimeout(() => {
      setHud(null);
    }, 2200);
  }, []);

  // 轮询媒体与系统状态
  useEffect(() => {
    if (!isTauriRuntime()) {
      const id = window.setInterval(() => {
        setMedia((prev) =>
          prev.isPlaying
            ? {
                ...prev,
                positionSecs:
                  prev.positionSecs + 1 >= prev.durationSecs ? 0 : prev.positionSecs + 1,
              }
            : prev
        );
      }, 1000);
      return () => window.clearInterval(id);
    }

    let cancelled = false;

    const poll = async () => {
      try {
        const [m, s] = await Promise.all([
          invoke<MediaInfo>("get_media_info"),
          invoke<SystemStatus>("get_system_status"),
        ]);
        if (cancelled) return;

        setMedia(m);
        setSystem(s);

        if (
          prevVolRef.current !== null &&
          (prevVolRef.current !== s.volume || prevMutedRef.current !== s.isMuted)
        ) {
          triggerHud({
            kind: "volume",
            label: s.isMuted ? "已静音" : "系统音量",
            value: s.isMuted ? 0 : s.volume,
            isMuted: s.isMuted,
          });
        } else if (
          prevChargingRef.current !== null &&
          prevChargingRef.current !== s.isCharging &&
          s.batteryPercent >= 0
        ) {
          triggerHud({
            kind: "battery",
            label: s.isCharging ? "正在充电" : "使用电池",
            value: s.batteryPercent,
            isCharging: s.isCharging,
          });
        }

        prevVolRef.current = s.volume;
        prevMutedRef.current = s.isMuted;
        prevChargingRef.current = s.isCharging;
      } catch {
        // 忽略偶发 COM 读取抖动
      }
    };

    poll();
    const timer = window.setInterval(poll, 700);
    return () => {
      cancelled = true;
      window.clearInterval(timer);
    };
  }, [triggerHud]);

  // 监听 Tauri 原生文件拖放事件
  useEffect(() => {
    if (!isTauriRuntime()) return;

    const unlisteners: Array<() => void> = [];

    (async () => {
      const uEnter = await listen("tauri://drag-enter", () => setIsDragOver(true));
      const uLeave = await listen("tauri://drag-leave", () => setIsDragOver(false));
      const uDrop = await listen<{ paths: string[] }>("tauri://drag-drop", async (event) => {
        setIsDragOver(false);
        const paths = event.payload?.paths ?? [];
        if (paths.length === 0) return;

        const items: ShelfFile[] = [];
        for (const p of paths) {
          try {
            const meta = await invoke<{ name: string; ext: string; size: number }>(
              "inspect_file",
              { path: p }
            );
            items.push({
              id: `${p}-${Date.now()}-${Math.random()}`,
              name: meta.name,
              path: p,
              ext: meta.ext || "FILE",
              sizeLabel: formatFileSize(meta.size),
            });
          } catch {
            const parts = p.split(/[\\/]/);
            const name = parts[parts.length - 1] || p;
            const ext = name.includes(".") ? name.split(".").pop()!.toUpperCase() : "FILE";
            items.push({
              id: `${p}-${Date.now()}-${Math.random()}`,
              name,
              path: p,
              ext,
              sizeLabel: "File",
            });
          }
        }

        setShelfFiles((prev) => {
          const existingPaths = new Set(prev.map((f) => f.path));
          const uniqueNew = items.filter((i) => !existingPaths.has(i.path));
          return [...uniqueNew, ...prev].slice(0, 12);
        });
      });

      unlisteners.push(uEnter, uLeave, uDrop);
    })();

    return () => {
      unlisteners.forEach((fn) => fn());
    };
  }, []);

  const mediaControl = useCallback(async (action: "play_pause" | "next" | "previous") => {
    if (!isTauriRuntime()) {
      if (action === "play_pause") {
        setMedia((prev) => ({ ...prev, isPlaying: !prev.isPlaying }));
      }
      return;
    }
    try {
      await invoke("media_control", { action });
    } catch {
      // ignore
    }
  }, []);

  const setVolume = useCallback(
    async (value: number) => {
      const clamped = Math.max(0, Math.min(100, Math.round(value)));
      setSystem((prev) => ({ ...prev, volume: clamped, isMuted: clamped === 0 }));
      if (!isTauriRuntime()) {
        triggerHud({ kind: "volume", label: "系统音量", value: clamped });
        return;
      }
      try {
        await invoke("set_system_volume", { volume: clamped });
      } catch {
        // ignore
      }
    },
    [triggerHud]
  );

  const openFile = useCallback(async (path: string) => {
    if (!isTauriRuntime()) return;
    try {
      await invoke("open_file", { path });
    } catch {
      // ignore
    }
  }, []);

  const removeShelfFile = useCallback((id: string) => {
    setShelfFiles((prev) => prev.filter((f) => f.id !== id));
  }, []);

  const clearShelf = useCallback(() => {
    setShelfFiles([]);
  }, []);

  const updateHitbox = useCallback(
    (rect: { x: number; y: number; width: number; height: number }) => {
      if (!isTauriRuntime()) return;
      invoke("update_island_hitbox", rect).catch(() => {});
    },
    []
  );

  return {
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
  };
}
