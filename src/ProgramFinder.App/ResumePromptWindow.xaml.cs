using System.Windows;

namespace ProgramFinder.App;

public enum ResumePromptChoice
{
    NotNow,
    Load,
    Resume
}

public partial class ResumePromptWindow : Window
{
    private readonly ResumePromptChoice _primaryChoice;

    public ResumePromptWindow(bool interrupted, string root, int fileCount, string? scanDate)
    {
        InitializeComponent();
        var files = fileCount == 1 ? "1 file" : $"{fileCount:N0} files";
        if (interrupted)
        {
            var saved = fileCount == 1 ? "1 file is already saved" : $"{fileCount:N0} files are already saved";
            BodyText.Text = $"A scan of {root} was interrupted. {saved}. Resume it?";
            PrimaryButton.Content = "Resume";
            SecondaryButton.Content = "Load saved files";
            _primaryChoice = ResumePromptChoice.Resume;
        }
        else
        {
            var date = string.IsNullOrWhiteSpace(scanDate) ? "unknown" : scanDate;
            BodyText.Text = $"Load the last scan of {root}? {files}, scan date {date}.";
            PrimaryButton.Content = "Load";
            SecondaryButton.Visibility = Visibility.Collapsed;
            _primaryChoice = ResumePromptChoice.Load;
        }
    }

    public ResumePromptChoice Choice { get; private set; } = ResumePromptChoice.NotNow;

    public bool DontAskAgain => DontAsk.IsChecked == true;

    private void Primary_Click(object sender, RoutedEventArgs e)
    {
        Choice = _primaryChoice;
        DialogResult = true;
    }

    private void Secondary_Click(object sender, RoutedEventArgs e)
    {
        Choice = ResumePromptChoice.Load;
        DialogResult = true;
    }

    private void NotNow_Click(object sender, RoutedEventArgs e)
    {
        Choice = ResumePromptChoice.NotNow;
        DialogResult = false;
    }
}
