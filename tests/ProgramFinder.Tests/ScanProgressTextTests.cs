using ProgramFinder.Core;

namespace ProgramFinder.Tests;

public class ScanProgressTextTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 21, 8, 0, 0, TimeSpan.FromHours(10));

    [Fact]
    public void Clock_does_not_advance_while_paused()
    {
        var clock = new ScanClock();
        clock.Start(Start);
        clock.Pause(Start.AddSeconds(30));

        Assert.True(clock.IsPaused);
        Assert.Equal(TimeSpan.FromSeconds(30), clock.Active(Start.AddSeconds(30)));
        Assert.Equal(TimeSpan.FromSeconds(30), clock.Active(Start.AddMinutes(10)));
        Assert.Equal(TimeSpan.FromSeconds(570), clock.Paused(Start.AddMinutes(10)));

        clock.Resume(Start.AddMinutes(10));
        Assert.False(clock.IsPaused);
        Assert.Equal(TimeSpan.FromSeconds(45), clock.Active(Start.AddMinutes(10).AddSeconds(15)));
        Assert.Equal(TimeSpan.FromSeconds(570), clock.Paused(Start.AddMinutes(11)));
    }

    [Fact]
    public void Clock_carries_time_from_an_earlier_session_and_stops_cleanly()
    {
        var clock = new ScanClock();
        clock.Start(Start, TimeSpan.FromMinutes(12));
        Assert.Equal(TimeSpan.FromMinutes(12), clock.Active(Start));
        Assert.Equal(TimeSpan.FromMinutes(13), clock.Active(Start.AddMinutes(1)));

        clock.Pause(Start.AddMinutes(2));
        clock.Stop(Start.AddMinutes(5));
        Assert.False(clock.IsRunning);
        Assert.False(clock.IsPaused);
        Assert.Equal(TimeSpan.FromMinutes(14), clock.Active(Start.AddHours(3)));
        Assert.Equal(TimeSpan.FromMinutes(3), clock.Paused(Start.AddHours(3)));

        clock.Load(TimeSpan.FromMinutes(7));
        Assert.Equal(TimeSpan.FromMinutes(7), clock.Active(Start.AddHours(4)));
        Assert.Equal(TimeSpan.Zero, clock.Paused(Start.AddHours(4)));
    }

    [Fact]
    public void Estimate_is_hidden_until_there_is_enough_time_and_enough_work()
    {
        var eta = new ScanEta();
        Assert.Null(eta.Observe("Reading", TimeSpan.Zero, 0, 1000, 20));
        // Plenty of files, too little time.
        Assert.Null(eta.Observe("Reading", TimeSpan.FromSeconds(10), 200, 1000, 20));
        Assert.Null(eta.Remaining);

        var slow = new ScanEta();
        slow.Observe("Reading", TimeSpan.Zero, 0, 1000, 20);
        // Plenty of time, too few files.
        Assert.Null(slow.Observe("Reading", TimeSpan.FromSeconds(60), 19, 1000, 20));

        var ready = eta.Observe("Reading", TimeSpan.FromSeconds(20), 400, 1000, 20);
        Assert.NotNull(ready);
        Assert.InRange(ready.Value.TotalSeconds, 29, 31);
    }

    [Fact]
    public void Estimate_is_null_when_nothing_sensible_can_be_worked_out()
    {
        var eta = new ScanEta();
        Assert.Null(eta.Observe("Reading", TimeSpan.Zero, 0, 0, 20));
        Assert.Null(eta.Observe("Reading", TimeSpan.FromMinutes(5), 0, 0, 20));

        var stalled = new ScanEta();
        stalled.Observe("Reading", TimeSpan.Zero, 0, 1000, 20);
        Assert.Null(stalled.Observe("Reading", TimeSpan.FromMinutes(5), 0, 1000, 20));
        Assert.Null(ScanEta.Describe(null));
    }

    [Fact]
    public void Estimate_does_not_jump_when_the_scan_stalls_for_a_few_seconds()
    {
        var eta = new ScanEta();
        TimeSpan? before = null;
        for (var second = 0; second <= 60; second++)
            before = eta.Observe("Reading", TimeSpan.FromSeconds(second), second * 10, 6000, 20);
        Assert.NotNull(before);
        Assert.InRange(before.Value.TotalSeconds, 530, 550);

        TimeSpan? after = null;
        for (var second = 61; second <= 65; second++)
            after = eta.Observe("Reading", TimeSpan.FromSeconds(second), 600, 6000, 20);
        Assert.NotNull(after);
        Assert.InRange(after.Value.TotalSeconds, before.Value.TotalSeconds * 0.85, before.Value.TotalSeconds * 1.15);
    }

    [Fact]
    public void Estimate_counts_only_work_done_in_this_session_and_starts_again_for_a_new_step()
    {
        var eta = new ScanEta();
        // A resumed scan: 5,000 of 6,000 files were read in an earlier session.
        eta.Observe("Reading", TimeSpan.FromMinutes(40), 5000, 6000, 20);
        var left = eta.Observe("Reading", TimeSpan.FromMinutes(40).Add(TimeSpan.FromSeconds(20)), 5200, 6000, 20);
        Assert.NotNull(left);
        Assert.InRange(left.Value.TotalSeconds, 79, 81);

        Assert.Null(eta.Observe("Enumerating", TimeSpan.FromMinutes(41), 3, 40, 3));
    }

    [Theory]
    [InlineData(20, "less than a minute")]
    [InlineData(70, "about 1 minute")]
    [InlineData(400, "about 7 minutes")]
    [InlineData(1500, "about 25 minutes")]
    [InlineData(1560, "about 25 minutes")]
    [InlineData(3600, "about 1 hour")]
    [InlineData(8400, "about 2 hours 20 minutes")]
    [InlineData(200000, "more than a day")]
    public void Estimate_is_worded_in_round_figures(int seconds, string expected) =>
        Assert.Equal(expected, ScanEta.Describe(TimeSpan.FromSeconds(seconds)));

    [Fact]
    public void Long_paths_are_cut_in_the_middle_and_never_pass_the_limit()
    {
        const string path = @"Z:\BNE\Programs\installfiles\Autodesk\Revit 2025\Content\Libraries\Australia\Structural Framing\Steel\x64";
        var text = PathText.ShortenMiddle(path, 60);

        Assert.True(text.Length <= 60, text);
        Assert.StartsWith(@"Z:\BNE\", text);
        Assert.EndsWith(@"\Steel\x64", text);
        Assert.Contains("…", text);
        Assert.Equal(@"Z:\BNE\Programs", PathText.ShortenMiddle(@"Z:\BNE\Programs", 60));
        Assert.Equal("", PathText.ShortenMiddle(null, 60));

        var unbroken = new string('a', 300);
        Assert.Equal(40, PathText.ShortenMiddle(unbroken, 40).Length);
    }

    [Fact]
    public void Folders_line_shows_finished_out_of_total_in_both_steps()
    {
        var listing = new ScanProgress
        {
            Phase = "Enumerating",
            TopLevelFolderCount = 40,
            TopLevelFoldersListed = 12,
            TopLevelFoldersFinished = 2
        };
        Assert.Equal(
            "2 of 40 top level folders finished · Step 1 of 2: listing files (12 of 40 folders listed)",
            ScanProgressBoard.FoldersLine(listing));

        var reading = new ScanProgress
        {
            Phase = "Reading",
            TopLevelFolderCount = 40,
            TopLevelFoldersListed = 40,
            TopLevelFoldersFinished = 12,
            Read = 1204,
            Total = 9800
        };
        Assert.Equal(
            "12 of 40 top level folders finished · Step 2 of 2: reading version info (1,204 of 9,800 files)",
            ScanProgressBoard.FoldersLine(reading));

        Assert.Equal("1 of 1 top level folder finished", ScanProgressBoard.FinishedLine(1, 1));
        Assert.Equal("40 of 40 top level folders finished", ScanProgressBoard.FinishedLine(41, 40));
        Assert.Equal("", ScanProgressBoard.FoldersLine(new ScanProgress { Phase = "Listing", TopLevelFolderCount = 7 }));
        Assert.Equal(
            "Checking 12 of 40 top level folders",
            ScanProgressBoard.FoldersLine(new ScanProgress
            {
                Phase = "Checking",
                TopLevelFolderCount = 40,
                TopLevelFoldersChecked = 12,
                TopLevelFoldersToCheck = 40
            }));
        Assert.Equal(
            ScanProgressBoard.EstimateAfterCheckText,
            new ScanProgressBoard().Update(
                new ScanProgress { Phase = "Checking", TopLevelFolderCount = 40, TopLevelFoldersToCheck = 40 },
                TimeSpan.FromSeconds(20),
                paused: false).Remaining);
    }

    [Fact]
    public void A_root_with_no_subfolders_never_shows_zero_of_zero()
    {
        var filesOnly = new ScanProgress { Phase = "Reading", TopLevelFolderCount = 0, Read = 12, Total = 30 };
        Assert.Equal("Step 2 of 2: reading version info (12 of 30 files)", ScanProgressBoard.FoldersLine(filesOnly));

        var oneFile = new ScanProgress { Phase = "Reading", TopLevelFolderCount = 0, Read = 0, Total = 1 };
        Assert.Equal("Step 2 of 2: reading version info (0 of 1 file)", ScanProgressBoard.FoldersLine(oneFile));

        var empty = new ScanProgress { Phase = "Finished", TopLevelFolderCount = 0 };
        Assert.Equal("", ScanProgressBoard.FoldersLine(empty));
        Assert.Equal("", ScanProgressBoard.FinishedLine(0, 0));

        var board = new ScanProgressBoard();
        foreach (var progress in new[] { filesOnly, oneFile, empty, new ScanProgress { Phase = "Enumerating" } })
        {
            var lines = board.Update(progress, TimeSpan.FromMinutes(5), paused: false);
            Assert.DoesNotContain("0 of 0", lines.Folders);
            Assert.DoesNotContain("NaN", lines.Remaining);
        }
    }

    [Fact]
    public void Current_folder_line_marks_files_that_sit_directly_in_the_root()
    {
        var inRoot = new ScanProgress
        {
            Phase = "Reading",
            TopLevelFolderCount = 40,
            CurrentFolderPath = @"Z:\BNE\Programs\installfiles",
            CurrentFolderIsRoot = true
        };
        Assert.Equal(@"Scanning now: Z:\BNE\Programs\installfiles (files directly in this folder)", ScanProgressBoard.CurrentFolderLine(inRoot));

        var deep = new ScanProgress
        {
            Phase = "Enumerating",
            TopLevelFolderCount = 40,
            CurrentFolderPath = @"Z:\BNE\Programs\installfiles\" + string.Join('\\', Enumerable.Repeat("A long folder name", 12))
        };
        var line = ScanProgressBoard.CurrentFolderLine(deep);
        Assert.StartsWith(@"Scanning now: Z:\BNE\", line);
        Assert.True(line.Length <= "Scanning now: ".Length + ScanProgressBoard.CurrentFolderLength, line);

        Assert.Equal("", ScanProgressBoard.CurrentFolderLine(new ScanProgress { Phase = "Finished", CurrentFolderPath = @"Z:\x" }));
    }

    [Fact]
    public void Unreadable_line_counts_folders_and_reads_as_running_or_final()
    {
        Assert.Equal("No folders have been unreadable so far", ScanProgressBoard.UnreadableLine(0, running: true));
        Assert.Equal("1 folder could not be read so far", ScanProgressBoard.UnreadableLine(1, running: true));
        Assert.Equal("1,203 folders could not be read so far", ScanProgressBoard.UnreadableLine(1203, running: true));
        Assert.Equal("", ScanProgressBoard.UnreadableLine(0, running: false));
        Assert.Equal("3 folders could not be read", ScanProgressBoard.UnreadableLine(3, running: false));
    }

    [Fact]
    public void Board_hides_the_estimate_at_first_then_freezes_it_while_paused()
    {
        var board = new ScanProgressBoard();
        ScanProgress At(int read) => new()
        {
            Phase = "Reading",
            TopLevelFolderCount = 40,
            TopLevelFoldersListed = 40,
            TopLevelFoldersFinished = read / 250,
            Read = read,
            Total = 9800,
            UnreadableCount = 3
        };

        var first = board.Update(At(0), TimeSpan.Zero, paused: false);
        Assert.Equal(ScanProgressBoard.EstimatingText, first.Remaining);
        Assert.Equal("3 folders could not be read so far", first.Unreadable);

        ScanProgressLines lines = first;
        for (var second = 1; second <= 120; second++)
            lines = board.Update(At(second * 5), TimeSpan.FromSeconds(second), paused: false);
        Assert.Equal("About 30 minutes remaining", lines.Remaining);

        // Paused: the clock has stopped at 120 s. Files already being read still finish.
        var paused = board.Update(At(640), TimeSpan.FromSeconds(120), paused: true);
        Assert.Equal(lines.Remaining, paused.Remaining);
        Assert.Contains("640 of 9,800 files", paused.Folders);

        var done = board.Update(new ScanProgress { Phase = "Finished", TopLevelFolderCount = 40, TopLevelFoldersFinished = 40 }, TimeSpan.FromSeconds(130), paused: false);
        Assert.Equal("", done.Remaining);
        Assert.Equal("", done.CurrentFolder);
        Assert.Equal("40 of 40 top level folders finished", done.Folders);
    }

    [Fact]
    public void Listing_step_estimate_says_it_covers_listing_only()
    {
        var board = new ScanProgressBoard();
        ScanProgressLines lines = new();
        for (var second = 0; second <= 60; second++)
        {
            lines = board.Update(new ScanProgress
            {
                Phase = "Enumerating",
                TopLevelFolderCount = 40,
                TopLevelFoldersListed = second / 10
            }, TimeSpan.FromSeconds(second), paused: false);
        }

        Assert.Equal("About 6 minutes to finish listing files. Reading time is not known yet", lines.Remaining);
    }

    [Fact]
    public void Saved_scan_counts_folders_already_finished()
    {
        var state = new ScanCheckpointState
        {
            CensusKnown = true,
            TopLevelFolderCount = 5,
            CompletedFolderPaths = [@"Z:\root\Alpha", @"Z:\root\Beta"],
            Folders =
            [
                new ScanCheckpointFolder { Path = @"Z:\root\alpha", IsTopLevel = true, EnumerationComplete = true, ReadComplete = true, Files = [@"Z:\root\alpha\a.exe"] },
                new ScanCheckpointFolder { Path = @"Z:\root\Gamma", IsTopLevel = true, EnumerationComplete = true },
                new ScanCheckpointFolder { Path = @"Z:\root\Delta", IsTopLevel = true, EnumerationComplete = true, Files = [@"Z:\root\Delta\d.exe"] },
                new ScanCheckpointFolder { Path = @"Z:\root", IsRootFiles = true, EnumerationComplete = true, ReadComplete = true }
            ]
        };

        Assert.Equal(3, ScanProgressBoard.FinishedInSavedScan(state));
        Assert.Equal("3 of 5 top level folders finished", ScanProgressBoard.FinishedLine(ScanProgressBoard.FinishedInSavedScan(state), state.TopLevelFolderCount));
    }
}
