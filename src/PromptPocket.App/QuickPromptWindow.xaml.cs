using System.Collections.ObjectModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Input;
using PromptPocket.Core.Models;
using PromptPocket.Services;
using Button = System.Windows.Controls.Button;
using DrawingPoint = System.Drawing.Point;
using Forms = System.Windows.Forms;
using Application = System.Windows.Application;

namespace PromptPocket;

public partial class QuickPromptWindow : Window
{
    private const int CursorOffset = 12;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private readonly IReadOnlyList<PromptEntry> _prompts;
    private readonly Func<PromptEntry, bool, Task> _onPromptSelected;
    private readonly bool _canInsert;
    private readonly ObservableCollection<PromptEntry> _visiblePrompts = [];
    private readonly DrawingPoint _cursorPosition;
    private bool _isInvoking;

    public QuickPromptWindow(IReadOnlyList<PromptEntry> prompts, Func<PromptEntry, bool, Task> onPromptSelected,
        DrawingPoint cursorPosition, bool canInsert)
    {
        InitializeComponent();
        _prompts = prompts;
        _onPromptSelected = onPromptSelected;
        _canInsert = canInsert;
        _cursorPosition = cursorPosition;
        PromptItems.ItemsSource = _visiblePrompts;
        HintText.Text = canInsert ? "↑↓ 选择 · Enter 插入 · 悬停预览 · Esc 关闭" : "↑↓ 选择 · Enter 复制 · 悬停预览 · Esc 关闭";
        RefreshPrompts();
        SourceInitialized += (_, _) => PositionNearCursor();
        Loaded += (_, _) =>
        {
            PositionNearCursor();
            ApplyAppearance();
            SearchBox.Focus();
        };
    }

    public void ApplyAppearance()
    {
        _ = Dispatcher.BeginInvoke(new Action(() =>
            UiAppearanceService.ApplyFontSize(this, ((App)Application.Current).Settings.QuickFontSize)),
            System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void PositionNearCursor()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (!GetWindowRect(handle, out var windowRect))
        {
            return;
        }

        var workArea = Forms.Screen.FromPoint(_cursorPosition).WorkingArea;
        var width = windowRect.Right - windowRect.Left;
        var height = windowRect.Bottom - windowRect.Top;
        var x = _cursorPosition.X + CursorOffset;
        var y = _cursorPosition.Y + CursorOffset;

        if (x + width > workArea.Right)
        {
            x = _cursorPosition.X - width - CursorOffset;
        }

        if (y + height > workArea.Bottom)
        {
            y = _cursorPosition.Y - height - CursorOffset;
        }

        x = Math.Clamp(x, workArea.Left, Math.Max(workArea.Left, workArea.Right - width));
        y = Math.Clamp(y, workArea.Top, Math.Max(workArea.Top, workArea.Bottom - height));
        SetWindowPos(handle, IntPtr.Zero, x, y, 0, 0, SwpNoSize | SwpNoZOrder | SwpNoActivate);
    }

    private void Header_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.LeftButton == System.Windows.Input.MouseButtonState.Pressed)
        {
            DragMove();
            e.Handled = true;
        }
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => RefreshPrompts();

    private void RefreshPrompts()
    {
        var selectedId = (PromptItems.SelectedItem as PromptEntry)?.Id;
        var query = SearchBox?.Text.Trim();
        var matches = string.IsNullOrEmpty(query)
            ? _prompts
            : _prompts.Where(prompt =>
                prompt.Title.Contains(query, StringComparison.OrdinalIgnoreCase)
                || prompt.Body.Contains(query, StringComparison.OrdinalIgnoreCase)
                || prompt.Tags.Contains(query, StringComparison.OrdinalIgnoreCase)).ToArray();

        _visiblePrompts.Clear();
        foreach (var prompt in matches)
        {
            _visiblePrompts.Add(prompt);
        }
        PromptItems.SelectedItem = selectedId is null
            ? null
            : _visiblePrompts.FirstOrDefault(prompt => prompt.Id == selectedId.Value);

        if (IsLoaded && ((App)Application.Current).Settings.QuickFontSize != 13)
        {
            ApplyAppearance();
        }

        if (EmptyText is not null)
        {
            EmptyText.Visibility = _visiblePrompts.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private async void PromptTitleButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: PromptEntry prompt })
        {
            return;
        }

        await InvokePromptAsync(prompt, _canInsert);
    }

    private async void CopyPromptButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: PromptEntry prompt })
        {
            return;
        }

        await InvokePromptAsync(prompt, false);
    }

    private async Task InvokePromptAsync(PromptEntry prompt, bool shouldInsert)
    {
        if (_isInvoking) return;
        _isInvoking = true;
        Close();
        await _onPromptSelected(prompt, shouldInsert);
    }

    private async void Window_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Close();
            return;
        }

        if (Keyboard.Modifiers != ModifierKeys.None)
        {
            return;
        }

        if (e.Key is Key.Up or Key.Down)
        {
            e.Handled = true;
            if (_visiblePrompts.Count == 0) return;
            var current = PromptItems.SelectedIndex;
            var next = current < 0
                ? e.Key == Key.Down ? 0 : _visiblePrompts.Count - 1
                : Math.Clamp(current + (e.Key == Key.Down ? 1 : -1), 0, _visiblePrompts.Count - 1);
            PromptItems.SelectedIndex = next;
            PromptItems.ScrollIntoView(PromptItems.SelectedItem);
            return;
        }

        if (e.Key == Key.Return && e.OriginalSource is not Button &&
            PromptItems.SelectedItem is PromptEntry prompt)
        {
            e.Handled = true;
            await InvokePromptAsync(prompt, _canInsert);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr handle, out WindowRect rect);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr handle, IntPtr insertAfter, int x, int y, int width, int height, uint flags);
}
