using System.Windows;
using System.Windows.Controls;
using DynamicIsland.Services;
using Clipboard = System.Windows.Clipboard;

namespace DynamicIsland;

public partial class MainWindow
{
    private bool _notesDirty;

    private void LoadNotes()
    {
        _noteDrafts = NotesService.LoadDrafts();
        SelectDraft(0);
    }

    private void FlushNotesIfDirty()
    {
        _noteSaveTimer.Stop();
        if (!_notesDirty) return;
        _notesDirty = false;
        NotesService.SaveDrafts(_noteDrafts);
    }

    private void SelectDraft(int index)
    {
        _activeDraftIndex = Math.Clamp(index, 0, NotesService.DraftCount - 1);
        _loadingDraft = true;
        NoteEditorBox.Text = _noteDrafts[_activeDraftIndex] ?? string.Empty;
        _loadingDraft = false;
        NoteCharCountText.Text = $"{NoteEditorBox.Text.Length} 字";

        var palette = ThemeService.GetPalette(_settings.ThemePreset);
        var activeBg = ThemeService.MakeFrozen(palette.ActiveTabBg);
        var activeFg = ThemeService.MakeFrozen(palette.TextPrimary);
        var idleBg = ThemeService.MakeFrozen(palette.ControlBg);
        var idleFg = ThemeService.MakeFrozen(palette.TextSecondary);
        System.Windows.Controls.Button[] btns = [DraftBtn0, DraftBtn1, DraftBtn2, DraftBtn3, DraftBtn4];
        for (int i = 0; i < btns.Length; i++)
        {
            btns[i].Background = i == _activeDraftIndex ? activeBg : idleBg;
            btns[i].Foreground = i == _activeDraftIndex ? activeFg : idleFg;
        }
    }

    private void DraftBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string idxStr } && int.TryParse(idxStr, out var idx))
        {
            FlushNotesIfDirty();
            SelectDraft(idx);
        }
    }

    private void NoteEditorBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_loadingDraft) return;
        _noteDrafts[_activeDraftIndex] = NoteEditorBox.Text ?? string.Empty;
        NoteCharCountText.Text = $"{_noteDrafts[_activeDraftIndex].Length} 字";
        _notesDirty = true;
        _noteSaveTimer.Stop();
        _noteSaveTimer.Start();
    }

    private void CopyNoteBtn_Click(object sender, RoutedEventArgs e)
    {
        var text = NoteEditorBox.Text;
        if (string.IsNullOrWhiteSpace(text)) return;
        try
        {
            Clipboard.SetText(text);
            if (!_isPinnedOpen) SetExpanded(false);
            if (_settings.ShowCopyToast) ShowToast("✓", "已复制", string.Empty, isAccentBlue: false, durationSeconds: 1.3);
        }
        catch (Exception ex)
        {
            AppLogger.Warn("复制便签内容失败", ex);
        }
    }

    private void ClearNoteBtn_Click(object sender, RoutedEventArgs e) => NoteEditorBox.Text = string.Empty;
}
