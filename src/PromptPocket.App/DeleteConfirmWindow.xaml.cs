using System.Windows;
using System.Windows.Media;

namespace PromptPocket;

public partial class DeleteConfirmWindow : Window
{
    public DeleteConfirmWindow(string title, string message, bool permanently)
    {
        InitializeComponent();
        TitleText.Text = title;
        MessageText.Text = message;
        ConfirmButton.Content = permanently ? "彻底删除" : "移入回收站";
        if (permanently)
        {
            ConfirmButton.Background = (System.Windows.Media.Brush)
                System.Windows.Application.Current.Resources["BrushB65C62"];
        }
    }

    private void Confirm_Click(object sender, RoutedEventArgs e) => DialogResult = true;

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
