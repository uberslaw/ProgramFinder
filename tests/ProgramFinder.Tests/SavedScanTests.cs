using System.Text;
using ProgramFinder.Core;

namespace ProgramFinder.Tests;

public class SavedScanTests
{
    public static TheoryData<string> EveryFixture =>
    [
        "906-step1-kill", "906-step1-cancel", "906-step2-kill",
        "6024-step1-cancel", "6024-step1-close", "6024-step2-cancel", "6024-step2-close",
        "f5c-step1-cancel", "f5c-step2-kill"
    ];

    public static TheoryData<string> InflatedFixtures => ["906-step1-cancel", "6024-step1-cancel", "f5c-step1-cancel"];

    [Theory]
    [MemberData(nameof(EveryFixture))]
    public async Task A_saved_scan_from_an_earlier_build_resumes_to_what_a_full_scan_finds(string name)
    {
        using var fixture = SavedScanFixture.Open(name);
        var full = await fixture.FullScan();
        var expected = Paths(full.Programs);
        Assert.Equal(17, expected.Count);

        var resumed = await fixture.Resume();

        Assert.False(resumed.Result.Cancelled);
        var saved = new HashSet<string>(resumed.Before.Programs.Select(record => record.FullPath), StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain(resumed.ReadNow, record => saved.Contains(record.FullPath));
        Assert.Equal(expected, Paths(resumed.Rows));
        Assert.Equal(expected.Count - saved.Count, resumed.ReadNow.Count);

        Assert.True(resumed.After.State.Complete);
        Assert.Equal(expected, Paths(resumed.After.Programs));
        Assert.Equal(expected.Count, File.ReadAllLines(fixture.ProgramsPath).Count(line => line.Trim().Length > 0));
        Assert.False(File.Exists(fixture.TempStatePath));

        // A file read before the stop still has what the earlier build read from the real program.
        // Read again here, it would have nothing: the stand-in files carry no version details.
        foreach (var before in resumed.Before.Programs)
        {
            var after = resumed.After.Programs.Single(record => Same(record.FullPath, before.FullPath));
            Assert.False(string.IsNullOrWhiteSpace(before.ProductName));
            Assert.Equal(before.ProductName, after.ProductName);
            Assert.Equal(before.BestVersion, after.BestVersion);
            Assert.Equal(full.Programs.Single(record => Same(record.FullPath, before.FullPath)).RelativePath, after.RelativePath);
        }

        AssertTotals(full, resumed.Result.TopLevelFolderCount, resumed.Result.SubfolderCount, resumed.Result.ExeCount, resumed.Result.MsiCount);
        var state = resumed.After.State;
        AssertTotals(full, state.TopLevelFolderCount, state.SubfolderCount, state.ExeCount, state.MsiCount);
        Assert.Equal(full.TopLevelFolderCount, resumed.Result.TopLevelFoldersFinished);
        Assert.Equal(full.SkippedEntries.Count, resumed.Result.SkippedEntries.Count);
        Assert.Equal(full.DiscoveryErrors.Count, resumed.Result.DiscoveryErrors.Count);

        var last = resumed.Updates[^1];
        Assert.Equal("Finished", last.Phase);
        Assert.Equal(expected.Count, last.Read);
        Assert.Equal(expected.Count, last.Total);
        Assert.Equal(full.SubfolderCount, last.SubfolderCount);
    }

    [Theory]
    [InlineData("906-step2-kill")]
    [InlineData("6024-step2-cancel")]
    [InlineData("6024-step2-close")]
    [InlineData("f5c-step2-kill")]
    public async Task A_scan_stopped_in_step_2_carries_on_from_the_files_already_read(string name)
    {
        using var fixture = SavedScanFixture.Open(name);
        var resumed = await fixture.Resume();

        var saved = resumed.Before.Programs.Count;
        Assert.InRange(saved, 1, 16);
        var firstRead = resumed.Updates.First(update => update.Phase == "Reading");
        Assert.Equal(17, firstRead.Total);
        Assert.True(firstRead.Read >= saved, $"Step 2 started at {firstRead.Read} with {saved} files saved.");
        Assert.DoesNotContain(resumed.Updates, update => update.Phase == "Reading" && update.Read < saved);
        // Nothing was listed again: every top level folder came from the saved state.
        Assert.DoesNotContain(resumed.Updates, update => update.Phase == "Enumerating" && update.ActivityLine.Contains("Searching top level folder", StringComparison.Ordinal));
    }

    [Theory]
    [MemberData(nameof(InflatedFixtures))]
    public void Totals_that_counted_a_half_listed_folder_are_put_right_when_the_saved_scan_loads(string name)
    {
        using var fixture = SavedScanFixture.Open(name);
        var raw = File.ReadAllText(fixture.StatePath);

        var saved = ScanCheckpoint.Examine(fixture.Store);

        Assert.Equal(SavedScanStatus.Ready, saved.Status);
        var state = saved.State!;
        var listed = state.Folders.Where(folder => folder.EnumerationComplete).ToList();
        // The file on disk says more than its own folder entries add up to.
        Assert.DoesNotContain($"\"subfolderCount\": {listed.Sum(folder => folder.Subfolders)},", raw, StringComparison.Ordinal);
        Assert.DoesNotContain($"\"exeCount\": {listed.Sum(folder => folder.Exe)},", raw, StringComparison.Ordinal);
        Assert.Equal(listed.Sum(folder => folder.Subfolders), state.SubfolderCount);
        Assert.Equal(listed.Sum(folder => folder.Exe), state.ExeCount);
        Assert.Equal(listed.Sum(folder => folder.Msi), state.MsiCount);
        Assert.Equal(6, state.TopLevelFolderCount);
    }

    [Fact]
    public async Task Cancel_in_step_1_saves_only_the_folders_that_were_listed_in_full()
    {
        using var fixture = SavedScanFixture.Open();
        var full = await fixture.FullScan();
        using var cancel = new CancellationTokenSource();
        var stoppedAt = "";
        var checkpoint = new ScanCheckpoint(fixture.Store);
        var result = await new SoftwareFileScanner().ScanAsync(
            new ScanRequest { RootPath = fixture.Root, ReadSignatures = false, MaxDegreeOfParallelism = 2, ListingDegreeOfParallelism = 1 },
            new InlineProgress(update =>
            {
                if (update.Phase is not ("Listing" or "Enumerating") || cancel.IsCancellationRequested)
                    return;
                // Longer than the scanner's pace, so no report is held back and the stop lands mid folder.
                Thread.Sleep(120);
                if (update.Phase == "Enumerating" && update.SubfolderCount >= 6)
                {
                    stoppedAt = update.ActivityLine;
                    cancel.Cancel();
                }
            }),
            onRecord: null,
            cancel.Token,
            checkpoint: checkpoint);
        checkpoint.Flush();
        checkpoint.Dispose();

        Assert.True(result.Cancelled);
        Assert.Contains("C3 Vendor Three", stoppedAt, StringComparison.Ordinal);
        var saved = ScanCheckpoint.TryLoad(fixture.Store);
        Assert.NotNull(saved);
        Assert.False(saved.State.Complete);
        // C3 was cut short, but what had already been listed in it is kept.
        Assert.True(saved.State.SubfolderCount >= 5);
        Assert.True(saved.State.ExeCount >= 6);
        Assert.Equal(saved.State.SubfolderCount, result.SubfolderCount);
        Assert.Equal(saved.State.ExeCount, result.ExeCount);
        Assert.Equal(2, SavedScanText.ListedTopLevelFolders(saved.State));
        Assert.Equal(
            $"A scan of {fixture.Root} was interrupted. It stopped in step 1 of 2, listing files. 2 of 6 top level folders are already listed and no files have been read yet. Resume it?",
            SavedScanText.InterruptedPrompt(saved.State, saved.Programs.Count));

        var resumed = await fixture.Resume();
        Assert.Equal(Paths(full.Programs), Paths(resumed.Rows));
        AssertTotals(full, resumed.Result.TopLevelFolderCount, resumed.Result.SubfolderCount, resumed.Result.ExeCount, resumed.Result.MsiCount);
    }

    [Fact]
    public async Task Cancel_while_the_top_level_folders_are_being_counted_saves_no_count()
    {
        using var fixture = SavedScanFixture.Open();
        var full = await fixture.FullScan();
        using var cancel = new CancellationTokenSource();
        var checkpoint = new ScanCheckpoint(fixture.Store);
        var result = await new SoftwareFileScanner().ScanAsync(
            new ScanRequest { RootPath = fixture.Root, ReadSignatures = false, MaxDegreeOfParallelism = 2, ListingDegreeOfParallelism = 1 },
            new InlineProgress(update =>
            {
                if (update.Phase == "Listing" && update.TopLevelFolderCount >= 1)
                    cancel.Cancel();
            }),
            onRecord: null,
            cancel.Token,
            checkpoint: checkpoint);
        checkpoint.Flush();
        checkpoint.Dispose();

        Assert.True(result.Cancelled);
        var saved = ScanCheckpoint.TryLoad(fixture.Store);
        Assert.NotNull(saved);
        Assert.False(saved.State.CensusKnown);
        Assert.Equal(0, saved.State.TopLevelFolderCount);
        Assert.Equal(0, saved.State.ExeCount);
        Assert.Equal(
            $"A scan of {fixture.Root} was interrupted. It stopped before the top level folders had been counted, so nothing has been read yet. Resume it?",
            SavedScanText.InterruptedPrompt(saved.State, saved.Programs.Count));

        var resumed = await fixture.Resume();
        Assert.Equal(Paths(full.Programs), Paths(resumed.Rows));
        AssertTotals(full, resumed.Result.TopLevelFolderCount, resumed.Result.SubfolderCount, resumed.Result.ExeCount, resumed.Result.MsiCount);
    }

    [Fact]
    public async Task A_record_cut_short_by_a_crash_does_not_cost_the_record_written_after_it()
    {
        using var fixture = SavedScanFixture.Open("6024-step2-close");
        var whole = ScanCheckpoint.TryLoad(fixture.Store)!.Programs;
        var bytes = File.ReadAllBytes(fixture.ProgramsPath);
        File.WriteAllBytes(fixture.ProgramsPath, bytes[..^300]);

        var torn = ScanCheckpoint.TryLoad(fixture.Store);
        Assert.NotNull(torn);
        Assert.Equal(whole.Count - 1, torn.Programs.Count);
        var lost = whole[^1].FullPath;
        Assert.DoesNotContain(torn.Programs, record => Same(record.FullPath, lost));

        var resumed = await fixture.Resume();

        // The file whose record was cut short is read again. Every other saved file is not.
        Assert.Contains(resumed.ReadNow, record => Same(record.FullPath, lost));
        Assert.Equal(17 - (whole.Count - 1), resumed.ReadNow.Count);
        Assert.True(resumed.After.State.Complete);
        Assert.Equal(17, resumed.After.Programs.Count);
        Assert.Equal(17, Paths(resumed.After.Programs).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        // The cut record stays where it was, closed off on a line of its own. Nothing was removed.
        var lines = File.ReadAllLines(fixture.ProgramsPath).Where(line => line.Trim().Length > 0).ToList();
        Assert.Equal(18, lines.Count);
        Assert.Equal(17, lines.Count(line => line.TrimEnd().EndsWith('}')));
        Assert.StartsWith(Encoding.UTF8.GetString(bytes[..^300]), File.ReadAllText(fixture.ProgramsPath), StringComparison.Ordinal);
    }

    [Fact]
    public void A_record_that_an_earlier_build_wrote_onto_the_end_of_a_cut_one_is_still_loaded()
    {
        using var fixture = SavedScanFixture.Open("6024-step2-close");
        var lines = File.ReadAllLines(fixture.ProgramsPath).Where(line => line.Trim().Length > 0).ToList();
        var count = lines.Count;
        // What 6024dad left behind: the cut record, and the next record on the same line.
        var glued = lines[^2][..(lines[^2].Length / 2)] + lines[^1];
        File.WriteAllText(fixture.ProgramsPath, string.Join("\r\n", lines.Take(count - 2).Append(glued)) + "\r\n");

        var loaded = ScanCheckpoint.TryLoad(fixture.Store);

        Assert.NotNull(loaded);
        Assert.Equal(count - 1, loaded.Programs.Count);
        Assert.False(string.IsNullOrWhiteSpace(loaded.Programs[^1].ProductName));

        // A line that is only a cut record is still skipped.
        File.WriteAllText(fixture.ProgramsPath, string.Join("\r\n", lines.Take(count - 1)) + "\r\n" + lines[^1][..(lines[^1].Length / 2)]);
        Assert.Equal(count - 1, ScanCheckpoint.TryLoad(fixture.Store)!.Programs.Count);
    }

    [Fact]
    public async Task A_state_file_left_half_written_beside_a_good_one_is_ignored_and_cleared()
    {
        using var fixture = SavedScanFixture.Open("906-step2-kill");
        var good = File.ReadAllText(fixture.StatePath);
        File.WriteAllText(fixture.TempStatePath, good[..(good.Length / 2)]);

        var saved = ScanCheckpoint.Examine(fixture.Store);
        Assert.Equal(SavedScanStatus.Ready, saved.Status);
        Assert.False(saved.StateFromTemp);

        var resumed = await fixture.Resume();
        Assert.True(resumed.After.State.Complete);
        Assert.Equal(17, resumed.After.Programs.Count);
        Assert.False(File.Exists(fixture.TempStatePath));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_complete_temporary_state_file_is_used_when_the_state_file_is_missing_or_damaged(bool damaged)
    {
        using var fixture = SavedScanFixture.Open("6024-step2-close");
        var full = await fixture.FullScan();
        var good = File.ReadAllText(fixture.StatePath);
        File.WriteAllText(fixture.TempStatePath, good);
        if (damaged)
            File.WriteAllText(fixture.StatePath, good[..(good.Length / 3)]);
        else
            File.Delete(fixture.StatePath);

        var saved = ScanCheckpoint.Examine(fixture.Store);
        Assert.Equal(SavedScanStatus.Ready, saved.Status);
        Assert.True(saved.StateFromTemp);
        Assert.True(saved.IsUnfinished);
        Assert.Null(SavedScanText.Problem(saved));
        // Looking does not change anything.
        Assert.True(File.Exists(fixture.TempStatePath));
        Assert.Equal(!damaged, !File.Exists(fixture.StatePath));

        var snapshot = ScanCheckpoint.TryLoad(saved);
        Assert.NotNull(snapshot);
        Assert.Equal(9, snapshot.Programs.Count);
        ScanCheckpoint.OpenAppending(snapshot, fixture.Store).Dispose();
        Assert.False(File.Exists(fixture.TempStatePath));
        Assert.False(ScanCheckpoint.Examine(fixture.Store).StateFromTemp);

        var resumed = await fixture.Resume();
        Assert.Equal(9, resumed.Before.Programs.Count);
        Assert.Equal(Paths(full.Programs), Paths(resumed.Rows));
    }

    [Theory]
    [InlineData("none")]
    [InlineData("torn")]
    public async Task A_damaged_saved_scan_is_reported_left_in_place_and_moved_aside_by_a_new_scan(string temp)
    {
        using var fixture = SavedScanFixture.Open("6024-step2-close");
        var good = File.ReadAllText(fixture.StatePath);
        File.WriteAllText(fixture.StatePath, good[..(good.Length / 2)]);
        if (temp == "torn")
            File.WriteAllText(fixture.TempStatePath, good[..(good.Length / 4)]);
        var stateBytes = File.ReadAllBytes(fixture.StatePath);
        var programBytes = File.ReadAllBytes(fixture.ProgramsPath);

        var saved = ScanCheckpoint.Examine(fixture.Store);

        Assert.Equal(SavedScanStatus.Unreadable, saved.Status);
        Assert.False(saved.IsUnfinished);
        Assert.Null(ScanCheckpoint.TryLoad(saved));
        Assert.Null(ScanCheckpoint.TryLoad(fixture.Store));
        Assert.Null(ScanCheckpoint.TryReadState(fixture.Store));
        Assert.Equal(stateBytes, File.ReadAllBytes(fixture.StatePath));
        Assert.Equal(programBytes, File.ReadAllBytes(fixture.ProgramsPath));
        Assert.Equal(temp == "torn", File.Exists(fixture.TempStatePath));

        var problem = SavedScanText.Problem(saved);
        Assert.Equal(
            "The saved scan on this PC could not be read, so it cannot be loaded or resumed. "
            + $"Its files have been left as they are, in {fixture.Store}. A new scan does not write over them. "
            + "It first moves them into a new folder there, with a name that starts with set-aside and ends with the date and time.",
            problem);
        var check = SavedScanText.BeforeNewScan(saved, 0);
        Assert.True(check.NeedsConfirmation);
        Assert.False(check.CanResumeInstead);
        Assert.Equal(problem + " Start a new scan now?", check.Message);

        var checkpoint = new ScanCheckpoint(fixture.Store);
        var result = await new SoftwareFileScanner().ScanAsync(
            new ScanRequest { RootPath = fixture.Root, ReadSignatures = false, MaxDegreeOfParallelism = 2, ListingDegreeOfParallelism = 1 },
            progress: null,
            onRecord: null,
            CancellationToken.None,
            checkpoint: checkpoint);
        checkpoint.Flush();
        checkpoint.Dispose();

        Assert.Equal(17, result.Programs.Count);
        var aside = checkpoint.SetAsideFolder;
        Assert.NotNull(aside);
        Assert.Equal(fixture.Store, Path.GetDirectoryName(aside));
        Assert.StartsWith(ScanCheckpoint.SetAsidePrefix, Path.GetFileName(aside), StringComparison.Ordinal);
        Assert.Equal(stateBytes, File.ReadAllBytes(Path.Combine(aside, ScanCheckpoint.LegacyStateFileName)));
        Assert.Equal(programBytes, File.ReadAllBytes(Path.Combine(aside, ScanCheckpoint.LegacyProgramsFileName)));
        Assert.Equal(temp == "torn", File.Exists(Path.Combine(aside, ScanCheckpoint.LegacyStateFileName + ".tmp")));
        Assert.Equal($"The saved scan files that could not be read were moved to {aside}. Nothing was deleted.", SavedScanText.SetAsideNote(aside));

        var after = ScanCheckpoint.Examine(fixture.Store);
        Assert.Equal(SavedScanStatus.Ready, after.Status);
        Assert.True(after.State!.Complete);
        Assert.Equal(17, ScanCheckpoint.TryLoad(after)!.Programs.Count);
    }

    [Fact]
    public void Records_with_no_state_file_are_reported_and_an_empty_folder_is_not()
    {
        using var fixture = SavedScanFixture.Open("6024-step2-close");
        File.Delete(fixture.StatePath);
        Assert.Equal(SavedScanStatus.Unreadable, ScanCheckpoint.Examine(fixture.Store).Status);

        File.WriteAllText(fixture.ProgramsPath, "");
        var empty = ScanCheckpoint.Examine(fixture.Store);
        Assert.Equal(SavedScanStatus.None, empty.Status);
        Assert.Null(SavedScanText.Problem(empty));
        Assert.False(SavedScanText.BeforeNewScan(empty, 0).NeedsConfirmation);

        File.Delete(fixture.ProgramsPath);
        Assert.Equal(SavedScanStatus.None, ScanCheckpoint.Examine(fixture.Store).Status);
        Assert.Equal(SavedScanStatus.None, ScanCheckpoint.Examine(Path.Combine(fixture.Store, "missing")).Status);
        Assert.Null(ScanCheckpoint.SetAside(fixture.Store, DateTimeOffset.Now));
    }

    [Fact]
    public void Moving_saved_files_aside_twice_in_one_second_keeps_both_sets()
    {
        using var fixture = SavedScanFixture.Open("6024-step2-close");
        var now = new DateTimeOffset(2026, 12, 22, 9, 30, 15, TimeSpan.FromHours(10));
        var stamp = now.ToLocalTime().ToString("yyyyMMdd-HHmmss");

        var first = ScanCheckpoint.SetAside(fixture.Store, now);
        File.WriteAllText(fixture.StatePath, "{");
        var second = ScanCheckpoint.SetAside(fixture.Store, now);

        Assert.Equal(Path.Combine(fixture.Store, "set-aside-" + stamp), first);
        Assert.Equal(Path.Combine(fixture.Store, "set-aside-" + stamp + "-2"), second);
        Assert.True(File.Exists(Path.Combine(first!, ScanCheckpoint.LegacyProgramsFileName)));
        Assert.Equal("{", File.ReadAllText(Path.Combine(second!, ScanCheckpoint.LegacyStateFileName)));
        Assert.Empty(Directory.GetFiles(fixture.Store));
    }

    [Fact]
    public async Task A_saved_scan_in_a_newer_format_is_refused_left_in_place_and_moved_aside_by_a_new_scan()
    {
        using var fixture = SavedScanFixture.Open("f5c-step2-kill");
        var text = File.ReadAllText(fixture.StatePath);
        Assert.Contains("\"schemaVersion\": 1,", text, StringComparison.Ordinal);
        // A later format may hold things this version has no place for.
        File.WriteAllText(fixture.StatePath, text.Replace("\"schemaVersion\": 1,", "\"schemaVersion\": 3,\r\n  \"folders\": \"in another shape\",", StringComparison.Ordinal));
        var stateBytes = File.ReadAllBytes(fixture.StatePath);
        var programBytes = File.ReadAllBytes(fixture.ProgramsPath);

        var saved = ScanCheckpoint.Examine(fixture.Store);

        Assert.Equal(SavedScanStatus.Newer, saved.Status);
        Assert.Equal(3, saved.SchemaVersion);
        Assert.False(saved.IsUnfinished);
        Assert.Null(ScanCheckpoint.TryLoad(fixture.Store));
        Assert.Equal(stateBytes, File.ReadAllBytes(fixture.StatePath));
        Assert.Equal(programBytes, File.ReadAllBytes(fixture.ProgramsPath));
        var problem = SavedScanText.Problem(saved);
        Assert.Equal(
            "The saved scan on this PC was written by a newer Program Finder, in saved scan format 3. "
            + "This version reads up to format 2, so it cannot load or resume it. Use the newer version to carry it on. "
            + $"Its files have been left as they are, in {fixture.Store}. A new scan does not write over them. "
            + "It first moves them into a new folder there, with a name that starts with set-aside and ends with the date and time.",
            problem);
        var check = SavedScanText.BeforeNewScan(saved, 0);
        Assert.True(check.NeedsConfirmation);
        Assert.False(check.CanResumeInstead);
        Assert.Equal(problem + " Start a new scan now?", check.Message);

        var checkpoint = new ScanCheckpoint(fixture.Store);
        await new SoftwareFileScanner().ScanAsync(
            new ScanRequest { RootPath = fixture.Root, ReadSignatures = false, MaxDegreeOfParallelism = 2, ListingDegreeOfParallelism = 1 },
            progress: null,
            onRecord: null,
            CancellationToken.None,
            checkpoint: checkpoint);
        checkpoint.Dispose();
        Assert.NotNull(checkpoint.SetAsideFolder);
        Assert.Equal(stateBytes, File.ReadAllBytes(Path.Combine(checkpoint.SetAsideFolder, ScanCheckpoint.LegacyStateFileName)));
        Assert.Equal(programBytes, File.ReadAllBytes(Path.Combine(checkpoint.SetAsideFolder, ScanCheckpoint.LegacyProgramsFileName)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("\"schemaVersion\": 0,")]
    public async Task A_saved_scan_with_no_format_number_or_an_older_one_loads_and_resumes(string replacement)
    {
        using var fixture = SavedScanFixture.Open("906-step2-kill");
        var text = File.ReadAllText(fixture.StatePath);
        Assert.Contains("\"schemaVersion\": 1,", text, StringComparison.Ordinal);
        File.WriteAllText(fixture.StatePath, text.Replace("\"schemaVersion\": 1,", replacement, StringComparison.Ordinal));

        var saved = ScanCheckpoint.Examine(fixture.Store);
        Assert.Equal(SavedScanStatus.Ready, saved.Status);
        Assert.True(saved.IsUnfinished);

        var resumed = await fixture.Resume();
        Assert.True(resumed.After.State.Complete);
        Assert.Equal(17, resumed.After.Programs.Count);
        Assert.Equal(ScanCheckpoint.CurrentSchemaVersion, ScanCheckpoint.Examine(fixture.Store).SchemaVersion);
    }

    [Fact]
    public async Task A_new_scan_asks_first_only_when_an_unfinished_scan_is_saved()
    {
        using var fixture = SavedScanFixture.Open("906-step1-kill");
        var saved = ScanCheckpoint.Examine(fixture.Store);
        var check = SavedScanText.BeforeNewScan(saved, ScanCheckpoint.TryLoad(saved)!.Programs.Count);
        Assert.True(check.NeedsConfirmation);
        Assert.True(check.CanResumeInstead);
        Assert.Equal(
            $"An unfinished scan of {fixture.Root} is saved on this PC. "
            + "It stopped in step 1 of 2, listing files. 3 of 6 top level folders are already listed and no files have been read yet. "
            + "A new scan replaces it, and what it saved cannot be brought back. To carry it on instead, choose Resume saved scan.",
            check.Message);

        await fixture.Resume();
        var finished = ScanCheckpoint.Examine(fixture.Store);
        Assert.True(finished.State!.Complete);
        var after = SavedScanText.BeforeNewScan(finished, 17);
        Assert.False(after.NeedsConfirmation);
        Assert.False(after.CanResumeInstead);
        Assert.Equal("", after.Message);

        using var nothing = SavedScanFixture.Open();
        Assert.False(SavedScanText.BeforeNewScan(ScanCheckpoint.Examine(nothing.Store), 0).NeedsConfirmation);
    }

    [Fact]
    public void A_new_scan_says_how_far_a_scan_stopped_in_step_2_had_got()
    {
        using var fixture = SavedScanFixture.Open("6024-step2-close");
        var saved = ScanCheckpoint.Examine(fixture.Store);
        var files = ScanCheckpoint.TryLoad(saved)!.Programs.Count;

        var check = SavedScanText.BeforeNewScan(saved, files);

        Assert.True(check.CanResumeInstead);
        Assert.Equal(
            $"An unfinished scan of {fixture.Root} is saved on this PC. "
            + "It stopped in step 2 of 2, reading version info. 9 of 17 files are already read and 2 of 6 top level folders finished. "
            + "A new scan replaces it, and what it saved cannot be brought back. To carry it on instead, choose Resume saved scan.",
            check.Message);
        Assert.Equal(
            $"A scan of {fixture.Root} was interrupted. It stopped in step 2 of 2, reading version info. 9 of 17 files are already read and 2 of 6 top level folders finished. Resume it?",
            SavedScanText.InterruptedPrompt(saved.State!, files));
        Assert.Equal("9 files already saved. Continuing the scan.", SavedScanText.Continuing(saved.State!, files));
        Assert.Equal("9 files loaded from an unfinished scan. Resume it from the File menu to continue.", SavedScanText.LoadedUnfinished(saved.State!, files));
    }

    [Theory]
    [InlineData("906-step1-kill", 3)]
    [InlineData("6024-step1-close", 3)]
    [InlineData("6024-step1-cancel", 2)]
    [InlineData("f5c-step1-cancel", 3)]
    public void The_start_up_question_for_a_scan_stopped_in_step_1_says_what_was_listed(string name, int listed)
    {
        using var fixture = SavedScanFixture.Open(name);
        var snapshot = ScanCheckpoint.TryLoad(fixture.Store);
        Assert.NotNull(snapshot);
        Assert.Empty(snapshot.Programs);
        Assert.True(SavedScanText.StoppedInStepOne(snapshot.State));

        var question = SavedScanText.InterruptedPrompt(snapshot.State, snapshot.Programs.Count);

        Assert.Equal(
            $"A scan of {fixture.Root} was interrupted. It stopped in step 1 of 2, listing files. {listed} of 6 top level folders are already listed and no files have been read yet. Resume it?",
            question);
        Assert.DoesNotContain("0 files", question, StringComparison.Ordinal);
        Assert.Equal($"{listed} of 6 top level folders already listed, 0 files already saved. Continuing the scan.", SavedScanText.Continuing(snapshot.State, 0));
        Assert.Equal(
            $"0 files loaded from an unfinished scan that had listed {listed} of 6 top level folders. Resume it from the File menu to continue.",
            SavedScanText.LoadedUnfinished(snapshot.State, 0));
    }

    [Fact]
    public void The_start_up_question_for_a_finished_scan_is_unchanged()
    {
        var state = new ScanCheckpointState
        {
            RootPath = @"D:\Software",
            Complete = true,
            StartedAt = new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeZoneInfo.Local.GetUtcOffset(new DateTime(2026, 12, 18, 12, 0, 0)))
        };
        Assert.Equal(@"Load the last scan of D:\Software? 1,234 files, scan date 18/12/26.", SavedScanText.FinishedPrompt(state, 1234));
        Assert.Equal(@"Load the last scan of D:\Software? 1 file, scan date unknown.", SavedScanText.FinishedPrompt(new ScanCheckpointState { RootPath = @"D:\Software", Complete = true }, 1));
    }

    [Fact]
    public async Task Only_one_scan_at_a_time_can_write_the_saved_scan()
    {
        using var fixture = SavedScanFixture.Open("6024-step2-close");
        var snapshot = ScanCheckpoint.TryLoad(fixture.Store);
        Assert.NotNull(snapshot);
        var first = ScanCheckpoint.OpenAppending(snapshot, fixture.Store);
        try
        {
            var resume = Assert.Throws<IOException>(() => ScanCheckpoint.OpenAppending(snapshot, fixture.Store));
            Assert.Equal(ScanCheckpoint.InUseMessage, resume.Message);

            var second = new ScanCheckpoint(fixture.Store);
            var scan = await Assert.ThrowsAsync<IOException>(() => new SoftwareFileScanner().ScanAsync(
                new ScanRequest { RootPath = fixture.Root, ReadSignatures = false, MaxDegreeOfParallelism = 2, ListingDegreeOfParallelism = 1 },
                progress: null,
                onRecord: null,
                CancellationToken.None,
                checkpoint: second));
            Assert.Equal(ScanCheckpoint.InUseMessage, scan.Message);
            second.Dispose();

            // The scan that holds the files is untouched, and it can still be looked at.
            var seen = ScanCheckpoint.TryLoad(fixture.Store);
            Assert.NotNull(seen);
            Assert.Equal(9, seen.Programs.Count);
            Assert.False(seen.State.Complete);
        }
        finally
        {
            first.Dispose();
        }

        ScanCheckpoint.OpenAppending(snapshot, fixture.Store).Dispose();
    }

    [Fact]
    public async Task A_folder_marked_as_read_whose_records_are_missing_is_read_again()
    {
        using var fixture = SavedScanFixture.Open("6024-step2-close");
        var full = await fixture.FullScan();
        var state = ScanCheckpoint.TryReadState(fixture.Store)!;
        Assert.True(state.RootFilesReadComplete);
        Assert.Equal(2, state.CompletedFolderPaths.Count);
        File.WriteAllText(fixture.ProgramsPath, "");

        var resumed = await fixture.Resume();

        Assert.Empty(resumed.Before.Programs);
        Assert.Equal(Paths(full.Programs), Paths(resumed.ReadNow));
        Assert.Equal(Paths(full.Programs), Paths(resumed.After.Programs));
        AssertTotals(full, resumed.Result.TopLevelFolderCount, resumed.Result.SubfolderCount, resumed.Result.ExeCount, resumed.Result.MsiCount);
    }

    private static void AssertTotals(ScanResult full, int topLevel, int subfolders, int exe, int msi)
    {
        Assert.Equal(6, full.TopLevelFolderCount);
        Assert.Equal(13, full.SubfolderCount);
        Assert.Equal(16, full.ExeCount);
        Assert.Equal(1, full.MsiCount);
        Assert.Equal(full.TopLevelFolderCount, topLevel);
        Assert.Equal(full.SubfolderCount, subfolders);
        Assert.Equal(full.ExeCount, exe);
        Assert.Equal(full.MsiCount, msi);
    }

    private static List<string> Paths(IEnumerable<ProgramRecord> records) =>
        records.Select(record => record.FullPath).Order(StringComparer.OrdinalIgnoreCase).ToList();

    private static bool Same(string left, string right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
}
