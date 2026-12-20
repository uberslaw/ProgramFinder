using ProgramFinder.Core;

namespace ProgramFinder.Tests;

public class ScanDiffTests
{
    [Fact]
    public void Compare_splits_added_missing_and_changed()
    {
        var earlier = new List<ProgramRecord>
        {
            Row(@"C:\Software\Keep.exe", "keep.exe", "1.0.0", 10),
            Row(@"C:\Software\Gone.exe", "gone.exe", "2.0.0", 20),
            Row(@"C:\Software\Moved.exe", "moved.exe", "3.0.0", 30)
        };
        var later = new List<ProgramRecord>
        {
            Row(@"c:\software\keep.exe", "keep.exe", "1.0.0", 10),
            Row(@"C:\Software\Moved.exe", "moved.exe", "3.1.0", 30),
            Row(@"C:\Software\New.exe", "new.exe", "9.0.0", 40),
            Row(@"C:\Software\Resized.exe", "resized.exe", "1.0.0", 5)
        };
        earlier.Add(Row(@"C:\Software\Resized.exe", "resized.exe", "1.0.0", 4));

        var diff = ScanDiff.Compare(earlier, later);

        Assert.Equal("new.exe", Assert.Single(diff.Added).FileName);
        Assert.Equal("Added", diff.Added[0].ChangeLabel);
        Assert.Equal("gone.exe", Assert.Single(diff.Missing).FileName);
        Assert.Equal("Missing", diff.Missing[0].ChangeLabel);
        Assert.Equal(2, diff.Changed.Count);
        Assert.Contains(diff.Changed, record => record.FileName == "moved.exe" && record.ChangeLabel == "Changed 3.0.0 to 3.1.0");
        Assert.Contains(diff.Changed, record => record.FileName == "resized.exe" && record.ChangeLabel == "Changed");
    }

    private static ProgramRecord Row(string path, string name, string version, long size) => new()
    {
        FullPath = path,
        RelativePath = name,
        FileName = name,
        BestVersion = version,
        SizeBytes = size,
        ModifiedUtc = new DateTimeOffset(2026, 12, 18, 0, 0, 0, TimeSpan.Zero)
    };
}
