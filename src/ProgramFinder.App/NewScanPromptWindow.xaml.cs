using System.Windows;
using ProgramFinder.Core;

namespace ProgramFinder.App;

public enum NewScanChoice
{
    Cancel,
    Resume,
    StartNew
}

/// <summary>
/// Asks before a new scan takes the place of saved scan files. What it says and whether it is shown
/// at all is decided by <see cref="SavedScanText.BeforeNewScan"/>.
/// </summary>
public partial class NewScanPromptWindow : Window
{
    public NewScanPromptWindow(NewScanCheck check)
    {
        InitializeComponent();
        BodyText.Text = check.Message;
        if (!check.CanResumeInstead)
            ResumeButton.Visibility = Visibility.Collapsed;
    }

    public NewScanChoice Choice { get; private set; } = NewScanChoice.Cancel;

    private void Resume_Click(object sender, RoutedEventArgs e)
    {
        Choice = NewScanChoice.Resume;
        DialogResult = true;
    }

    private void Start_Click(object sender, RoutedEventArgs e)
    {
        Choice = NewScanChoice.StartNew;
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        Choice = NewScanChoice.Cancel;
        DialogResult = false;
    }
}
