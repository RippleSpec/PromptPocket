using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.ComponentModel;
using PromptPocket.Core.Services;
using PromptPocket.Services;

namespace PromptPocket;

public partial class RecognitionSettingsWindow : Window
{
    private readonly PromptCandidateClassifier _classifier = new();
    private readonly AppSettings _initial;
    private readonly Func<Window, Task<string>> _import;
    private readonly Func<Window, Task<string>> _export;
    private bool _ready;
    private bool _busy;
    private bool _startupChanged;

    public RecognitionSettingsWindow(AppSettings current, string? loadError,
        Func<Window, Task<string>> import, Func<Window, Task<string>> export)
    {
        InitializeComponent();
        _initial = current;
        _import = import;
        _export = export;
        ModeBox.SelectedIndex = current.Recognition.Mode switch
        {
            PromptRecognitionMode.Broad => 0,
            PromptRecognitionMode.RoleOnly => 2,
            _ => 1
        };
        ScoreSlider.Value = current.Recognition.EffectiveMinimumScore;
        HotkeyBox.SelectedIndex = current.Hotkey switch
        {
            "Ctrl+Alt+F12" => 1,
            "Ctrl+Shift+F11" => 2,
            _ => 0
        };
        IgnoredAppsBox.Text = current.IgnoredApps;
        ManagerFontSlider.Value = current.ManagerFontSize;
        QuickFontSlider.Value = current.QuickFontSize;
        DarkModeCheck.IsChecked = current.DarkMode;
        SoundCheck.IsChecked = current.ReminderSound;
        try
        {
            StartupCheck.IsChecked = StartupRegistrationService.IsEnabledForCurrentExecutable();
            if (StartupCheck.IsChecked != true && StartupRegistrationService.GetRegisteredCommand() is not null)
            {
                StartupHint.Text = "检测到指向其他位置的 PP 启动项。勾选并保存可改为当前程序。";
            }
        }
        catch (Exception exception)
        {
            StartupCheck.IsEnabled = false;
            StartupHint.Text = $"无法读取开机启动项：{exception.Message}";
        }
        if (!string.IsNullOrWhiteSpace(loadError))
        {
            ErrorText.Text = $"原设置读取失败，已使用默认值：{loadError}";
        }

        _ready = true;
        SelectTab(0);
        RecentDecisionText.Text = ((App)System.Windows.Application.Current).LastClipboardDecision;
        ((App)System.Windows.Application.Current).ClipboardDecisionChanged += OnClipboardDecisionChanged;
        Closed += (_, _) => ((App)System.Windows.Application.Current).ClipboardDecisionChanged -= OnClipboardDecisionChanged;
        UpdatePreview();
        UpdateFontLabels();
    }

    private void OnClipboardDecisionChanged(string message) => RecentDecisionText.Text = message;

    private void RulesTab_Click(object sender, RoutedEventArgs e) => SelectTab(0);
    private void GeneralTab_Click(object sender, RoutedEventArgs e) => SelectTab(1);
    private void DataTab_Click(object sender, RoutedEventArgs e) => SelectTab(2);

    private void SelectTab(int tab)
    {
        RulesPanel.Visibility = tab == 0 ? Visibility.Visible : Visibility.Collapsed;
        GeneralPanel.Visibility = tab == 1 ? Visibility.Visible : Visibility.Collapsed;
        DataPanel.Visibility = tab == 2 ? Visibility.Visible : Visibility.Collapsed;
        var buttons = new[] { RulesTabButton, GeneralTabButton, DataTabButton };
        for (var index = 0; index < buttons.Length; index++)
        {
            buttons[index].Background = (System.Windows.Media.Brush)System.Windows.Application.Current.Resources[
                index == tab ? "SelectedTabBrush" : "BrushF1F3F6"];
            buttons[index].Foreground = (System.Windows.Media.Brush)System.Windows.Application.Current.Resources[
                index == tab ? "Brush303642" : "Brush667386"];
        }
    }

    private PromptRecognitionMode SelectedMode => ModeBox.SelectedIndex switch
    {
        0 => PromptRecognitionMode.Broad,
        2 => PromptRecognitionMode.RoleOnly,
        _ => PromptRecognitionMode.Balanced
    };

    private AppSettings CurrentSettings => _initial with
    {
        Recognition = new PromptRecognitionOptions
        {
            Mode = SelectedMode,
            MinimumScore = (int)ScoreSlider.Value
        },
        Hotkey = (HotkeyBox.SelectedItem as ComboBoxItem)?.Content?.ToString()
            ?? "Ctrl+Shift+F12",
        IgnoredApps = IgnoredAppsBox.Text.Trim(),
        ManagerFontSize = ManagerFontSlider.Value,
        QuickFontSize = QuickFontSlider.Value,
        DarkMode = DarkModeCheck.IsChecked == true,
        ReminderSound = SoundCheck.IsChecked == true
    };

    private void ModeBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready) return;
        ScoreSlider.Value = new PromptRecognitionOptions { Mode = SelectedMode }.EffectiveMinimumScore;
        UpdatePreview();
    }

    private void ScoreSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_ready) UpdatePreview();
    }

    private void FontSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_ready) UpdateFontLabels();
    }

    private void StartupCheck_Click(object sender, RoutedEventArgs e) => _startupChanged = true;

    private async void PickApp_Click(object sender, RoutedEventArgs e)
    {
        PickAppButton.IsEnabled = false;
        try
        {
            PickAppHint.Text = "请切换到要忽略的应用，3 秒后自动读取当前窗口。";
            await Task.Delay(3000);
            var name = ForegroundProcessService.GetProcessName();
            if (string.IsNullOrWhiteSpace(name) ||
                string.Equals(name, "PromptPocket", StringComparison.OrdinalIgnoreCase))
            {
                PickAppHint.Text = "未找到其他应用窗口，请重试。";
                return;
            }

            var names = IgnoredAppsBox.Text.Split([',', ';', '\n', '\r'],
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (!names.Any(value => string.Equals(System.IO.Path.GetFileNameWithoutExtension(value),
                    name, StringComparison.OrdinalIgnoreCase)))
            {
                IgnoredAppsBox.Text = string.Join(", ", names.Append(name));
            }

            PickAppHint.Text = $"已添加 {name}；保存设置后生效。";
        }
        finally
        {
            PickAppButton.IsEnabled = true;
            Activate();
            Topmost = true;
            Topmost = false;
            Focus();
        }
    }

    private void PreviewBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_ready) UpdatePreview();
    }

    private void UpdateFontLabels()
    {
        ManagerFontText.Text = $"{ManagerFontSlider.Value:0} 级";
        QuickFontText.Text = $"{QuickFontSlider.Value:0} 级";
    }

    private void UpdatePreview()
    {
        var options = CurrentSettings.Recognition;
        ScoreValueText.Text = $"{options.EffectiveMinimumScore} 分";
        var result = _classifier.Evaluate(PreviewBox.Text, options: options);
        PreviewResultText.Text = string.IsNullOrWhiteSpace(PreviewBox.Text)
            ? "输入示例后查看判断结果"
            : result.IsCandidate ? $"会提醒 · 得分 {result.Score}" : $"不会提醒 · 得分 {result.Score}";
        PreviewReasonsText.Text = string.IsNullOrWhiteSpace(PreviewBox.Text)
            ? "预览不检查已有库重复、监听暂停或提醒间隔。"
            : string.Join("；", result.Reasons);
    }

    private async void Import_Click(object sender, RoutedEventArgs e) => await RunTransferAsync(_import);

    private async void Export_Click(object sender, RoutedEventArgs e) => await RunTransferAsync(_export);

    private void SaveTemplate_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "保存提示词导入模板",
            Filter = "JSON 文件 (*.json)|*.json",
            FileName = "提示词导入模板.json"
        };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            using var stream = typeof(RecognitionSettingsWindow).Assembly.GetManifestResourceStream(
                "PromptPocket.PromptImportTemplate.json")
                ?? throw new InvalidOperationException("内置模板未找到。");
            using var reader = new System.IO.StreamReader(stream, System.Text.Encoding.UTF8);
            System.IO.File.WriteAllText(dialog.FileName, reader.ReadToEnd(), new System.Text.UTF8Encoding(true));
            DataResultText.Text = $"模板已保存到 {dialog.FileName}。修改标题、正文和标签后即可导入。";
        }
        catch (Exception exception)
        {
            DataResultText.Text = $"保存模板失败：{exception.Message}";
        }
    }

    private async Task RunTransferAsync(Func<Window, Task<string>> action)
    {
        _busy = true;
        ImportButton.IsEnabled = false;
        ExportButton.IsEnabled = false;
        try
        {
            var result = await action(this);
            if (!string.IsNullOrWhiteSpace(result))
            {
                DataResultText.Foreground = (System.Windows.Media.Brush)
                    System.Windows.Application.Current.Resources["Brush667386"];
                DataResultText.Text = result;
            }
        }
        catch (Exception exception)
        {
            DataResultText.Foreground = (System.Windows.Media.Brush)
                System.Windows.Application.Current.Resources["BrushB65C62"];
            DataResultText.Text = exception.Message;
        }
        finally
        {
            ImportButton.IsEnabled = true;
            ExportButton.IsEnabled = true;
            _busy = false;
        }
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed) DragMove();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        if (!_busy) DialogResult = false;
    }

    private void Window_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape && !_busy) DialogResult = false;
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (_busy) e.Cancel = true;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        try
        {
            var previousStartupCommand = _startupChanged
                ? StartupRegistrationService.GetRegisteredCommand() : null;
            if (_startupChanged)
            {
                StartupRegistrationService.SetEnabled(StartupCheck.IsChecked == true);
            }
            try
            {
                ((App)System.Windows.Application.Current).SaveSettings(CurrentSettings);
            }
            catch
            {
                if (_startupChanged)
                {
                    StartupRegistrationService.RestoreCommand(previousStartupCommand);
                }
                throw;
            }
            DialogResult = true;
        }
        catch (Exception exception)
        {
            ErrorText.Text = $"保存失败：{exception.Message}";
        }
    }
}
