using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PromptPocket.Storage.Transfer;

namespace PromptPocket;

public partial class ImportPreviewWindow : Window
{
    public ImportPreviewWindow(ImportPreview preview)
    {
        InitializeComponent();
        RowsList.ItemsSource = preview.Rows;
        SummaryText.Text = $"{System.IO.Path.GetFileName(preview.FilePath)} · 可导入 {preview.NewCount} 条，" +
            $"重复 {preview.DuplicateCount} 条，错误 {preview.ErrorCount} 条。" +
            (preview.ErrorCount > 0 ? "请先修改错误行后重新选择文件。"
                : preview.NewCount == 0 && preview.DuplicateCount > 0
                    ? $"全部 {preview.DuplicateCount} 条正文已存在，不能重复导入。"
                    : preview.DuplicateCount > 0 ? "重复项将跳过。" : string.Empty);
        if (preview.NewCount == 0 && preview.DuplicateCount > 0)
        {
            SummaryText.Foreground = (System.Windows.Media.Brush)
                System.Windows.Application.Current.Resources["BrushB65C62"];
        }
        ConfirmButton.IsEnabled = preview.CanCommit;
        if (preview.Rows.Count > 0)
        {
            RowsList.SelectedIndex = 0;
        }
    }

    private void RowsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (RowsList.SelectedItem is ImportRow row)
        {
            RowInfoText.Text = $"第 {row.SourceRow} 行 · {row.Status} · 标签：{row.Tags}";
            BodyPreviewBox.Text = row.Body;
        }
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private void Confirm_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
