using System.Windows;
using System.Windows.Input;
using PromptPocket.Core.Services;

namespace PromptPocket;

public partial class SaveCandidateWindow : Window
{
    private readonly Func<string, string, string, Task> _save;
    private bool _isSaving;
    private string _lastSuggestedTitle = string.Empty;
    private string _lastSuggestedTags = string.Empty;
    private bool _isUpdatingSuggestions;
    private bool _titleManuallyEdited;
    private bool _tagsManuallyEdited;

    internal bool IsSaving => _isSaving;

    public SaveCandidateWindow(string body, Func<string, string, string, Task> save)
    {
        InitializeComponent();
        _save = save;
        BodyBox.Text = body;
        UpdateSuggestions();
        Loaded += (_, _) => TitleBox.Focus();
        Closing += (_, args) => args.Cancel = _isSaving;
    }

    private void BodyBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (TitleBox is not null && TagsBox is not null)
        {
            UpdateSuggestions();
        }
    }

    private void UpdateSuggestions()
    {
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

    private void TitleBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (!_isUpdatingSuggestions)
        {
            _titleManuallyEdited = true;
        }
    }

    private void TagsBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (!_isUpdatingSuggestions)
        {
            _tagsManuallyEdited = true;
        }
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Close();
        }
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        _isSaving = true;
        SaveButton.IsEnabled = false;
        ErrorText.Text = string.Empty;
        try
        {
            var title = !_titleManuallyEdited && string.IsNullOrWhiteSpace(TitleBox.Text)
                ? PromptMetadataSuggester.SuggestTitle(BodyBox.Text) : TitleBox.Text.Trim();
            var tags = !_tagsManuallyEdited && string.IsNullOrWhiteSpace(TagsBox.Text)
                ? PromptMetadataSuggester.SuggestTags(BodyBox.Text) : TagsBox.Text.Trim();
            await _save(title, BodyBox.Text, tags);
            _isSaving = false;
            Close();
        }
        catch (Exception exception)
        {
            ErrorText.Text = exception.Message;
        }
        finally
        {
            _isSaving = false;
            SaveButton.IsEnabled = true;
        }
    }
}
