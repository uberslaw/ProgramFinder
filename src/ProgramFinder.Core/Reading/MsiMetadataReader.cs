namespace ProgramFinder.Core;

internal static class MsiMetadataReader
{
    private static readonly HashSet<string> InterestingKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "ProductName", "ProductVersion", "Manufacturer", "ProductCode", "UpgradeCode",
        "ProductLanguage", "ARPURLINFOABOUT", "ARPHELPLINK", "ARPURLUPDATEINFO",
        "ARPCONTACT", "ARPCOMMENTS"
    };

    public static void Apply(ProgramRecord record)
    {
        var installerType = Type.GetTypeFromProgID("WindowsInstaller.Installer");
        if (installerType == null)
            throw new InvalidOperationException("Windows Installer is not available on this PC.");

        object? installer = null;
        object? database = null;
        string? propertyError = null;
        try
        {
            installer = Activator.CreateInstance(installerType)
                ?? throw new InvalidOperationException("Could not start Windows Installer.");
            database = Open(installer, record);
            try
            {
                ReadProperties(database, record);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                propertyError = ex.Message;
            }

            try
            {
                ReadSummary(database, record);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                if (propertyError == null)
                    propertyError = ex.Message;
            }

            if (string.IsNullOrWhiteSpace(record.ProductName) && string.IsNullOrWhiteSpace(record.ProductVersion) && propertyError != null)
                throw new InvalidDataException(propertyError);
        }
        finally
        {
            ComDispatch.Release(database);
            ComDispatch.Release(installer);
        }
    }

    private static object Open(object installer, ProgramRecord record)
    {
        var patch = record.Extension.Equals(".msp", StringComparison.OrdinalIgnoreCase);
        if (!patch)
            return OpenMode(installer, record.FullPath, 0);

        try
        {
            return OpenMode(installer, record.FullPath, 32);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return OpenMode(installer, record.FullPath, 0);
        }
    }

    private static object OpenMode(object installer, string path, int mode) =>
        ComDispatch.Call(installer, "OpenDatabase", path, mode)
        ?? throw new InvalidDataException("Windows Installer did not open the file.");

    private static void ReadProperties(object database, ProgramRecord record)
    {
        object? view = null;
        var properties = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            view = ComDispatch.Call(database, "OpenView", "SELECT `Property`, `Value` FROM `Property`")
                ?? throw new InvalidDataException("Could not read installer properties.");
            ComDispatch.Call(view, "Execute");
            for (var index = 0; index < 300; index++)
            {
                object? row;
                try
                {
                    row = ComDispatch.Call(view, "Fetch");
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    break;
                }

                if (row == null || row is DBNull)
                    break;

                try
                {
                    var name = EvidenceText.Clean(ComDispatch.Get(row, "StringData", 1)?.ToString());
                    var value = EvidenceText.Clean(ComDispatch.Get(row, "StringData", 2)?.ToString());
                    if (name != null && value != null)
                        properties[name] = value.Length > 500 ? value[..500] : value;
                }
                finally
                {
                    ComDispatch.Release(row);
                }
            }
        }
        finally
        {
            ComDispatch.Release(view);
        }

        record.ProductName ??= Value(properties, "ProductName");
        record.ProductVersion ??= Value(properties, "ProductVersion");
        record.Manufacturer ??= Value(properties, "Manufacturer");
        record.ProductCode ??= Value(properties, "ProductCode");
        record.UpgradeCode ??= Value(properties, "UpgradeCode");
        record.Language ??= EvidenceText.DescribeLanguage(Value(properties, "ProductLanguage"));

        var curated = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in properties)
        {
            if (curated.Count >= 30)
                break;
            if (InterestingKeys.Contains(pair.Key)
                || pair.Key.Contains("URL", StringComparison.OrdinalIgnoreCase)
                || pair.Key.Contains("Version", StringComparison.OrdinalIgnoreCase))
            {
                curated[pair.Key] = pair.Value;
            }
        }

        if (curated.Count > 0)
            record.PackageProperties = curated;
    }

    private static void ReadSummary(object database, ProgramRecord record)
    {
        object? summary = null;
        try
        {
            summary = ComDispatch.Call(database, "SummaryInformation", 0);
            if (summary == null)
                return;

            record.ProductName ??= Summary(summary, 2);
            record.Comments ??= Summary(summary, 6);
            record.Manufacturer ??= Summary(summary, 4);
            record.PackageCode ??= Summary(summary, 9);
            record.Architecture ??= Platform(Summary(summary, 7));
            var language = Summary(summary, 7);
            if (record.Language == null && language != null && language.Contains(';', StringComparison.Ordinal))
                record.Language = EvidenceText.DescribeLanguage(language.Split(';')[^1]);
        }
        finally
        {
            ComDispatch.Release(summary);
        }
    }

    private static string? Summary(object summary, int id) =>
        EvidenceText.Clean(ComDispatch.Get(summary, "Property", id)?.ToString());

    private static string? Platform(string? template)
    {
        if (string.IsNullOrWhiteSpace(template))
            return null;
        var platform = template.Split(';')[0].Trim();
        if (platform.Length == 0)
            return null;
        if (platform.Equals("Intel", StringComparison.OrdinalIgnoreCase) || platform.Equals("x86", StringComparison.OrdinalIgnoreCase))
            return "x86";
        if (platform.Equals("x64", StringComparison.OrdinalIgnoreCase) || platform.Equals("AMD64", StringComparison.OrdinalIgnoreCase))
            return "x64";
        if (platform.Equals("Arm64", StringComparison.OrdinalIgnoreCase))
            return "ARM64";
        if (platform.Equals("Arm", StringComparison.OrdinalIgnoreCase))
            return "ARM";
        return platform;
    }

    private static string? Value(Dictionary<string, string> properties, string name) =>
        properties.TryGetValue(name, out var value) ? value : null;
}
