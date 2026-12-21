use serde::Serialize;

#[derive(Debug, Clone, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct MediaInfo {
    pub has_session: bool,
    pub title: String,
    pub artist: String,
    pub is_playing: bool,
    pub thumbnail_base64: Option<String>,
    pub position_secs: f64,
    pub duration_secs: f64,
}

impl Default for MediaInfo {
    fn default() -> Self {
        Self {
            has_session: false,
            title: "未在播放媒体".to_string(),
            artist: "打开音乐或浏览器视频即可联动".to_string(),
            is_playing: false,
            thumbnail_base64: None,
            position_secs: 0.0,
            duration_secs: 0.0,
        }
    }
}

#[derive(Debug, Clone, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct SystemStatus {
    pub volume: u8,
    pub is_muted: bool,
    pub battery_percent: i32,
    pub is_charging: bool,
}

impl Default for SystemStatus {
    fn default() -> Self {
        Self {
            volume: 50,
            is_muted: false,
            battery_percent: -1,
            is_charging: false,
        }
    }
}

#[cfg(target_os = "windows")]
mod imp {
    use super::{MediaInfo, SystemStatus};
    use base64::{engine::general_purpose::STANDARD, Engine as _};
    use windows::Media::Control::{
        GlobalSystemMediaTransportControlsSessionManager,
        GlobalSystemMediaTransportControlsSessionPlaybackStatus,
    };
    use windows::Storage::Streams::{DataReader, IRandomAccessStreamReference};
    use windows::Win32::Foundation::{HWND, POINT};
    use windows::Win32::Media::Audio::Endpoints::IAudioEndpointVolume;
    use windows::Win32::Media::Audio::{eConsole, eRender, IMMDeviceEnumerator, MMDeviceEnumerator};
    use windows::Win32::System::Com::{
        CoCreateInstance, CoInitializeEx, CLSCTX_ALL, COINIT_MULTITHREADED,
    };
    use windows::Win32::System::Power::{GetSystemPowerStatus, SYSTEM_POWER_STATUS};
    use windows::Win32::UI::Shell::{
        SHQueryUserNotificationState, QUNS_BUSY, QUNS_RUNNING_D3D_FULL_SCREEN,
    };
    use windows::Win32::UI::WindowsAndMessaging::{
        GetCursorPos, GetWindowLongPtrW, SetWindowLongPtrW, GWL_EXSTYLE, WS_EX_NOACTIVATE,
        WS_EX_TOOLWINDOW,
    };

    fn ensure_com() {
        unsafe {
            let _ = CoInitializeEx(None, COINIT_MULTITHREADED);
        }
    }

    pub fn apply_island_window_styles(hwnd_raw: isize) {
        unsafe {
            let hwnd = HWND(hwnd_raw as *mut core::ffi::c_void);
            let ex_style = GetWindowLongPtrW(hwnd, GWL_EXSTYLE);
            let next_style =
                ex_style | (WS_EX_TOOLWINDOW.0 as isize) | (WS_EX_NOACTIVATE.0 as isize);
            SetWindowLongPtrW(hwnd, GWL_EXSTYLE, next_style);
        }
    }

    pub fn get_cursor_pos() -> Option<(i32, i32)> {
        unsafe {
            let mut pt = POINT::default();
            if GetCursorPos(&mut pt).is_ok() {
                Some((pt.x, pt.y))
            } else {
                None
            }
        }
    }

    pub fn is_fullscreen_busy() -> bool {
        unsafe {
            if let Ok(state) = SHQueryUserNotificationState() {
                return state == QUNS_RUNNING_D3D_FULL_SCREEN || state == QUNS_BUSY;
            }
            false
        }
    }

    fn read_thumbnail_base64(thumb_ref: IRandomAccessStreamReference) -> Option<String> {
        let stream = thumb_ref.OpenReadAsync().ok()?.get().ok()?;
        let size = stream.Size().ok()?;
        if size == 0 || size > 4 * 1024 * 1024 {
            return None;
        }
        let reader = DataReader::CreateDataReader(&stream).ok()?;
        let loaded = reader.LoadAsync(size as u32).ok()?.get().ok()?;
        let mut buf = vec![0u8; loaded as usize];
        reader.ReadBytes(&mut buf).ok()?;

        let mime = if buf.starts_with(&[0x89, 0x50, 0x4E, 0x47]) {
            "image/png"
        } else {
            "image/jpeg"
        };
        Some(format!("data:{};base64,{}", mime, STANDARD.encode(&buf)))
    }

    pub fn get_media_info() -> MediaInfo {
        ensure_com();
        let manager = match GlobalSystemMediaTransportControlsSessionManager::RequestAsync()
            .and_then(|op| op.get())
        {
            Ok(m) => m,
            Err(_) => return MediaInfo::default(),
        };

        let session = match manager.GetCurrentSession() {
            Ok(s) => s,
            Err(_) => return MediaInfo::default(),
        };

        let props = match session.TryGetMediaPropertiesAsync().and_then(|op| op.get()) {
            Ok(p) => p,
            Err(_) => return MediaInfo::default(),
        };

        let title = props.Title().map(|s| s.to_string()).unwrap_or_default();
        let artist = props.Artist().map(|s| s.to_string()).unwrap_or_default();
        let thumbnail_base64 = props.Thumbnail().ok().and_then(read_thumbnail_base64);

        let is_playing = session
            .GetPlaybackInfo()
            .and_then(|info| info.PlaybackStatus())
            .map(|status| status == GlobalSystemMediaTransportControlsSessionPlaybackStatus::Playing)
            .unwrap_or(false);

        let (position_secs, duration_secs) = session
            .GetTimelineProperties()
            .map(|tl| {
                let pos = tl
                    .Position()
                    .map(|t| (t.Duration as f64) / 10_000_000.0)
                    .unwrap_or(0.0);
                let end = tl
                    .EndTime()
                    .map(|t| (t.Duration as f64) / 10_000_000.0)
                    .unwrap_or(0.0);
                (pos.max(0.0), end.max(0.0))
            })
            .unwrap_or((0.0, 0.0));

        if title.is_empty() && artist.is_empty() {
            return MediaInfo::default();
        }

        MediaInfo {
            has_session: true,
            title,
            artist,
            is_playing,
            thumbnail_base64,
            position_secs,
            duration_secs,
        }
    }

    pub fn media_control(action: &str) -> Result<(), String> {
        ensure_com();
        let manager = GlobalSystemMediaTransportControlsSessionManager::RequestAsync()
            .and_then(|op| op.get())
            .map_err(|e| e.to_string())?;
        let session = manager.GetCurrentSession().map_err(|e| e.to_string())?;

        match action {
            "play_pause" => {
                let _ = session.TryTogglePlayPauseAsync().and_then(|op| op.get());
            }
            "next" => {
                let _ = session.TrySkipNextAsync().and_then(|op| op.get());
            }
            "previous" => {
                let _ = session.TrySkipPreviousAsync().and_then(|op| op.get());
            }
            _ => {}
        }
        Ok(())
    }

    fn get_audio_endpoint() -> Option<IAudioEndpointVolume> {
        ensure_com();
        unsafe {
            let enumerator: IMMDeviceEnumerator =
                CoCreateInstance(&MMDeviceEnumerator, None, CLSCTX_ALL).ok()?;
            let device = enumerator
                .GetDefaultAudioEndpoint(eRender, eConsole)
                .ok()?;
            device.Activate::<IAudioEndpointVolume>(CLSCTX_ALL, None).ok()
        }
    }

    pub fn get_system_status() -> SystemStatus {
        let mut status = SystemStatus::default();

        if let Some(endpoint) = get_audio_endpoint() {
            unsafe {
                if let Ok(scalar) = endpoint.GetMasterVolumeLevelScalar() {
                    status.volume = (scalar * 100.0).round().clamp(0.0, 100.0) as u8;
                }
                if let Ok(muted) = endpoint.GetMute() {
                    status.is_muted = muted.as_bool();
                }
            }
        }

        unsafe {
            let mut power = SYSTEM_POWER_STATUS::default();
            if GetSystemPowerStatus(&mut power).is_ok() {
                if power.BatteryLifePercent <= 100 {
                    status.battery_percent = power.BatteryLifePercent as i32;
                } else {
                    status.battery_percent = -1;
                }
                status.is_charging = power.ACLineStatus == 1;
            }
        }

        status
    }

    pub fn set_system_volume(volume: u8) -> Result<(), String> {
        let endpoint = get_audio_endpoint().ok_or_else(|| "No audio endpoint".to_string())?;
        let scalar = (volume.min(100) as f32) / 100.0;
        unsafe {
            endpoint
                .SetMasterVolumeLevelScalar(scalar, std::ptr::null())
                .map_err(|e| e.to_string())?;
            if volume > 0 {
                let _ = endpoint.SetMute(false, std::ptr::null());
            }
        }
        Ok(())
    }
}

#[cfg(not(target_os = "windows"))]
mod imp {
    use super::{MediaInfo, SystemStatus};
    pub fn apply_island_window_styles(_hwnd_raw: isize) {}
    pub fn get_cursor_pos() -> Option<(i32, i32)> {
        None
    }
    pub fn is_fullscreen_busy() -> bool {
        false
    }
    pub fn get_media_info() -> MediaInfo {
        MediaInfo::default()
    }
    pub fn media_control(_action: &str) -> Result<(), String> {
        Ok(())
    }
    pub fn get_system_status() -> SystemStatus {
        SystemStatus::default()
    }
    pub fn set_system_volume(_volume: u8) -> Result<(), String> {
        Ok(())
    }
}

pub use imp::*;
