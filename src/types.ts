export interface MediaInfo {
  hasSession: boolean;
  title: string;
  artist: string;
  isPlaying: boolean;
  thumbnailBase64: string | null;
  positionSecs: number;
  durationSecs: number;
}

export interface SystemStatus {
  volume: number; // 0 - 100
  isMuted: boolean;
  batteryPercent: number; // 0 - 100, -1 if no battery
  isCharging: boolean;
}

export interface ShelfFile {
  id: string;
  name: string;
  path: string;
  ext: string;
  sizeLabel: string;
}

export type ExpandedTab = "media" | "shelf" | "timer";

export interface HudNotification {
  kind: "volume" | "battery";
  label: string;
  value: number;
  isMuted?: boolean;
  isCharging?: boolean;
}
