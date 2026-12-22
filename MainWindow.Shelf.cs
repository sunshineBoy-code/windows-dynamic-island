using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using DynamicIsland.Models;
using DynamicIsland.Services;
using DataFormats = System.Windows.DataFormats;
using DataObject = System.Windows.DataObject;
using DragDropEffects = System.Windows.DragDropEffects;

namespace DynamicIsland;

public partial class MainWindow
{
    private void LoadPersistedShelf()
    {
        var items = ShelfPersistenceService.Load();
        foreach (var (filePath, isFromDownload) in items)
        {
            AddPathToShelf(filePath, isFromDownload, saveToDisk: false);
        }
        RefreshShelfVisibility();
    }

    private void OnBrowserDownloadCompleted(string filePath)
    {
        Dispatcher.BeginInvoke(() =>
        {
            AddPathToShelf(filePath, isFromDownload: true);
            var name = Path.GetFileName(filePath);
            var shortName = name.Length > 20 ? name[..20] + "…" : name;
            ShowToast("⬇", "下载完成", shortName, isAccentBlue: true, durationSeconds: 2.8);
        });
    }

    private void ImportLatestDownloadBtn_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            if (!Directory.Exists(dir)) return;
            var latest = Directory.EnumerateFiles(dir)
                .Select(p => new FileInfo(p))
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .FirstOrDefault();
            if (latest != null) AddPathToShelf(latest.FullName, isFromDownload: true);
        }
        catch (Exception ex)
        {
            AppLogger.Warn("导入最近下载文件失败", ex);
        }
    }

    private void RevealShelfItem_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is FrameworkElement { Tag: string path } && (File.Exists(path) || Directory.Exists(path)))
        {
            _ = Task.Run(() =>
            {
                try { Process.Start("explorer.exe", $"/select,\"{path}\""); }
                catch { }
            });
        }
    }

    private void Window_DragEnter(object sender, System.Windows.DragEventArgs e)
    {
        if (_isDraggingOutFile) return;
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        _leaveCollapseTimer.Stop();
        SwitchToTab("shelf");
        SetExpanded(true);
    }

    private void Window_DragLeave(object sender, System.Windows.DragEventArgs e) { }

    private void Window_Drop(object sender, System.Windows.DragEventArgs e)
    {
        if (_isDraggingOutFile) return;
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] paths) return;
        foreach (var path in paths) AddPathToShelf(path, isFromDownload: false);
    }

    private void AddPathToShelf(string path, bool isFromDownload, bool saveToDisk = true)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        if (_shelfItems.Any(i => string.Equals(i.FilePath, path, StringComparison.OrdinalIgnoreCase))) return;

        var name = Path.GetFileName(path);
        var ext = Path.GetExtension(path).TrimStart('.').ToUpperInvariant();
        if (string.IsNullOrEmpty(ext)) ext = Directory.Exists(path) ? "DIR" : "FILE";

        var sizeText = File.Exists(path) ? FormatSize(new FileInfo(path).Length) : "文件夹";
        _shelfItems.Insert(0, new ShelfItem
        {
            FilePath = path,
            FileName = name,
            Extension = ext.Length > 4 ? ext[..4] : ext,
            SizeText = sizeText,
            IsFromDownload = isFromDownload,
            FileIcon = QuickLaunchService.ExtractIcon(path)
        });
        RefreshShelfVisibility();
        if (saveToDisk) ShelfPersistenceService.Save(_shelfItems);
    }

    private async void PackZipBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_shelfItems.Count == 0) return;
        var paths = _shelfItems.Select(x => x.FilePath).ToList();
        var zipPath = await Task.Run(() => DownloadsWatcherService.PackFilesToZip(paths));
        if (!string.IsNullOrEmpty(zipPath))
        {
            AddPathToShelf(zipPath, isFromDownload: false);
            ShowToast("📦", "已打包 ZIP", Path.GetFileName(zipPath), isAccentBlue: false, durationSeconds: 2.2);
        }
        else
        {
            ShowToast("!", "打包失败", "请确认文件存在", isAccentBlue: true, durationSeconds: 2.0);
        }
    }

    private void ShelfCard_MouseDown(object sender, MouseButtonEventArgs e) => _dragStartPoint = e.GetPosition(null);

    private void ShelfCard_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _isDraggingOutFile) return;
        var diff = _dragStartPoint - e.GetPosition(null);
        if (Math.Abs(diff.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(diff.Y) < SystemParameters.MinimumVerticalDragDistance) return;

        if (sender is FrameworkElement { Tag: string path } && (File.Exists(path) || Directory.Exists(path)))
        {
            try
            {
                _isDraggingOutFile = true;
                DragDrop.DoDragDrop((DependencyObject)sender, new DataObject(DataFormats.FileDrop, new[] { path }), DragDropEffects.Copy);
            }
            catch { }
            finally { _isDraggingOutFile = false; }
        }
    }

    private void ShelfCard_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (_isDraggingOutFile) return;
        if (sender is FrameworkElement { Tag: string path } && !string.IsNullOrWhiteSpace(path))
        {
            _ = Task.Run(() =>
            {
                try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
                catch { }
            });
        }
    }

    private void RemoveShelfItem_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is FrameworkElement { Tag: string id })
        {
            var found = _shelfItems.FirstOrDefault(x => x.Id == id);
            if (found != null)
            {
                _shelfItems.Remove(found);
                ShelfPersistenceService.Save(_shelfItems);
            }
            RefreshShelfVisibility();
        }
    }

    private void ClearShelfBtn_Click(object sender, RoutedEventArgs e)
    {
        _shelfItems.Clear();
        ShelfPersistenceService.Save(_shelfItems);
        RefreshShelfVisibility();
    }

    private void RefreshShelfVisibility()
    {
        var hasItems = _shelfItems.Count > 0;
        ShelfEmptyHint.Visibility = hasItems ? Visibility.Collapsed : Visibility.Visible;
        ShelfScroll.Visibility = hasItems ? Visibility.Visible : Visibility.Collapsed;
        ShelfHeaderText.Text = $"📥 文件中转站 · {_shelfItems.Count}";
        NavShelfBadge.Visibility = hasItems ? Visibility.Visible : Visibility.Collapsed;
        NavShelfBadgeText.Text = _shelfItems.Count.ToString();
    }
}
