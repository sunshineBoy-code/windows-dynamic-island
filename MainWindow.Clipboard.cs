using System.Collections.Specialized;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DynamicIsland.Models;
using DynamicIsland.Services;
using Clipboard = System.Windows.Clipboard;

namespace DynamicIsland;

public partial class MainWindow
{
    private bool _suppressNextClipboardEvent;

    private void LoadPersistedClipboard()
    {
        _allClipboardItems.Clear();
        _allClipboardItems.AddRange(ClipboardHistoryService.Load());
        SortAndSaveClipboard(saveToDisk: false);
    }

    private void SortAndSaveClipboard(bool saveToDisk = true)
    {
        var ordered = _allClipboardItems.OrderByDescending(x => x.IsPinned).ToList();
        _allClipboardItems.Clear();
        _allClipboardItems.AddRange(ordered);
        if (saveToDisk) ClipboardHistoryService.Save(_allClipboardItems);
        ApplyClipboardFilter();
    }

    private void ApplyClipboardFilter()
    {
        var query = ClipSearchBox?.Text?.Trim() ?? string.Empty;
        if (ClipSearchPlaceholder != null)
            ClipSearchPlaceholder.Visibility = string.IsNullOrEmpty(query) ? Visibility.Visible : Visibility.Collapsed;

        _filteredClipboardItems.Clear();
        foreach (var item in _allClipboardItems)
        {
            bool matchCat = _clipFilter switch
            {
                "star" => item.IsPinned,
                "text" => item.KindBadge == "文本",
                "image" => item.KindBadge == "图片",
                "file" => item.KindBadge == "文件",
                _ => true
            };
            if (!matchCat) continue;

            if (string.IsNullOrEmpty(query)
                || item.Content.Contains(query, StringComparison.OrdinalIgnoreCase)
                || item.KindBadge.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                _filteredClipboardItems.Add(item);
            }
        }

        FilterAllBtn.Content = $"全部 {_allClipboardItems.Count}";
        var hasItems = _filteredClipboardItems.Count > 0;
        ClipEmptyHint.Visibility = hasItems ? Visibility.Collapsed : Visibility.Visible;
        ClipScroll.Visibility = hasItems ? Visibility.Visible : Visibility.Collapsed;

        if (_selectedClipEntry == null || !_filteredClipboardItems.Contains(_selectedClipEntry))
        {
            SelectClipPreview(_filteredClipboardItems.FirstOrDefault());
        }
        else
        {
            SelectClipPreview(_selectedClipEntry);
        }
    }

    private void SelectClipPreview(ClipboardEntry? entry)
    {
        _selectedClipEntry = entry;
        if (entry == null)
        {
            ClipPreviewHeader.Text = "暂无选中条目";
            ClipPreviewImage.Visibility = Visibility.Collapsed;
            ClipPreviewTextScroll.Visibility = Visibility.Visible;
            ClipPreviewFullText.Text = "任意位置按 Ctrl+C 复制后将自动记录，点击左侧条目可在此预览全文或高清原图。";
            ClipOcrBtn.Visibility = Visibility.Collapsed;
            ClipToShelfBtn.Visibility = Visibility.Collapsed;
            ClipPreviewStarBtn.Content = "☆";
            return;
        }

        ClipPreviewHeader.Text = $"{entry.TypeIcon} {entry.KindBadge} · {entry.TimeLabel}";
        ClipPreviewStarBtn.Content = entry.IsPinned ? "★" : "☆";
        ClipPreviewStarBtn.Foreground = entry.PinForeground;

        if (entry.HasImage && !string.IsNullOrEmpty(entry.ImagePath) && File.Exists(entry.ImagePath))
        {
            // 按 640px 缩放解码用于预览，内存直降 90%+，点「复制内容」时再读取原图
            ClipPreviewImage.Source = ClipboardHistoryService.LoadPreviewImage(entry.ImagePath) ?? entry.Thumbnail;
            ClipPreviewImage.Visibility = Visibility.Visible;
            ClipPreviewTextScroll.Visibility = Visibility.Collapsed;
            ClipOcrBtn.Visibility = Visibility.Visible;
            ClipToShelfBtn.Visibility = Visibility.Visible;
        }
        else
        {
            ClipPreviewImage.Visibility = Visibility.Collapsed;
            ClipPreviewTextScroll.Visibility = Visibility.Visible;
            ClipPreviewFullText.Text = entry.HasFiles
                ? string.Join(Environment.NewLine, entry.FilePaths!)
                : entry.Content;
            ClipOcrBtn.Visibility = Visibility.Collapsed;
            ClipToShelfBtn.Visibility = Visibility.Collapsed;
        }
    }

    private void HandleClipboardChanged()
    {
        if (_suppressNextClipboardEvent)
        {
            _suppressNextClipboardEvent = false;
            return;
        }

        try
        {
            // 跳过密码管理器/系统标记为隐私排除的剪贴板内容
            if (ClipboardHistoryService.ShouldExcludeCurrentClipboard()) return;

            string? textContent = null;
            string kind = "文本";
            string? imagePath = null;
            List<string>? filePaths = null;
            System.Windows.Media.Imaging.BitmapImage? imageThumb = null;

            if (Clipboard.ContainsFileDropList())
            {
                var files = Clipboard.GetFileDropList();
                var list = new List<string>();
                foreach (var f in files)
                {
                    if (!string.IsNullOrWhiteSpace(f)) list.Add(f);
                }
                if (list.Count == 0) return;
                kind = "文件";
                filePaths = list;
                textContent = list.Count == 1
                    ? Path.GetFileName(list[0])
                    : $"{Path.GetFileName(list[0])} 等 {list.Count} 个文件";
            }
            else if (Clipboard.ContainsText())
            {
                textContent = Clipboard.GetText();
                if (string.IsNullOrWhiteSpace(textContent)) return;
            }
            else if (Clipboard.ContainsImage())
            {
                var bmpSource = Clipboard.GetImage();
                if (bmpSource == null) return;
                var saved = ClipboardHistoryService.SaveClipboardImage(bmpSource);
                if (string.IsNullOrEmpty(saved.FilePath)) return;
                kind = "图片";
                imagePath = saved.FilePath;
                imageThumb = saved.Thumbnail;
                textContent = $"图片 ({bmpSource.PixelWidth}×{bmpSource.PixelHeight})";
            }
            else return;

            var preview = textContent.Replace("\r", " ").Replace("\n", " ").Trim();
            if (preview.Length > 34) preview = preview[..34] + "…";

            bool preservePinned = false;
            if (imagePath == null)
            {
                var existing = _allClipboardItems.FirstOrDefault(x =>
                    x.ImagePath == null
                    && x.KindBadge == kind
                    && x.Content == textContent);
                if (existing != null)
                {
                    preservePinned = existing.IsPinned;
                    _allClipboardItems.Remove(existing);
                }
            }

            var newEntry = new ClipboardEntry
            {
                Content = textContent,
                Preview = preview,
                KindBadge = kind,
                TimeLabel = DateTime.Now.ToString("HH:mm"),
                IsPinned = preservePinned,
                ImagePath = imagePath,
                FilePaths = filePaths,
                Thumbnail = imageThumb
            };

            _allClipboardItems.Insert(0, newEntry);
            while (_allClipboardItems.Count > 50)
            {
                var victim = _allClipboardItems.LastOrDefault(x => !x.IsPinned);
                if (victim == null) break;
                ClipboardHistoryService.DeleteImageFile(victim.ImagePath);
                _allClipboardItems.Remove(victim);
            }

            _selectedClipEntry = newEntry;
            SortAndSaveClipboard();
            if (_settings.ShowCopyToast)
                ShowToast("✓", "已复制", string.Empty, isAccentBlue: false, durationSeconds: 1.3);
        }
        catch (Exception ex)
        {
            AppLogger.Warn("读取剪贴板更新失败", ex);
        }
    }

    private void UpdateClipFilterHighlight()
    {
        var palette = ThemeService.GetPalette(_settings.ThemePreset);
        var activeBg = ThemeService.MakeFrozen(palette.ActiveTabBg);
        var idleBg = ThemeService.MakeFrozen(palette.ControlBg);
        FilterAllBtn.Background = _clipFilter == "all" ? activeBg : idleBg;
        FilterStarBtn.Background = _clipFilter == "star" ? activeBg : idleBg;
        FilterTextBtn.Background = _clipFilter == "text" ? activeBg : idleBg;
        FilterImgBtn.Background = _clipFilter == "image" ? activeBg : idleBg;
        FilterFileBtn.Background = _clipFilter == "file" ? activeBg : idleBg;
    }

    private void ClipFilterBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string filter })
        {
            _clipFilter = filter;
            UpdateClipFilterHighlight();
            ApplyClipboardFilter();
        }
    }

    private void ClipSearchBox_TextChanged(object sender, TextChangedEventArgs e) => ApplyClipboardFilter();

    private void ClipRow_Select(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (sender is FrameworkElement { Tag: string id })
        {
            SelectClipPreview(_allClipboardItems.FirstOrDefault(x => x.Id == id));
        }
    }

    private void ClipCopyBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedClipEntry == null) return;
        try
        {
            _suppressNextClipboardEvent = true;
            if (_selectedClipEntry.HasImage && !string.IsNullOrEmpty(_selectedClipEntry.ImagePath) && File.Exists(_selectedClipEntry.ImagePath))
            {
                var fullImg = ClipboardHistoryService.LoadFullImage(_selectedClipEntry.ImagePath);
                if (fullImg != null) Clipboard.SetImage(fullImg);
                else _suppressNextClipboardEvent = false;
            }
            else if (_selectedClipEntry.HasFiles)
            {
                var existing = _selectedClipEntry.FilePaths!.Where(p => File.Exists(p) || Directory.Exists(p)).ToArray();
                if (existing.Length > 0)
                {
                    var dropList = new StringCollection();
                    dropList.AddRange(existing);
                    Clipboard.SetFileDropList(dropList);
                }
                else
                {
                    Clipboard.SetText(_selectedClipEntry.Content);
                }
            }
            else if (!string.IsNullOrEmpty(_selectedClipEntry.Content))
            {
                Clipboard.SetText(_selectedClipEntry.Content);
            }
            else
            {
                _suppressNextClipboardEvent = false;
            }

            if (!_isPinnedOpen) SetExpanded(false);
            if (_settings.ShowCopyToast) ShowToast("✓", "已复制", string.Empty, isAccentBlue: false, durationSeconds: 1.3);
        }
        catch (Exception ex)
        {
            _suppressNextClipboardEvent = false;
            AppLogger.Warn("还原剪贴板条目失败", ex);
        }
    }

    private async void ClipOcrBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedClipEntry?.ImagePath == null) return;
        await RunOcrAndCopyAsync(_selectedClipEntry.ImagePath);
    }

    private void ClipToShelfBtn_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (_selectedClipEntry?.ImagePath == null || !File.Exists(_selectedClipEntry.ImagePath)) return;
        AddPathToShelf(_selectedClipEntry.ImagePath, isFromDownload: false);
        SwitchToTab("shelf");
    }

    private void ClipPreviewStarBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedClipEntry == null) return;
        _selectedClipEntry.IsPinned = !_selectedClipEntry.IsPinned;
        SortAndSaveClipboard();
    }

    private void ClipPreviewDeleteBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedClipEntry == null) return;
        ClipboardHistoryService.DeleteImageFile(_selectedClipEntry.ImagePath);
        _allClipboardItems.Remove(_selectedClipEntry);
        _selectedClipEntry = null;
        SortAndSaveClipboard();
    }

    private void ClearClipBtn_Click(object sender, RoutedEventArgs e)
    {
        var unpinned = _allClipboardItems.Where(x => !x.IsPinned).ToList();
        foreach (var item in unpinned)
        {
            ClipboardHistoryService.DeleteImageFile(item.ImagePath);
            _allClipboardItems.Remove(item);
        }
        SortAndSaveClipboard();
    }

    private async void OcrShelfItem_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is FrameworkElement { Tag: string path }) await RunOcrAndCopyAsync(path);
    }

    private async Task RunOcrAndCopyAsync(string imagePath)
    {
        if (!_isPinnedOpen) SetExpanded(false);
        ShowToast("🔍", "正在识字", "离线 OCR...", isAccentBlue: true, durationSeconds: 3.0);
        var text = await OcrService.RecognizeImageFileAsync(imagePath);
        if (string.IsNullOrWhiteSpace(text))
        {
            ShowToast("!", "未识别到文字", string.Empty, isAccentBlue: true, durationSeconds: 1.8);
            return;
        }
        try
        {
            Clipboard.SetText(text);
            ShowToast("✓", "识字已复制", string.Empty, isAccentBlue: false, durationSeconds: 1.6);
        }
        catch (Exception ex)
        {
            AppLogger.Warn("写入 OCR 识字结果到剪贴板失败", ex);
        }
    }
}
