using System.Text.Json;

namespace MRR.MobileConnector;

public sealed class AppSettings
{
    public LastDeviceSettings? LastDevice { get; set; }
    public ScrcpyPreferences Scrcpy { get; set; } = new();
    public bool AutoReconnect { get; set; } = true;
}

public sealed class LastDeviceSettings
{
    public string Serial { get; set; } = string.Empty;
    public string Model { get; set; } = string.Empty;
    public string Link { get; set; } = string.Empty;
    public string? Endpoint { get; set; }
    public DateTimeOffset LastConnectedUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class ScrcpyPreferences
{
    // Auto keeps the manual values below untouched and computes effective launch values per connection.
    // Manual uses the explicit MaxSize/VideoBitRateMbps/MaxFps values.
    public string QualityMode { get; set; } = "Auto";

    // Preserve: full image with possible black bars.
    // Fill: center-crop to the monitor aspect without stretching.
    // Stretch: fill the window by changing aspect ratio.
    public string DisplayFit { get; set; } = "Preserve";

    // 0 means scrcpy default / no limit. These are the saved Manual values.
    public int MaxSize { get; set; } = 0;
    public int VideoBitRateMbps { get; set; } = 8;
    public int MaxFps { get; set; } = 60;
    public bool Fullscreen { get; set; }
    public bool TurnScreenOff { get; set; }
    public bool StayAwake { get; set; }
    public bool NoAudio { get; set; }

    // Normal: SDK keyboard + SDK mouse
    // Professional: UHID keyboard + SDK mouse (recommended)
    // Desktop: UHID keyboard + UHID mouse
    public string ControlProfile { get; set; } = "Professional";
    public string ShortcutModifier { get; set; } = "rctrl";

    public void Normalize()
    {
        QualityMode = QualityMode?.Trim() switch
        {
            "Manual" => "Manual",
            _ => "Auto"
        };

        DisplayFit = DisplayFit?.Trim() switch
        {
            "Fill" => "Fill",
            "Stretch" => "Stretch",
            _ => "Preserve"
        };

        if (MaxSize != 0) MaxSize = Math.Clamp(MaxSize, 640, 4096);
        VideoBitRateMbps = Math.Clamp(VideoBitRateMbps, 1, 50);
        MaxFps = Math.Clamp(MaxFps, 15, 120);

        ControlProfile = ControlProfile?.Trim() switch
        {
            "Normal" => "Normal",
            "Desktop" => "Desktop",
            _ => "Professional"
        };

        ShortcutModifier = ShortcutModifier?.Trim().ToLowerInvariant() switch
        {
            "lctrl" => "lctrl",
            "rctrl" => "rctrl",
            "lalt" => "lalt",
            "ralt" => "ralt",
            "lsuper" => "lsuper",
            "rsuper" => "rsuper",
            _ => "rctrl"
        };
    }
}

internal static class AppSettingsStore
{
    private static readonly object Gate = new();
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public static string SettingsDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MobileConnector");

    public static string SettingsPath => Path.Combine(SettingsDirectory, "settings.json");

    public static AppSettings Load()
    {
        lock (Gate)
        {
            try
            {
                if (!File.Exists(SettingsPath)) return new AppSettings();
                var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsPath), JsonOptions) ?? new AppSettings();
                settings.Scrcpy ??= new ScrcpyPreferences();
                settings.Scrcpy.Normalize();
                return settings;
            }
            catch
            {
                // A corrupt settings file should never prevent the connector from starting.
                return new AppSettings();
            }
        }
    }

    public static void Save(AppSettings settings)
    {
        lock (Gate)
        {
            settings.Scrcpy ??= new ScrcpyPreferences();
            settings.Scrcpy.Normalize();
            Directory.CreateDirectory(SettingsDirectory);
            string temporary = SettingsPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temporary, JsonSerializer.Serialize(settings, JsonOptions));
                File.Move(temporary, SettingsPath, true);
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
        }
    }
}
