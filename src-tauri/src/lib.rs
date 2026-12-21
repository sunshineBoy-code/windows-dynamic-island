mod win_api;

use serde::Serialize;
use std::path::Path;
use std::process::Command;
use std::sync::{Arc, Mutex};
use std::time::Duration;
use tauri::menu::{Menu, MenuItem};
use tauri::tray::TrayIconBuilder;
use tauri::{Emitter, Manager, PhysicalPosition, State};

#[derive(Debug, Clone, Copy)]
struct IslandHitbox {
    x: f64,
    y: f64,
    width: f64,
    height: f64,
}

impl Default for IslandHitbox {
    fn default() -> Self {
        Self {
            x: 180.0,
            y: 4.0,
            width: 200.0,
            height: 44.0,
        }
    }
}

struct AppState {
    hitbox: Arc<Mutex<IslandHitbox>>,
}

#[derive(Serialize)]
struct FileMeta {
    name: String,
    ext: String,
    size: u64,
}

#[tauri::command]
fn get_media_info() -> win_api::MediaInfo {
    win_api::get_media_info()
}

#[tauri::command]
fn media_control(action: String) -> Result<(), String> {
    win_api::media_control(&action)
}

#[tauri::command]
fn get_system_status() -> win_api::SystemStatus {
    win_api::get_system_status()
}

#[tauri::command]
fn set_system_volume(volume: u8) -> Result<(), String> {
    win_api::set_system_volume(volume)
}

#[tauri::command]
fn update_island_hitbox(
    state: State<'_, AppState>,
    x: f64,
    y: f64,
    width: f64,
    height: f64,
) {
    if let Ok(mut box_guard) = state.hitbox.lock() {
        *box_guard = IslandHitbox {
            x,
            y,
            width,
            height,
        };
    }
}

#[tauri::command]
fn inspect_file(path: String) -> Result<FileMeta, String> {
    let p = Path::new(&path);
    let name = p
        .file_name()
        .and_then(|n| n.to_str())
        .unwrap_or("Unknown")
        .to_string();
    let ext = p
        .extension()
        .and_then(|e| e.to_str())
        .unwrap_or("FILE")
        .to_uppercase();
    let size = std::fs::metadata(p).map(|m| m.len()).unwrap_or(0);
    Ok(FileMeta { name, ext, size })
}

#[tauri::command]
fn open_file(path: String) -> Result<(), String> {
    #[cfg(target_os = "windows")]
    {
        Command::new("cmd")
            .args(["/C", "start", "", &path])
            .spawn()
            .map_err(|e| e.to_string())?;
    }
    Ok(())
}

fn position_top_center(window: &tauri::WebviewWindow) {
    if let Ok(Some(monitor)) = window.primary_monitor() {
        let screen_size = monitor.size();
        let screen_pos = monitor.position();
        if let Ok(win_size) = window.outer_size() {
            let x = screen_pos.x + ((screen_size.width as i32 - win_size.width as i32) / 2);
            let y = screen_pos.y;
            let _ = window.set_position(PhysicalPosition::new(x, y));
        }
    }
}

pub fn run() {
    let hitbox = Arc::new(Mutex::new(IslandHitbox::default()));
    let hitbox_for_thread = Arc::clone(&hitbox);

    tauri::Builder::default()
        .manage(AppState { hitbox })
        .setup(move |app| {
            // 系统托盘菜单
            let expand_i = MenuItem::with_id(app, "expand", "展开 / 收起面板", true, None::<&str>)?;
            let toggle_i = MenuItem::with_id(app, "toggle", "显示 / 隐藏灵动岛", true, None::<&str>)?;
            let center_i = MenuItem::with_id(app, "center", "重新居中", true, None::<&str>)?;
            let quit_i = MenuItem::with_id(app, "quit", "退出", true, None::<&str>)?;
            let menu = Menu::with_items(app, &[&expand_i, &toggle_i, &center_i, &quit_i])?;

            let mut tray_builder = TrayIconBuilder::new()
                .menu(&menu)
                .tooltip("Windows 灵动岛");
            if let Some(icon) = app.default_window_icon() {
                tray_builder = tray_builder.icon(icon.clone());
            }
            let _tray = tray_builder
                .on_menu_event(|app, event| match event.id.as_ref() {
                    "expand" => {
                        if let Some(win) = app.get_webview_window("main") {
                            let _ = win.show();
                            let _ = win.set_ignore_cursor_events(false);
                            let _ = win.emit("island-toggle-expand", ());
                        }
                    }
                    "toggle" => {
                        if let Some(win) = app.get_webview_window("main") {
                            if win.is_visible().unwrap_or(true) {
                                let _ = win.hide();
                            } else {
                                let _ = win.show();
                                position_top_center(&win);
                            }
                        }
                    }
                    "center" => {
                        if let Some(win) = app.get_webview_window("main") {
                            position_top_center(&win);
                        }
                    }
                    "quit" => {
                        app.exit(0);
                    }
                    _ => {}
                })
                .build(app)?;

            if let Some(window) = app.get_webview_window("main") {
                position_top_center(&window);

                #[cfg(target_os = "windows")]
                if let Ok(hwnd) = window.hwnd() {
                    win_api::apply_island_window_styles(hwnd.0 as isize);
                }

                // 后台轻量化鼠标穿透与全屏避让线程
                let win_handle = window.clone();
                std::thread::spawn(move || {
                    let mut currently_ignoring = false;
                    let mut hidden_for_fullscreen = false;

                    loop {
                        std::thread::sleep(Duration::from_millis(40));

                        // 全屏游戏/视频自动隐藏
                        let fullscreen = win_api::is_fullscreen_busy();
                        if fullscreen && !hidden_for_fullscreen {
                            let _ = win_handle.hide();
                            hidden_for_fullscreen = true;
                            continue;
                        } else if !fullscreen && hidden_for_fullscreen {
                            let _ = win_handle.show();
                            position_top_center(&win_handle);
                            hidden_for_fullscreen = false;
                        }

                        if hidden_for_fullscreen {
                            continue;
                        }

                        // 动态鼠标穿透：仅在胶囊本体热区内响应鼠标，周围透明画布完全穿透
                        if let (Some((cx, cy)), Ok(win_pos), Ok(scale)) = (
                            win_api::get_cursor_pos(),
                            win_handle.inner_position(),
                            win_handle.scale_factor(),
                        ) {
                            let rel_x = (cx - win_pos.x) as f64 / scale;
                            let rel_y = (cy - win_pos.y) as f64 / scale;

                            let margin = 12.0;
                            let inside = hitbox_for_thread
                                .lock()
                                .map(|b| {
                                    rel_x >= (b.x - margin)
                                        && rel_x <= (b.x + b.width + margin)
                                        && rel_y >= (b.y - margin)
                                        && rel_y <= (b.y + b.height + margin)
                                })
                                .unwrap_or(true);

                            let should_ignore = !inside;
                            if should_ignore != currently_ignoring {
                                if win_handle.set_ignore_cursor_events(should_ignore).is_ok() {
                                    currently_ignoring = should_ignore;
                                }
                            }
                        }
                    }
                });
            }

            Ok(())
        })
        .invoke_handler(tauri::generate_handler![
            get_media_info,
            media_control,
            get_system_status,
            set_system_volume,
            update_island_hitbox,
            inspect_file,
            open_file,
        ])
        .run(tauri::generate_context!())
        .expect("error while running tauri application");
}
