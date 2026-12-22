using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Button = System.Windows.Controls.Button;
using PromptPocket.Core.Models;
using PromptPocket.Core.Services;
using PromptPocket.Services;
using PromptPocket.Storage.Repositories;
using PromptPocket.Storage.Transfer;
using Application = System.Windows.Application;
using MessageBox = System.Windows.MessageBox;

namespace PromptPocket;

public partial class MainWindow : Window
{
    private static readonly TimeSpan DeletedPromptRetention = TimeSpan.FromDays(30);
    private static readonly TimeSpan ReminderCooldown = TimeSpan.FromSeconds(30);
    private readonly ObservableCollection<PromptEntry> _prompts = [];
    private readonly DispatcherTimer _cleanupTimer = new() { Interval = TimeSpan.FromHours(24) };
    private readonly PromptCandidateClassifier _candidateClassifier = new();
    private readonly PromptTransferService _transferService = new();
    private QuickPromptWindow? _quickPromptWindow;
    private CandidateReminderWindow? _reminderWindow;
    private SaveCandidateWindow? _saveCandidateWindow;
    private RecognitionSettingsWindow? _settingsWindow;
    private List<PromptEntry> _allPrompts = [];
    private PromptLibraryService? _library;
    private SqlitePromptRepository? _repository;
    private PromptEntry? _currentPrompt;
    private PromptFilter _activeFilter = PromptFilter.All;
    private bool _isEditing;
    private bool _isSaving;
    private bool _isLoading;
    private bool _isInitialized;
    private string _lastSuggestedTitle = string.Empty;
    private string _lastSuggestedTags = string.Empty;
    private bool _isUpdatingSuggestions;
    private bool _titleManuallyEdited;
    private bool _tagsManuallyEdited;
    private int _candidateGeneration;
    private DateTimeOffset _lastReminderUtc = DateTimeOffset.MinValue;

    internal bool HasUnsavedChanges => _isEditing || _saveCandidateWindow is { IsVisible: true } ||
                                        _settingsWindow?.HasUnsavedChanges == true;
    internal bool IsSavingOrTransferring => _isSaving || _saveCandidateWindow?.IsSaving == true ||
                                            _settingsWindow?.IsTransferringData == true;

    public MainWindow()
    {
        InitializeComponent();
        PromptList.ItemsSource = _prompts;
        UpdateButtons();
        UpdateFilterButtons();
        UpdateWindowStateGlyph();
        _cleanupTimer.Tick += CleanupTimer_Tick;
        Closing += MainWindow_Closing;
        Closed += (_, _) =>
        {
            _cleanupTimer.Stop();
        };
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        if (_isInitialized)
        {
            return;
        }

        _isInitialized = true;
        try
        {
            var repository = new SqlitePromptRepository();
            _repository = repository;
            _library = new PromptLibraryService(repository);
            await _library.InitializeAsync();

            await _library.DeleteExpiredAsync(DeletedPromptRetention);
            await LoadPromptsAsync();
            var app = (App)Application.Current;
            StatusText.Text = app.HotkeyRegistered
                ? $"快捷键 {app.HotkeyLabel}（{app.HotkeyRegistrationMethod}）"
                : $"快捷键不可用（错误 {app.HotkeyErrorCode}），请使用托盘";
            if (app.RecognitionSettingsError is not null)
            {
                StatusText.Text = "识别设置读取失败，已使用均衡模式。";
            }
            UpdateClipboardMonitoringUi();
            ApplyAppearance();
            _cleanupTimer.Start();
        }
        catch (Exception exception)
        {
            ((App)Application.Current).Diagnostics.Record("初始化提示词库", exception);
            StatusText.Text = "数据库初始化失败。";
            MessageBox.Show(this, exception.Message, "无法打开提示词库", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    public void UpdateClipboardMonitoringUi()
    {
        if (!Dispatcher.CheckAccess())
        {
            _ = Dispatcher.BeginInvoke(new Action(UpdateClipboardMonitoringUi));
            return;
        }

        var app = (App)Application.Current;
        var monitor = app.ClipboardMonitor;
        ClipboardMonitorButton.IsEnabled = monitor is not null;
        ClipboardMonitorButton.Content = monitor is null
            ? "监听不可用"
            : $"监听：{(monitor.IsEnabled ? "开" : "关")} · {monitor.AcceptedCount}";
        ClipboardMonitorButton.ToolTip = monitor is null
            ? app.ClipboardMonitorError ?? "剪贴板监听不可用"
            : $"本次发现 {monitor.AcceptedCount} 段不同文本；过滤重复 {monitor.DuplicateCount} 次、PP 自己写入 {monitor.OwnWriteCount} 次。内容只在内存中经过，不自动保存。";
    }

    private void ClipboardMonitorButton_Click(object sender, RoutedEventArgs e)
    {
        var app = (App)Application.Current;
        app.ToggleClipboardMonitoring();
        StatusText.Text = app.ClipboardMonitor?.IsEnabled == true
            ? "剪贴板监听已开启；目前只统计文本，不自动保存。"
            : "剪贴板监听已暂停。";
    }

    private async Task LoadPromptsAsync(Guid? selectId = null)
    {
        if (_library is null)
        {
            return;
        }

        _isLoading = true;
        try
        {
            _allPrompts = (await _library.GetAllAsync(includeDeleted: true)).ToList();
            ApplyFilter(selectId);
        }
        finally
        {
            _isLoading = false;
            UpdateButtons();
        }
    }

    private void ApplyFilter(Guid? selectId = null)
    {
        if (_library is null)
        {
            return;
        }

        var filtered = _library.Filter(_allPrompts, SearchBox.Text, _activeFilter);
        var previousId = selectId ?? _currentPrompt?.Id;
        _isLoading = true;
        _prompts.Clear();
        foreach (var prompt in filtered)
        {
            _prompts.Add(prompt);
        }

        var selected = previousId is null
            ? _prompts.FirstOrDefault()
            : _prompts.FirstOrDefault(prompt => prompt.Id == previousId.Value) ?? _prompts.FirstOrDefault();
        PromptList.SelectedItem = selected;
        _currentPrompt = selected;
        ShowPrompt(selected);
        _isLoading = false;

        var viewTotal = _library.Filter(_allPrompts, string.Empty, _activeFilter).Count;
        CountText.Text = SearchBox.Text.Length == 0
            ? $"{filtered.Count} 条"
            : $"{filtered.Count}/{viewTotal} 条";
        SearchPlaceholder.Visibility = string.IsNullOrEmpty(SearchBox.Text) ? Visibility.Visible : Visibility.Collapsed;
        UpdateButtons();
        UpdateFavoriteButton();

        if (selected is null)
        {
            StatusText.Text = _activeFilter == PromptFilter.RecycleBin
                ? SearchBox.Text.Length == 0
                    ? $"回收站为空 · 删除的提示词保留 {DeletedPromptRetention.Days} 天"
                    : "回收站中没有匹配的提示词。"
                : filtered.Count == 0 && SearchBox.Text.Length == 0
                    ? "还没有提示词，点击“新建”开始保存。"
                    : "没有找到匹配的提示词。";
        }
        else if (selected.IsDeleted)
        {
            var deletedOn = selected.DeletedUtc?.ToLocalTime().ToString("yyyy-MM-dd") ?? "日期未知";
            StatusText.Text = $"移入回收站于 {deletedOn} · 保留 {DeletedPromptRetention.Days} 天";
        }

        if (IsLoaded && ((App)Application.Current).Settings.ManagerFontSize != 13)
        {
            _ = Dispatcher.BeginInvoke(new Action(() => UiAppearanceService.ApplyFontSize(
                PromptList, ((App)Application.Current).Settings.ManagerFontSize)), DispatcherPriority.Loaded);
        }
    }

    private void ShowPrompt(PromptEntry? prompt)
    {
        TitleBox.Text = prompt?.Title ?? string.Empty;
        TagsBox.Text = prompt?.Tags ?? string.Empty;
        BodyBox.Text = prompt?.Body ?? string.Empty;
        UsageCountText.Text = prompt is null ? string.Empty : $"已使用 {prompt.UseCount:N0} 次";
        UsageCountText.Visibility = prompt is null ? Visibility.Collapsed : Visibility.Visible;
        UpdateFavoriteButton();
    }

    private void BodyBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_isEditing || _currentPrompt is not null || TitleBox is null || TagsBox is null)
        {
            return;
        }

        var title = PromptMetadataSuggester.SuggestTitle(BodyBox.Text);
        var tags = PromptMetadataSuggester.SuggestTags(BodyBox.Text);
        _isUpdatingSuggestions = true;
        if (!_titleManuallyEdited && (string.IsNullOrWhiteSpace(TitleBox.Text) || TitleBox.Text == _lastSuggestedTitle))
        {
            TitleBox.Text = title;
        }
        if (!_tagsManuallyEdited && (string.IsNullOrWhiteSpace(TagsBox.Text) || TagsBox.Text == _lastSuggestedTags))
        {
            TagsBox.Text = tags;
        }
        _isUpdatingSuggestions = false;
        _lastSuggestedTitle = title;
        _lastSuggestedTags = tags;
    }

    private void TitleBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isEditing && _currentPrompt is null && !_isUpdatingSuggestions)
        {
            _titleManuallyEdited = true;
        }
    }

    private void TagsBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isEditing && _currentPrompt is null && !_isUpdatingSuggestions)
        {
            _tagsManuallyEdited = true;
        }
    }

    private void PromptList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isLoading || _isEditing)
        {
            return;
        }

        _currentPrompt = PromptList.SelectedItem as PromptEntry;
        ShowPrompt(_currentPrompt);
        UpdateButtons();
    }

    private void Window_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (_isEditing || System.Windows.Input.Keyboard.Modifiers != System.Windows.Input.ModifierKeys.None ||
            e.Key is not (System.Windows.Input.Key.Up or System.Windows.Input.Key.Down) || _prompts.Count == 0)
        {
            return;
        }

        var current = PromptList.SelectedIndex;
        var next = current < 0
            ? e.Key == System.Windows.Input.Key.Down ? 0 : _prompts.Count - 1
            : Math.Clamp(current + (e.Key == System.Windows.Input.Key.Down ? 1 : -1), 0, _prompts.Count - 1);
        PromptList.SelectedIndex = next;
        PromptList.ScrollIntoView(PromptList.SelectedItem);
        e.Handled = true;
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (IsLoaded)
        {
            ApplyFilter();
        }
    }

    private void AllFilterButton_Click(object sender, RoutedEventArgs e) => SetFilter(PromptFilter.All);

    private void FavoritesFilterButton_Click(object sender, RoutedEventArgs e) => SetFilter(PromptFilter.Favorites);

    private void RecentFilterButton_Click(object sender, RoutedEventArgs e) => SetFilter(PromptFilter.Recent);

    private void RecycleBinFilterButton_Click(object sender, RoutedEventArgs e) => SetFilter(PromptFilter.RecycleBin);

    private void SetFilter(PromptFilter filter)
    {
        _activeFilter = filter;
        UpdateFilterButtons();
        ApplyFilter();
    }

    private void UpdateFilterButtons()
    {
        SetChipState(AllFilterButton, _activeFilter == PromptFilter.All);
        SetChipState(FavoritesFilterButton, _activeFilter == PromptFilter.Favorites);
        SetChipState(RecentFilterButton, _activeFilter == PromptFilter.Recent);
        SetChipState(RecycleBinFilterButton, _activeFilter == PromptFilter.RecycleBin);
    }

    private static void SetChipState(Button button, bool active)
    {
        button.Tag = active ? "ActiveChip" : null;
        button.Background = active
            ? (System.Windows.Media.Brush)Application.Current.Resources["Brush596579"]
            : System.Windows.Media.Brushes.Transparent;
        button.Foreground = (System.Windows.Media.Brush)Application.Current.Resources[
            active ? "OnAccentBrush" : "Brush4B5563"];
    }

    public void ApplyAppearance()
    {
        UpdateFilterButtons();
        UpdateFavoriteButton();
        _ = Dispatcher.BeginInvoke(new Action(() =>
        {
            UiAppearanceService.ApplyFontSize(this, ((App)Application.Current).Settings.ManagerFontSize);
            _quickPromptWindow?.ApplyAppearance();
        }), DispatcherPriority.Loaded);
    }

    private void NewButton_Click(object sender, RoutedEventArgs e)
    {
        if (_activeFilter == PromptFilter.RecycleBin)
        {
            _activeFilter = PromptFilter.All;
            UpdateFilterButtons();
        }

        _currentPrompt = null;
        _isLoading = true;
        PromptList.SelectedItem = null;
        _isLoading = false;
        ShowPrompt(null);
        _lastSuggestedTitle = string.Empty;
        _lastSuggestedTags = string.Empty;
        _titleManuallyEdited = false;
        _tagsManuallyEdited = false;
        StatusText.Text = "填写正文即可；标题和标签会给出可编辑建议。";
        SetEditing(true);
        BodyBox.Focus();
    }

    private void EditButton_Click(object sender, RoutedEventArgs e)
    {
        if (_currentPrompt is null)
        {
            return;
        }

        StatusText.Text = "编辑完成后点击保存。";
        SetEditing(true);
        TitleBox.Focus();
        TitleBox.CaretIndex = TitleBox.Text.Length;
    }

    private async void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        if (_library is null || _isSaving)
        {
            return;
        }

        var prompt = _currentPrompt is null
            ? new PromptEntry()
            : new PromptEntry
            {
                Id = _currentPrompt.Id,
                CreatedUtc = _currentPrompt.CreatedUtc,
                IsDeleted = false,
                IsFavorite = _currentPrompt.IsFavorite,
                LastUsedUtc = _currentPrompt.LastUsedUtc,
                UseCount = _currentPrompt.UseCount
            };
        prompt.Title = _currentPrompt is null && !_titleManuallyEdited && string.IsNullOrWhiteSpace(TitleBox.Text)
            ? PromptMetadataSuggester.SuggestTitle(BodyBox.Text)
            : TitleBox.Text;
        prompt.Tags = _currentPrompt is null && !_tagsManuallyEdited && string.IsNullOrWhiteSpace(TagsBox.Text)
            ? PromptMetadataSuggester.SuggestTags(BodyBox.Text)
            : TagsBox.Text;
        prompt.Body = BodyBox.Text;

        _isSaving = true;
        try
        {
            await _library.SaveAsync(prompt);
            SetEditing(false);
            await LoadPromptsAsync(prompt.Id);
            StatusText.Text = "已保存到本机。";
        }
        catch (ArgumentException exception)
        {
            MessageBox.Show(this, exception.Message, "请检查内容", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception exception)
        {
            ((App)Application.Current).Diagnostics.Record("保存提示词", exception);
            MessageBox.Show(this, exception.Message, "保存失败", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _isSaving = false;
        }
    }

    private async void FavoriteButton_Click(object sender, RoutedEventArgs e)
    {
        if (_library is null || _currentPrompt is null || _currentPrompt.IsDeleted)
        {
            return;
        }

        await ToggleFavoriteAsync(_currentPrompt.Id);
    }

    private async void FavoriteItemButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: Guid id })
        {
            await ToggleFavoriteAsync(id);
        }
    }

    private async Task ToggleFavoriteAsync(Guid id)
    {
        if (_library is null)
        {
            return;
        }

        var prompt = _allPrompts.FirstOrDefault(item => item.Id == id);
        if (prompt is null || prompt.IsDeleted)
        {
            return;
        }

        try
        {
            await _library.SetFavoriteAsync(id, !prompt.IsFavorite);
            await LoadPromptsAsync(id);
            StatusText.Text = prompt.IsFavorite ? "已从收藏中移除。" : "已加入收藏。";
        }
        catch (Exception exception)
        {
            MessageBox.Show(this, exception.Message, "更新收藏失败", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void UpdateFavoriteButton()
    {
        FavoriteButton.Content = _currentPrompt?.IsFavorite == true ? "★ 已收藏" : "☆ 收藏";
        FavoriteButton.Foreground = _currentPrompt?.IsFavorite == true
            ? new System.Windows.Media.SolidColorBrush((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#C58A12"))
            : (System.Windows.Media.Brush)Application.Current.Resources["Brush4B5563"];
    }

    private async void CopyButton_Click(object sender, RoutedEventArgs e)
    {
        if (_library is null || _currentPrompt is not { IsDeleted: false } prompt)
        {
            return;
        }

        try
        {
            ((App)Application.Current).WriteOwnClipboardText(prompt.Body);
            await _library.MarkUsedAsync(prompt.Id);
            await LoadPromptsAsync(prompt.Id);
            StatusText.Text = "已复制正文。";
        }
        catch (Exception exception)
        {
            ((App)Application.Current).Diagnostics.Record("复制提示词正文", exception);
            MessageBox.Show(this, exception.Message, "复制失败", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void DeleteButton_Click(object sender, RoutedEventArgs e)
    {
        if (_library is null || _currentPrompt is null)
        {
            return;
        }

        var permanently = _currentPrompt.IsDeleted;
        var message = permanently
            ? $"要彻底删除“{_currentPrompt.Title}”吗？此操作不能恢复。"
            : $"要将“{_currentPrompt.Title}”移入回收站吗？可在回收站恢复。";
        var confirm = new DeleteConfirmWindow(
            permanently ? "彻底删除提示词" : "移入回收站",
            message,
            permanently) { Owner = this };
        if (confirm.ShowDialog() != true)
        {
            return;
        }

        try
        {
            var promptId = _currentPrompt.Id;
            var deletedBody = _currentPrompt.Body;
            if (permanently)
            {
                await _library.DeletePermanentlyAsync(promptId);
            }
            else
            {
                await _library.SetDeletedAsync(promptId, isDeleted: true);
            }

            ((App)Application.Current).ClipboardMonitor?.ForgetText(deletedBody);
            _lastReminderUtc = DateTimeOffset.MinValue;
            await LoadPromptsAsync();
            StatusText.Text = permanently ? "已彻底删除。" : "已移入回收站，可在回收站恢复。";
        }
        catch (Exception exception)
        {
            MessageBox.Show(this, exception.Message, "删除失败", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void RestoreButton_Click(object sender, RoutedEventArgs e)
    {
        if (_library is null || _currentPrompt is not { IsDeleted: true })
        {
            return;
        }

        try
        {
            var restored = _currentPrompt;
            await _library.SetDeletedAsync(restored.Id, isDeleted: false);
            _activeFilter = PromptFilter.All;
            UpdateFilterButtons();
            await LoadPromptsAsync(restored.Id);
            StatusText.Text = "已恢复到全部提示词。";
        }
        catch (Exception exception)
        {
            MessageBox.Show(this, exception.Message, "恢复失败", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void SetEditing(bool isEditing)
    {
        _isEditing = isEditing;
        TitleBox.IsReadOnly = !isEditing;
        TagsBox.IsReadOnly = !isEditing;
        BodyBox.IsReadOnly = !isEditing;
        BodyLabel.Text = isEditing ? "正文" : "正文预览";
        PromptList.IsEnabled = !isEditing;
        SearchBox.IsEnabled = !isEditing;
        AllFilterButton.IsEnabled = !isEditing;
        FavoritesFilterButton.IsEnabled = !isEditing;
        RecentFilterButton.IsEnabled = !isEditing;
        RecycleBinFilterButton.IsEnabled = !isEditing;
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        var isDeleted = _currentPrompt?.IsDeleted == true;
        NewButton.IsEnabled = !_isEditing;
        EditButton.IsEnabled = !_isEditing && _currentPrompt is not null && !isDeleted;
        SaveButton.IsEnabled = _isEditing;
        DeleteButton.IsEnabled = !_isEditing && _currentPrompt is not null;
        DeleteButton.Content = isDeleted ? "彻底删除" : "移入回收站";
        RestoreButton.IsEnabled = !_isEditing && isDeleted;
        RestoreButton.Visibility = _activeFilter == PromptFilter.RecycleBin ? Visibility.Visible : Visibility.Collapsed;
        CopyButton.IsEnabled = !_isEditing && _currentPrompt is not null && !isDeleted;
        FavoriteButton.IsEnabled = !_isEditing && _currentPrompt is not null && !isDeleted;
        FavoriteButton.Visibility = _currentPrompt is not null && !isDeleted ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void CleanupTimer_Tick(object? sender, EventArgs e)
    {
        if (_library is null)
        {
            return;
        }

        try
        {
            var removedCount = await _library.DeleteExpiredAsync(DeletedPromptRetention);
            if (removedCount > 0 && _activeFilter == PromptFilter.RecycleBin)
            {
                await LoadPromptsAsync();
                StatusText.Text = $"已自动清理 {removedCount} 条超过 {DeletedPromptRetention.Days} 天的提示词。";
            }
        }
        catch (Exception exception)
        {
            StatusText.Text = $"自动清理回收站失败：{exception.Message}";
        }
    }

    public void ConsiderClipboardText(string text)
    {
        if (!Dispatcher.CheckAccess())
        {
            _ = Dispatcher.BeginInvoke(new Action(() => ConsiderClipboardText(text)));
            return;
        }

        var app = (App)Application.Current;
        var processName = ForegroundProcessService.GetProcessName();
        if (string.Equals(processName, "PromptPocket", StringComparison.OrdinalIgnoreCase) ||
            app.Settings.IgnoresProcess(processName))
        {
            app.SetClipboardDecision($"当前应用 {processName ?? "未知"} 已被忽略。");
            app.ClipboardMonitor?.ForgetText(text);
            return;
        }

        var generation = ++_candidateGeneration;
        var screenPoint = System.Windows.Forms.Cursor.Position;
        _ = ProcessClipboardCandidateAsync(text, generation, screenPoint);
    }

    private async Task ProcessClipboardCandidateAsync(
        string text, int generation, System.Drawing.Point screenPoint)
    {
        var app = (App)Application.Current;
        if (_library is null)
        {
            DeferCandidate(text, "提示词库尚未就绪，无法显示提醒。");
            return;
        }
        var blockReason = ReminderBlockReason();
        if (blockReason is not null)
        {
            DeferCandidate(text, blockReason);
            return;
        }

        try
        {
            var preliminary = _candidateClassifier.Evaluate(text, options: app.RecognitionOptions);
            if (!preliminary.IsCandidate)
            {
                app.SetClipboardDecision($"规则得分 {preliminary.Score}，未满足当前模式或门槛：{string.Join("；", preliminary.Reasons)}");
                return;
            }

            var existing = await _library.GetAllAsync();
            if (generation != _candidateGeneration ||
                app.ClipboardMonitor?.IsEnabled != true)
            {
                DeferCandidate(text, "复制内容已更新或监听已暂停，本次未提醒。");
                return;
            }
            blockReason = ReminderBlockReason();
            if (blockReason is not null)
            {
                DeferCandidate(text, blockReason);
                return;
            }

            var result = _candidateClassifier.Evaluate(text,
                existing.Select(prompt => prompt.Body), app.RecognitionOptions);
            if (!result.IsCandidate)
            {
                app.SetClipboardDecision(result.IsDuplicate
                    ? "正文已在有效提示词库中，本次未提醒。"
                    : $"规则得分 {result.Score}，未满足当前模式或门槛。");
                return;
            }

            var reminder = new CandidateReminderWindow(() => OpenCandidateEditor(text), screenPoint);
            _reminderWindow = reminder;
            reminder.Closed += (_, _) =>
            {
                if (ReferenceEquals(_reminderWindow, reminder))
                {
                    _reminderWindow = null;
                }
            };
            reminder.Show();
            _lastReminderUtc = DateTimeOffset.UtcNow;
            app.SetClipboardDecision($"规则得分 {result.Score}，已在右下角显示提醒。");
            try
            {
                if (app.Settings.ReminderSound)
                {
                    System.Media.SystemSounds.Asterisk.Play();
                }
            }
            catch
            {
                // Silent system sound settings should not affect the reminder.
            }
        }
        catch (Exception exception)
        {
            app.Diagnostics.Record("识别剪贴板提示词", exception);
            app.SetClipboardDecision($"识别失败：{exception.Message}");
            StatusText.Text = $"提示词识别失败：{exception.Message}";
        }
    }

    private static void DeferCandidate(string text, string reason)
    {
        var app = (App)Application.Current;
        app.ClipboardMonitor?.ForgetText(text);
        app.SetClipboardDecision(reason + " 重新复制可再次检查。");
    }

    private string? ReminderBlockReason()
    {
        if (_settingsWindow is { IsVisible: true }) return "设置窗口打开时暂停弹出提醒；保存或关闭后重新复制。";
        if (_saveCandidateWindow is { IsVisible: true }) return "正在编辑候选提示词，暂不叠加提醒。";
        if (_reminderWindow is { IsVisible: true }) return "已有提醒显示，暂不叠加第二张。";
        var remaining = ReminderCooldown - (DateTimeOffset.UtcNow - _lastReminderUtc);
        return remaining > TimeSpan.Zero ? $"提醒间隔尚余 {Math.Ceiling(remaining.TotalSeconds)} 秒。" : null;
    }

    private void SettingsButton_Click(object sender, RoutedEventArgs e)
    {
        if (_settingsWindow is { IsVisible: true })
        {
            _settingsWindow.Activate();
            return;
        }

        var app = (App)Application.Current;
        var settings = new RecognitionSettingsWindow(
            app.Settings, app.RecognitionSettingsError,
            ImportPromptFileAsync, ExportPromptFileAsync) { Owner = this };
        _settingsWindow = settings;
        try
        {
            if (settings.ShowDialog() == true)
            {
                StatusText.Text = "设置已保存；快捷键更改将在重启 PP 后生效。";
            }
        }
        finally
        {
            _settingsWindow = null;
        }
    }

    private async Task<string> ImportPromptFileAsync(Window owner)
    {
        if (_library is null || _repository is null)
        {
            throw new InvalidOperationException("提示词库尚未就绪。");
        }

        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "选择提示词文件",
            Filter = "提示词文件 (*.json;*.csv)|*.json;*.csv|JSON (*.json)|*.json|CSV (*.csv)|*.csv"
        };
        if (dialog.ShowDialog(owner) != true)
        {
            return string.Empty;
        }

        var existing = await _library.GetAllAsync(includeDeleted: true);
        var preview = _transferService.Preview(dialog.FileName, existing.Select(prompt => prompt.Body));
        var previewWindow = new ImportPreviewWindow(preview) { Owner = owner };
        if (previewWindow.ShowDialog() != true)
        {
            return preview.NewCount == 0 && preview.DuplicateCount > 0
                ? $"文件中的 {preview.DuplicateCount} 条正文均已存在，没有新内容可导入。"
                : string.Empty;
        }

        var prompts = preview.Rows.Where(row => row.CanImport)
            .Select(row => new PromptEntry
            {
                Title = row.Title,
                Body = row.Body,
                Tags = row.Tags
            }).ToArray();
        var backupPath = await _repository.BackupAndImportAsync(prompts);
        try
        {
            await LoadPromptsAsync();
        }
        catch (Exception exception)
        {
            return $"已导入 {prompts.Length} 条，备份位于 {backupPath}。列表刷新失败，请重启 PP：{exception.Message}";
        }

        StatusText.Text = $"已导入 {prompts.Length} 条；备份：{backupPath}";
        return $"导入 {prompts.Length} 条；跳过重复 {preview.DuplicateCount} 条。备份：{backupPath}";
    }

    private async Task<string> ExportPromptFileAsync(Window owner)
    {
        if (_library is null)
        {
            throw new InvalidOperationException("提示词库尚未就绪。");
        }

        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "导出提示词",
            Filter = "JSON (*.json)|*.json|CSV (*.csv)|*.csv",
            FileName = "promptpocket-export.json",
            AddExtension = true
        };
        if (dialog.ShowDialog(owner) != true)
        {
            return string.Empty;
        }

        var prompts = await _library.GetAllAsync();
        _transferService.Export(dialog.FileName, prompts);
        return $"已导出 {prompts.Count} 条到 {dialog.FileName}";
    }

    private void OpenCandidateEditor(string text)
    {
        if (_saveCandidateWindow is { IsVisible: true })
        {
            _saveCandidateWindow.Activate();
            return;
        }

        var editor = new SaveCandidateWindow(text, SaveCandidateAsync);
        _saveCandidateWindow = editor;
        editor.Closed += (_, _) =>
        {
            if (ReferenceEquals(_saveCandidateWindow, editor))
            {
                _saveCandidateWindow = null;
            }
        };
        editor.Show();
        editor.Activate();
    }

    private async Task SaveCandidateAsync(string title, string body, string tags)
    {
        if (_library is null)
        {
            throw new InvalidOperationException("提示词库尚未就绪。");
        }

        var normalized = PromptCandidateClassifier.NormalizeForDuplicate(body);
        var existing = await _library.GetAllAsync();
        if (existing.Any(prompt =>
                PromptCandidateClassifier.NormalizeForDuplicate(prompt.Body) == normalized))
        {
            throw new InvalidOperationException("提示词库或回收站已有相同正文，请勿重复保存。");
        }

        var prompt = new PromptEntry { Title = title, Body = body, Tags = tags };
        await _library.SaveAsync(prompt);
        try
        {
            await LoadPromptsAsync(prompt.Id);
            StatusText.Text = "已保存发现的提示词。";
        }
        catch
        {
            StatusText.Text = "提示词已保存；列表刷新失败，请重启 PP 后查看。";
        }
    }

    public async void ShowQuickPopup(bool captureTarget = false)
    {
        if (!Dispatcher.CheckAccess())
        {
            _ = Dispatcher.BeginInvoke(new Action(() => ShowQuickPopup(captureTarget)));
            return;
        }

        if (_library is null)
        {
            return;
        }

        if (_quickPromptWindow is { IsVisible: true })
        {
            _quickPromptWindow.Activate();
            return;
        }

        try
        {
            var target = captureTarget ? WindowPasteService.CaptureTarget() : null;
            var cursorPosition = System.Windows.Forms.Cursor.Position;
            var prompts = await _library.GetAllAsync();
            var visiblePrompts = _library.Filter(prompts, string.Empty, PromptFilter.All);
            _quickPromptWindow = new QuickPromptWindow(visiblePrompts,
                (prompt, shouldInsert) => UsePromptFromPopup(prompt, target, shouldInsert), cursorPosition, target is not null);
            _quickPromptWindow.Closed += (_, _) => _quickPromptWindow = null;
            _quickPromptWindow.Show();
        }
        catch (Exception exception)
        {
            ((App)Application.Current).Diagnostics.Record("打开快捷弹窗", exception);
            StatusText.Text = $"快捷弹窗打开失败：{exception.Message}";
            ((App)Application.Current).ShowTrayNotification("提示词口袋", "快捷弹窗打开失败，请打开管理窗口查看。");
        }
    }

    private async Task UsePromptFromPopup(PromptEntry prompt, TargetWindow? target, bool shouldInsert)
    {
        if (_library is null)
        {
            return;
        }

        try
        {
            ((App)Application.Current).WriteOwnClipboardText(prompt.Body);
            var inserted = shouldInsert && await WindowPasteService.TryPasteAsync(target);
            await _library.MarkUsedAsync(prompt.Id);
            await LoadPromptsAsync(prompt.Id);
            StatusText.Text = inserted
                ? "已插入到目标输入框。"
                : shouldInsert
                    ? "未能自动插入；正文已复制，请到目标输入框按 Ctrl+V。"
                    : "正文已复制到剪贴板。";
            if (shouldInsert && !inserted)
            {
                ((App)Application.Current).ShowTrayNotification("提示词已复制", "未能自动插入，请到目标输入框按 Ctrl+V。");
            }
        }
        catch (Exception exception)
        {
            ((App)Application.Current).Diagnostics.Record("从快捷弹窗调用提示词", exception);
            ((App)Application.Current).ShowTrayNotification("复制失败", exception.Message);
        }
    }

    private void MainWindow_Closing(object? sender, CancelEventArgs e)
    {
        if (Application.Current is App { IsExiting: false })
        {
            e.Cancel = true;
            Hide();
        }
    }

    private void MinimizeButton_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void MaximizeButton_Click(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        UpdateWindowStateGlyph();
    }

    private void Window_StateChanged(object? sender, EventArgs e) => UpdateWindowStateGlyph();

    private void UpdateWindowStateGlyph()
    {
        if (MaximizeGlyph is null || RestoreGlyph is null)
        {
            return;
        }

        var isMaximized = WindowState == WindowState.Maximized;
        MaximizeGlyph.Visibility = isMaximized ? Visibility.Collapsed : Visibility.Visible;
        RestoreGlyph.Visibility = isMaximized ? Visibility.Visible : Visibility.Collapsed;
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();
}
