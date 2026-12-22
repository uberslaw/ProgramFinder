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

    /// <param name="question">The words to show. They come from SavedScanText, which tests can reach.</param>
    public ResumePromptWindow(bool interrupted, string question)
    {
        InitializeComponent();
        BodyText.Text = question;
        if (interrupted)
        {
            PrimaryButton.Content = "Resume";
            SecondaryButton.Content = "Load saved files";
            _primaryChoice = ResumePromptChoice.Resume;
        }
        else
        {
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
