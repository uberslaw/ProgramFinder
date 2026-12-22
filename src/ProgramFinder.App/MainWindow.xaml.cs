using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using ProgramFinder.Core;

namespace ProgramFinder.App;

public partial class MainWindow : Window
{
    private readonly MainViewModel _model = new();
    private readonly ConcurrentQueue<ProgramRecord> _pending = new();
    private readonly DispatcherTimer _flush;
    private CancellationTokenSource? _scan;
    private Task? _scanTask;
    private ScanControl? _control;
    private ScanCheckpoint? _checkpoint;
    private bool _prompting;
    private bool _closing;
    private ProgramRecord? _pressedRecord;
    private HelpWindow? _help;

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _model;
        _model.Attach(CollectionViewSource.GetDefaultView(_model.Records));
        _flush = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        _flush.Tick += (_, _) =>
        {
            Flush();
            _model.TickClock();
            if (_model.IsScanning && _checkpoint != null)
            {
                try
                {
                    _checkpoint.UpdateElapsed(_model.ActiveElapsed, _model.PausedElapsed);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    AppLog.Write(ex);
                }
            }
        };
        _flush.Start();
        _model.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(MainViewModel.HasDiff))
                ChangeColumn.Visibility = _model.HasDiff ? Visibility.Visible : Visibility.Collapsed;
        };
        Loaded += (_, _) =>
        {
            _model.LoadSettings();
            _model.RefreshSavedScan();
            if (WindowsUser.IsElevated())
            {
                _model.ShowBanner("warning", "Program Finder is running as administrator. Mapped drives such as Z: are often hidden when elevated. Scan a UNC path \\\\server\\share, or restart the app as your signed-in user.");
            }
            PathBox.Focus();
            // After the window is on screen. A dialog inside Loaded can close the app.
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(PromptForLastScan));
        };
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (_closing)
        {
            base.OnClosing(e);
            return;
        }

        foreach (var owned in OwnedWindows.Cast<Window>().ToList())
        {
            try
            {
                owned.Close();
            }
            catch (InvalidOperationException)
            {
            }
        }

        if (_scanTask == null || _scanTask.IsCompleted)
        {
            _closing = true;
            FlushCheckpoint();
            base.OnClosing(e);
            return;
        }

        // Stay open until the scan has saved. Waiting on this thread would block the scan's own
        // finish, which comes back to this thread.
        e.Cancel = true;
        _closing = true;
        _scan?.Cancel();
        _ = FinishCloseAsync();
    }

    private async Task FinishCloseAsync()
    {
        var scan = _scanTask;
        if (scan != null)
        {
            var finished = await Task.WhenAny(scan, Task.Delay(ScanClose.WaitMilliseconds)).ConfigureAwait(true);
            if (finished != scan)
                FlushCheckpoint();
        }

        FlushCheckpoint();
        Close();
    }

    private void PathBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && _model.CanScan)
        {
            e.Handled = true;
            Scan_Click(sender, e);
        }
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
        {
            FilterBox.Focus();
            FilterBox.SelectAll();
            e.Handled = true;
        }
        else if (e.Key == Key.F1)
        {
            ShowHelp(null);
            e.Handled = true;
        }
    }

    private void Help_Click(object sender, RoutedEventArgs e) => ShowHelp(null);

    private void About_Click(object sender, RoutedEventArgs e) => ShowHelp(HelpWindow.AboutTopic);

    /// <param name="topic">The title of the topic to open, or null to leave the help where it is.</param>
    private void ShowHelp(string? topic)
    {
        if (_help == null)
        {
            // Owned, so a request to close the app from outside goes to this window and not to the help.
            var help = new HelpWindow { Owner = this };
            help.MatchLook(this);
            help.PlaceOver(this);
            help.Closed += (_, _) => _help = null;
            _help = help;
            help.Show();
        }
        else
        {
            if (_help.WindowState == WindowState.Minimized)
                _help.WindowState = WindowState.Normal;
            _help.Activate();
        }

        if (topic != null)
            _help.ShowTopic(topic);
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Choose the software folder to scan",
            Multiselect = false
        };
        var current = _model.RootPath.Trim();
        if (current.Length >= 2 && current[1] == ':' && Directory.Exists(current))
            dialog.InitialDirectory = current;
        if (dialog.ShowDialog() == true && !string.IsNullOrWhiteSpace(dialog.FolderName))
            _model.RootPath = dialog.FolderName;
    }

    private async void Scan_Click(object sender, RoutedEventArgs e)
    {
        if (_model.IsScanning || _prompting)
            return;
        if (!_model.HasFileType)
        {
            _model.ShowBanner("error", "Choose at least one file type.");
            return;
        }

        var saved = ScanCheckpoint.Examine(ProgramFinderPaths.Resume);
        ScanCheckpointSnapshot? snapshot = null;
        var loadError = "";
        if (saved.IsUnfinished)
        {
            try
            {
                snapshot = ScanCheckpoint.TryLoad(saved);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                loadError = ex.Message;
            }
        }

        var check = SavedScanText.BeforeNewScan(saved, snapshot?.Programs.Count ?? saved.State?.SavedFileCount ?? 0);
        if (check.NeedsConfirmation)
        {
            var dialog = new NewScanPromptWindow(check) { Owner = this };
            _prompting = true;
            try
            {
                dialog.ShowDialog();
            }
            finally
            {
                _prompting = false;
            }

            if (dialog.Choice == NewScanChoice.Resume)
            {
                if (snapshot != null)
                    await StartResume(snapshot);
                else
                    _model.ShowBanner("error", "Could not resume the saved scan. " + loadError);
                return;
            }

            if (dialog.Choice != NewScanChoice.StartNew)
                return;
        }

        _checkpoint?.Dispose();
        _checkpoint = new ScanCheckpoint(ProgramFinderPaths.Resume);
        _scanTask = RunScan(resume: null, continued: false);
        await _scanTask;
    }

    /// <summary>Tells the user about saved scan files this version cannot use. False when there is no such problem.</summary>
    private bool ShowSavedScanProblem(SavedScanInfo saved, bool atStartUp = false)
    {
        var problem = SavedScanText.Problem(saved);
        if (problem == null)
            return false;
        // At start-up the warning about running as administrator may already be showing. Neither may hide the other.
        var text = atStartUp && _model.BannerKind == "warning" && !string.IsNullOrWhiteSpace(_model.BannerText)
            ? _model.BannerText + " " + problem
            : problem;
        _model.ShowBanner("warning", text);
        _model.RefreshSavedScan();
        return true;
    }

    private async Task RunScan(ScanResume? resume, bool continued)
    {
        var settingsWarning = _model.RememberSettings();
        while (_pending.TryDequeue(out _))
        {
        }

        _control = new ScanControl();
        if (!continued)
            _model.BeginScan();
        _scan = new CancellationTokenSource();
        var progress = new Progress<ScanProgress>(_model.ApplyProgress);
        try
        {
            var result = await _model.ScanAsync(progress, record => _pending.Enqueue(record), _scan.Token, _control, resume, _checkpoint);
            Flush();
            if (continued)
            {
                var saved = ScanCheckpoint.TryLoad(ProgramFinderPaths.Resume);
                if (saved != null)
                    _model.KeepSavedRows(saved.Programs);
                result = _model.WithEveryRow(result);
            }
            if (!string.IsNullOrWhiteSpace(settingsWarning))
                result.Warnings.Add(settingsWarning);
            ScanLog.TryWrite(result);
            _model.Complete(result);
            if (!string.IsNullOrWhiteSpace(settingsWarning) && result.DiscoveryErrors.Count == 0 && result.SkippedEntries.Count == 0)
                _model.ShowBanner("warning", settingsWarning);
        }
        catch (Exception ex) when (ex is ArgumentException or DirectoryNotFoundException or IOException or InvalidOperationException)
        {
            Flush();
            _model.Fail(ex.Message);
        }
        catch (Exception ex)
        {
            Flush();
            var log = AppLog.Write(ex);
            _model.Fail(ex.Message + " Log: " + log);
        }
        finally
        {
            FlushCheckpoint();
            // Closed here, not when the next scan starts, so another window is free to use the saved scan.
            _checkpoint?.Dispose();
            if (_checkpoint?.SetAsideFolder is { } setAside)
                _model.Note(SavedScanText.SetAsideNote(setAside));
            _control?.Dispose();
            _control = null;
            _model.SetPaused(false);
            _scan?.Dispose();
            _scan = null;
            _model.RefreshSavedScan();
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => _scan?.Cancel();

    private void Pause_Click(object sender, RoutedEventArgs e)
    {
        _control?.Pause();
        _model.SetPaused(true);
        FlushCheckpoint();
    }

    private void Resume_Click(object sender, RoutedEventArgs e)
    {
        _control?.Resume();
        _model.SetPaused(false);
    }

    private void ShowAdded_Click(object sender, RoutedEventArgs e) => _model.ShowDiffSlice("Added");

    private void ShowMissing_Click(object sender, RoutedEventArgs e) => _model.ShowDiffSlice("Missing");

    private void ShowChanged_Click(object sender, RoutedEventArgs e) => _model.ShowDiffSlice("Changed");

    private void ResultsGrid_Sorting(object sender, DataGridSortingEventArgs e) => _model.NoteUserSort();

    private void Flush()
    {
        List<ProgramRecord>? batch = null;
        while (_pending.TryDequeue(out var record))
        {
            batch ??= [];
            batch.Add(record);
        }

        if (batch == null)
            return;

        var selected = _model.Selected;
        var scroll = FindDescendant<ScrollViewer>(ResultsGrid);
        var offset = scroll?.VerticalOffset ?? 0;
        _model.AddLiveRecords(batch);
        if (selected != null && _model.Records.Contains(selected))
            _model.Selected = selected;
        scroll?.ScrollToVerticalOffset(offset);
    }

    private void LoadPrevious_Click(object sender, RoutedEventArgs e)
    {
        if (_model.IsScanning)
            return;
        var saved = ScanCheckpoint.Examine(ProgramFinderPaths.Resume);
        if (ShowSavedScanProblem(saved))
            return;
        var snapshot = ScanCheckpoint.TryLoad(saved);
        if (snapshot == null)
        {
            _model.ShowBanner("warning", "There is no saved scan to load.");
            _model.RefreshSavedScan();
            return;
        }

        _model.LoadSavedScan(snapshot);
    }

    private async void ResumeSaved_Click(object sender, RoutedEventArgs e)
    {
        if (!_model.CanResumeSaved || _prompting)
            return;
        var saved = ScanCheckpoint.Examine(ProgramFinderPaths.Resume);
        if (ShowSavedScanProblem(saved))
            return;
        var snapshot = ScanCheckpoint.TryLoad(saved);
        if (snapshot == null || snapshot.State.Complete)
        {
            _model.ShowBanner("warning", "There is no unfinished scan to resume.");
            _model.RefreshSavedScan();
            return;
        }

        await StartResume(snapshot);
    }

    private void PromptForLastScan()
    {
        try
        {
            PromptForLastScanCore();
        }
        catch (Exception ex)
        {
            AppLog.Write(ex);
        }
    }

    private void PromptForLastScanCore()
    {
        var saved = ScanCheckpoint.Examine(ProgramFinderPaths.Resume);
        // Said whether or not the start-up question is switched off: the files are there and cannot be used.
        if (ShowSavedScanProblem(saved, atStartUp: true))
            return;
        if (!_model.AskToLoadLastScan)
            return;
        var snapshot = ScanCheckpoint.TryLoad(saved);
        if (snapshot == null)
            return;

        var interrupted = !snapshot.State.Complete;
        var question = interrupted
            ? SavedScanText.InterruptedPrompt(snapshot.State, snapshot.Programs.Count)
            : SavedScanText.FinishedPrompt(snapshot.State, snapshot.Programs.Count);
        var dialog = new ResumePromptWindow(interrupted, question)
        {
            Owner = this
        };
        _prompting = true;
        try
        {
            dialog.ShowDialog();
        }
        finally
        {
            _prompting = false;
        }

        if (dialog.DontAskAgain)
        {
            var warning = _model.SetAskToLoadLastScan(false);
            if (!string.IsNullOrWhiteSpace(warning))
                _model.ShowBanner("warning", warning);
        }

        if (dialog.Choice == ResumePromptChoice.Resume)
            _ = StartResume(snapshot);
        else if (dialog.Choice == ResumePromptChoice.Load)
            _model.LoadSavedScan(snapshot);
    }

    private async Task StartResume(ScanCheckpointSnapshot snapshot)
    {
        if (_model.IsScanning)
            return;
        if (snapshot.State.Complete)
        {
            _model.LoadSavedScan(snapshot);
            return;
        }

        try
        {
            _checkpoint?.Dispose();
            _checkpoint = ScanCheckpoint.OpenAppending(snapshot, ProgramFinderPaths.Resume);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            _model.ShowBanner("error", "Could not resume the saved scan. " + ex.Message);
            return;
        }

        _model.BeginContinuedScan(snapshot);
        _scanTask = RunScan(_checkpoint.ToResume(), continued: true);
        await _scanTask;
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Load a scan file",
            Filter = "Program Finder scan (*.json)|*.json",
            CheckFileExists = true
        };
        if (dialog.ShowDialog() != true)
            return;
        try
        {
            var export = ScanExportWriter.Read(dialog.FileName);
            _model.LoadExport(export);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            _model.ShowBanner("error", "Could not open that scan file. " + ex.Message);
        }
    }

    private void Compare_Click(object sender, RoutedEventArgs e)
    {
        var earlierDialog = new OpenFileDialog
        {
            Title = "Choose the earlier scan file",
            Filter = "Program Finder scan (*.json)|*.json",
            CheckFileExists = true
        };
        if (earlierDialog.ShowDialog() != true)
            return;

        var laterDialog = new OpenFileDialog
        {
            Title = "Choose the later scan file",
            Filter = "Program Finder scan (*.json)|*.json",
            CheckFileExists = true
        };
        if (laterDialog.ShowDialog() != true)
            return;

        try
        {
            var earlier = ScanExportWriter.Read(earlierDialog.FileName);
            var later = ScanExportWriter.Read(laterDialog.FileName);
            _model.ShowDifference(earlier, later, Path.GetFileName(earlierDialog.FileName), Path.GetFileName(laterDialog.FileName));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            _model.ShowBanner("error", "Could not compare those scan files. " + ex.Message);
        }
    }

    private void ExportJson_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Title = "Export an AI pack",
            Filter = "Program Finder pack (*.json)|*.json",
            FileName = "program-finder-" + DateTime.Now.ToString("yyyyMMdd-HHmm") + ".json",
            AddExtension = true,
            DefaultExt = ".json"
        };
        if (dialog.ShowDialog() != true)
            return;
        try
        {
            Flush();
            var export = _model.BuildExport(_checkpoint?.LeftOutSoFar());
            if (export.Programs.Count == 0)
            {
                _model.ShowBanner("error", "Nothing matches the filter, so there is nothing to export.");
                return;
            }

            ScanExportWriter.WriteVerified(dialog.FileName, export);
            _model.Note($"Wrote {export.ProgramCount:N0} programs to {dialog.FileName}. Disk check passed.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            _model.ShowBanner("error", "Could not write the pack. " + ex.Message);
        }
    }

    private void ExportCsv_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Title = "Export a spreadsheet",
            Filter = "CSV (*.csv)|*.csv",
            FileName = "program-finder-" + DateTime.Now.ToString("yyyyMMdd-HHmm") + ".csv",
            AddExtension = true,
            DefaultExt = ".csv"
        };
        if (dialog.ShowDialog() != true)
            return;
        try
        {
            Flush();
            var programs = _model.BuildExport().Programs;
            if (programs.Count == 0)
            {
                _model.ShowBanner("error", "Nothing matches the filter, so there is nothing to export.");
                return;
            }

            ScanExportWriter.WriteCsv(dialog.FileName, programs);
            _model.Note($"Wrote {programs.Count:N0} rows to {dialog.FileName}. Header check passed.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            _model.ShowBanner("error", "Could not write the CSV. " + ex.Message);
        }
    }

    private void CopyBrief_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_model.SelectedBrief))
            return;
        CopyText(_model.SelectedBrief, "Copied the evidence card.");
    }

    private void CopyJson_Click(object sender, RoutedEventArgs e)
    {
        if (_model.Selected == null)
            return;
        var json = JsonSerializer.Serialize(_model.Selected, ScanExportWriter.JsonOptions);
        CopyText(json, "Copied this program as JSON.");
    }

    private void FlushCheckpoint()
    {
        if (_checkpoint == null)
            return;
        try
        {
            _checkpoint.UpdateElapsed(_model.ActiveElapsed, _model.PausedElapsed);
            _checkpoint.Flush();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Write(ex);
        }
    }

    private void CopyText(string text, string confirmation)
    {
        try
        {
            Clipboard.SetText(text);
            _model.Note(confirmation);
        }
        catch (Exception ex)
        {
            _model.ShowBanner("error", "Could not copy to the clipboard. " + ex.Message);
        }
    }

    private void ResultsGrid_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        var row = FindAncestor<DataGridRow>(e.OriginalSource as DependencyObject);
        _pressedRecord = row?.Item as ProgramRecord;
        if (row == null)
            return;
        row.IsSelected = true;
        row.Focus();
    }

    private void ResultsGrid_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        var pressed = _pressedRecord;
        _pressedRecord = null;

        ProgramRecord? record;
        if (e.CursorLeft < 0 && e.CursorTop < 0)
        {
            record = ResultsGrid.SelectedItem as ProgramRecord ?? _model.Selected;
        }
        else
        {
            var hit = ResultsGrid.InputHitTest(Mouse.GetPosition(ResultsGrid)) as DependencyObject;
            if (FindAncestor<DataGridColumnHeader>(hit) != null)
            {
                e.Handled = true;
                return;
            }

            var row = FindAncestor<DataGridRow>(hit);
            record = row?.Item as ProgramRecord ?? pressed;
            if (record == null)
            {
                e.Handled = true;
                return;
            }

            if (row != null)
                row.IsSelected = true;
            else
                ResultsGrid.SelectedItem = record;
        }

        if (record == null)
        {
            e.Handled = true;
            return;
        }

        var item = OpenLocationMenuItem();
        if (item == null)
            return;
        item.Tag = record;
        item.IsEnabled = CanOpenFileLocation(record);
    }

    private void OpenFileLocation_Click(object sender, RoutedEventArgs e)
    {
        var record = (sender as MenuItem)?.Tag as ProgramRecord
            ?? ResultsGrid.SelectedItem as ProgramRecord
            ?? _model.Selected;
        OpenFileLocation(record);
    }

    private void OpenFileLocation(ProgramRecord? record)
    {
        if (record == null || !CanOpenFileLocation(record))
        {
            _model.ShowBanner("error", "This result has no file path to open.");
            return;
        }

        var path = record.FullPath.Trim();
        var explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        if (!File.Exists(explorer))
            explorer = "explorer.exe";
        try
        {
            // explorer /select highlights the file. It does not launch or install it.
            Process.Start(new ProcessStartInfo
            {
                FileName = explorer,
                Arguments = "/select,\"" + path + "\"",
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            AppLog.Write(ex);
            _model.ShowBanner("error", "Could not open the file location. " + ex.Message);
        }
    }

    private static bool CanOpenFileLocation(ProgramRecord record)
    {
        var path = record.FullPath?.Trim();
        return !string.IsNullOrEmpty(path)
            && Path.IsPathRooted(path)
            && path.IndexOf('"') < 0
            && path.IndexOf('\r') < 0
            && path.IndexOf('\n') < 0;
    }

    private MenuItem? OpenLocationMenuItem()
    {
        var menu = ResultsGrid.ContextMenu;
        if (menu == null || menu.Items.Count == 0)
            return null;
        return menu.Items[0] as MenuItem;
    }

    private static T? FindDescendant<T>(DependencyObject current) where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(current);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(current, i);
            if (child is T match)
                return match;
            var nested = FindDescendant<T>(child);
            if (nested != null)
                return nested;
        }

        return null;
    }

    private static T? FindAncestor<T>(DependencyObject? current) where T : DependencyObject
    {
        while (current != null)
        {
            if (current is T match)
                return match;
            current = current is Visual
                ? VisualTreeHelper.GetParent(current)
                : LogicalTreeHelper.GetParent(current);
        }

        return null;
    }
}
