namespace ProgramFinder.Core;

public static class ScanStatus
{
    public static string FoldersFound(int count) =>
        count == 1 ? "1 top level folder found" : $"{count:N0} top level folders found";

    public static string Enumerating(string name, int index, int total, int subfolders, int msi, int exe, int msp, int packages) =>
        $"Searching top level folder {name} ({index:N0} of {total:N0}) > Enumerating subfolders… {Subfolders(subfolders)} identified. {FileCounts(msi, exe, msp, packages)}";

    public static string FileCounts(int msi, int exe, int msp, int packages) =>
        $"{msi:N0} MSI, {exe:N0} EXE, {msp:N0} MSP, {packages:N0} MSIX found";

    public static string Totals(int subfolders, int msi, int exe, int msp, int packages, bool complete) =>
        $"{(complete ? "Totals" : "Totals so far")}: {Subfolders(subfolders)}, {msi:N0} MSI, {exe:N0} EXE, {msp:N0} MSP, {packages:N0} MSIX";

    public static string Scanning(int index, int total) =>
        $"Scanning {index:N0} of {total:N0} top level folders";

    public static string FolderSubfolders(string name, int subfolders) =>
        $"{name} has {Subfolders(subfolders)}";

    private static string Subfolders(int count) =>
        count == 1 ? "1 subfolder" : $"{count:N0} subfolders";

    public static string Reading(int read, int total) =>
        $"Reading version info — {read:N0} of {total:N0}";
}
