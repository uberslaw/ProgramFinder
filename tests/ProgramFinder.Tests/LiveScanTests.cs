using ProgramFinder.Core;

namespace ProgramFinder.Tests;

public class LiveScanTests
{
    [Fact]
    public async Task Records_arrive_before_the_scan_ends()
    {
        var root = TestSupport.CreateFolder();
        try
        {
            File.Copy(TestSupport.RealProgram(), Path.Combine(root, "one.exe"));
            File.Copy(TestSupport.RealProgram(), Path.Combine(root, "two.exe"));
            Directory.CreateDirectory(Path.Combine(root, "sub"));
            File.Copy(TestSupport.RealProgram(), Path.Combine(root, "sub", "three.exe"));

            var arrived = 0;
            var completed = 0;
            var during = 0;
            var scan = new SoftwareFileScanner().ScanAsync(
                Request(root),
                progress: null,
                onRecord: _ =>
                {
                    arrived++;
                    if (Volatile.Read(ref completed) == 0)
                        during++;
                },
                CancellationToken.None);
            var result = await scan;
            Volatile.Write(ref completed, 1);

            Assert.Equal(3, result.Programs.Count);
            Assert.Equal(3, arrived);
            Assert.Equal(3, during);
        }
        finally
        {
            TestSupport.DeleteFolder(root);
        }
    }

    [Fact]
    public void A_filter_keeps_matching_rows_that_arrive_and_hides_the_rest()
    {
        var list = new LiveScanList { Scanning = true, Filter = "low-confidence" };
        list.AddNew(
        [
            Record("keep.exe", attention: "low-confidence"),
            Record("skip.exe", attention: "no-version"),
            Record("also-keep.exe", attention: "low-confidence")
        ]);

        Assert.Equal(3, list.Count);
        Assert.Equal(2, list.VisibleCount);
        Assert.Equal(["keep.exe", "also-keep.exe"], list.Visible().Select(record => record.FileName).ToArray());

        list.Filter = "";
        Assert.Equal(3, list.VisibleCount);
        Assert.Equal(3, list.Visible().Count);
    }

    [Fact]
    public void The_count_line_is_a_running_figure_while_the_scan_is_going()
    {
        var list = new LiveScanList { Scanning = true };
        list.AddNew([Record("a.exe", attention: "no-version"), Record("b.exe")]);
        Assert.Equal("2 programs so far · 1 need a closer look", list.Summary);

        list.Filter = "a.exe";
        Assert.Equal("1 shown of 2 so far · 1 need a closer look", list.Summary);

        list.Scanning = false;
        list.Filter = "";
        Assert.Equal("2 programs · 1 need a closer look", list.Summary);
        list.Filter = "a.exe";
        Assert.Equal("1 shown of 2 · 1 need a closer look", list.Summary);
    }

    [Fact]
    public async Task The_finished_live_list_matches_a_plain_scan_of_the_same_folder()
    {
        var root = TestSupport.CreateFolder();
        try
        {
            File.Copy(TestSupport.RealProgram(), Path.Combine(root, "zeta.exe"));
            Directory.CreateDirectory(Path.Combine(root, "mid"));
            File.Copy(TestSupport.RealProgram(), Path.Combine(root, "mid", "alpha.exe"));
            File.Copy(TestSupport.RealProgram(), Path.Combine(root, "beta.exe"));

            var plain = await new SoftwareFileScanner().ScanAsync(Request(root), null, null, CancellationToken.None);
            var live = new LiveScanList { Scanning = true };
            var scanned = await new SoftwareFileScanner().ScanAsync(
                Request(root),
                null,
                record => live.TryAdd(record),
                CancellationToken.None);
            live.Scanning = false;

            var liveOrder = LiveScanList.OrderedByRelativePath(live.Records);
            Assert.Equal(plain.Programs.Select(record => record.RelativePath), liveOrder.Select(record => record.RelativePath));
            Assert.Equal(plain.Programs.Select(record => record.FullPath), LiveScanList.OrderedByRelativePath(scanned.Programs).Select(record => record.FullPath));
            Assert.Equal(plain.Programs.Count, live.Count);
            Assert.Equal(plain.Programs.Count(record => record.NeedsAttention), live.AttentionCount);
        }
        finally
        {
            TestSupport.DeleteFolder(root);
        }
    }

    [Fact]
    public void Resume_shows_saved_rows_first_and_does_not_add_them_again()
    {
        var saved = Record("saved.exe");
        var list = new LiveScanList { Scanning = true };
        list.ReplaceAll([saved]);
        Assert.Equal(["saved.exe"], list.Records.Select(record => record.FileName).ToArray());

        var added = list.AddNew([saved, Record("later.exe")]);
        Assert.Equal(["later.exe"], added.Select(record => record.FileName).ToArray());
        Assert.Equal(["saved.exe", "later.exe"], list.Records.Select(record => record.FileName).ToArray());
    }

    [Fact]
    public void Cancel_keeps_the_rows_already_read()
    {
        var list = new LiveScanList { Scanning = true };
        list.AddNew([Record("one.exe"), Record("two.exe")]);
        list.Scanning = false;
        Assert.Equal(2, list.Count);
        Assert.Equal("2 programs · 0 need a closer look", list.Summary);
    }

    [Fact]
    public void A_new_scan_clears_the_rows_from_the_last_one()
    {
        var list = new LiveScanList();
        list.AddNew([Record("old.exe")]);
        list.Clear();
        list.Scanning = true;
        Assert.Empty(list.Records);
        Assert.Equal("0 programs so far · 0 need a closer look", list.Summary);
    }

    [Fact]
    public void A_selected_row_stays_in_the_list_when_a_batch_arrives()
    {
        var selected = Record("keep-selected.exe");
        var list = new LiveScanList { Scanning = true };
        list.TryAdd(selected);
        list.AddNew([Record("next.exe"), Record("after.exe")]);
        Assert.Contains(selected, list.Records);
        Assert.Same(selected, list.Records[0]);
    }

    private static ScanRequest Request(string root) => new()
    {
        RootPath = root,
        ReadSignatures = false,
        Extensions = [".exe"],
        MaxDegreeOfParallelism = 2
    };

    private static ProgramRecord Record(string fileName, string? attention = null)
    {
        var record = new ProgramRecord
        {
            FileName = fileName,
            FullPath = @"C:\scan\" + fileName,
            RelativePath = fileName,
            DisplayName = fileName
        };
        if (attention != null)
        {
            record.NeedsAttention = true;
            record.AttentionReasons = [new VersionReason { Code = attention, Summary = attention, Detail = attention }];
        }

        return record;
    }
}
