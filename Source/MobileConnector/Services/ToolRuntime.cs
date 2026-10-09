using MRR.MobileConnector;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace MRR.MobileConnector.Services;

internal sealed class ToolRuntime
{
    private const string Prefix = "MRR.Scrcpy/";
    private static string? _manualDirectory;

    private static readonly string Cache = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MobileConnector", $"Runtime-{RuntimeVersion()}-{RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant()}");

    public string DirectoryPath { get; }
    public string Adb => Path.Combine(DirectoryPath, "adb.exe");
    public string Scrcpy => Path.Combine(DirectoryPath, "scrcpy.exe");

    private ToolRuntime(string directory) => DirectoryPath = directory;

    private static string RuntimeVersion()
    {
        Version? version = Assembly.GetExecutingAssembly().GetName().Version;
        return version is null ? "dev" : $"{version.Major}.{version.Minor}.{version.Build}";
    }

    internal static bool HasTools(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path)) return false;

        string[] required =
        {
            "adb.exe", "scrcpy.exe", "scrcpy-server",
            "AdbWinApi.dll", "AdbWinUsbApi.dll", "libusb-1.0.dll"
        };
        if (required.Any(file => !File.Exists(Path.Combine(path, file)))) return false;

        string[] dllFamilies = { "SDL*.dll", "avcodec-*.dll", "avformat-*.dll", "avutil-*.dll", "swresample-*.dll" };
        return dllFamilies.All(pattern => Directory.EnumerateFiles(path, pattern, SearchOption.TopDirectoryOnly).Any());
    }

    private static bool ResourceMatchesFile(Assembly assembly, string resourceName, string destination)
    {
        if (!File.Exists(destination)) return false;

        using var resource = assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidDataException("Missing resource " + resourceName);
        if (new FileInfo(destination).Length != resource.Length) return false;

        using var existing = File.OpenRead(destination);
        byte[] resourceHash = SHA256.HashData(resource);
        byte[] existingHash = SHA256.HashData(existing);
        return CryptographicOperations.FixedTimeEquals(resourceHash, existingHash);
    }

    public static ToolRuntime? GetOrAsk(IWin32Window owner)
    {
        if (_manualDirectory != null && HasTools(_manualDirectory)) return new(_manualDirectory);

        // 4.8.10+ ships scrcpy as an external, versioned component so it is not
        // downloaded again when only the MobileConnector application core changes.
        string nextToExe = Path.Combine(AppContext.BaseDirectory, "scrcpy");
        if (HasTools(nextToExe)) return new(nextToExe);

        // Keep compatibility with older/experimental builds that embedded scrcpy.
        try
        {
            Assembly assembly = Assembly.GetExecutingAssembly();
            string[] names = assembly.GetManifestResourceNames()
                .Where(x => x.StartsWith(Prefix, StringComparison.Ordinal))
                .OrderBy(x => x, StringComparer.Ordinal)
                .ToArray();

            if (names.Length > 0)
            {
                string root = Cache;
                string expectedRoot = Path.GetFullPath(root) + Path.DirectorySeparatorChar;
                Directory.CreateDirectory(root);

                foreach (var name in names)
                {
                    string relative = name[Prefix.Length..].Replace('\\', '/');
                    if (relative.StartsWith('/') || relative.Split('/').Any(p => p is ".." or "" or "."))
                        throw new InvalidDataException("Unsafe embedded asset path.");

                    string destination = Path.GetFullPath(Path.Combine(root,
                        relative.Replace('/', Path.DirectorySeparatorChar)));
                    if (!destination.StartsWith(expectedRoot, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("Unsafe embedded asset destination.");

                    Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                    if (ResourceMatchesFile(assembly, name, destination)) continue;

                    string temporary = destination + "." + Guid.NewGuid().ToString("N") + ".partial";
                    try
                    {
                        using var input = assembly.GetManifestResourceStream(name)
                            ?? throw new InvalidDataException("Missing resource " + name);
                        using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                            input.CopyTo(output);
                        File.Move(temporary, destination, true);
                    }
                    finally
                    {
                        if (File.Exists(temporary)) File.Delete(temporary);
                    }
                }

                if (HasTools(root)) return new(root);
                throw new InvalidDataException("Embedded scrcpy runtime is incomplete or inconsistent.");
            }
        }
        catch (Exception ex)
        {
            AppDialog.Show(owner, "آماده‌سازی ابزارها انجام نشد",
                "استخراج یا اعتبارسنجی فایل‌های scrcpy موفق نبود:\n\n" + ex.Message,
                AppDialogKind.Warning);
        }

        AppDialog.Show(owner,
            "ابزار اتصال پیدا نشد",
            "پوشه scrcpy کنار برنامه کامل نیست. پوشه کامل و رسمی scrcpy را انتخاب کن؛ فایل‌های ADB، scrcpy-server و DLLهای لازم باید موجود باشند.",
            AppDialogKind.Information,
            "انتخاب پوشه");

        using var chooser = new FolderBrowserDialog
        {
            Description = "پوشه کامل رسمی scrcpy را انتخاب کن",
            UseDescriptionForTitle = true
        };
        if (chooser.ShowDialog(owner) != DialogResult.OK) return null;

        string selected = Path.GetFullPath(chooser.SelectedPath);
        if (!HasTools(selected))
        {
            AppDialog.Show(owner, "پوشه مناسب نیست",
                "پوشه انتخاب‌شده Runtime کامل scrcpy نیست. فایل‌های adb، scrcpy-server و DLLهای لازم باید کنار scrcpy.exe باشند.",
                AppDialogKind.Warning);
            return null;
        }

        _manualDirectory = selected;
        return new(_manualDirectory);
    }
}
