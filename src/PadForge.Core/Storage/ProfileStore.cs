using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using PadForge.Core.Model;

namespace PadForge.Core.Storage;

public static class PadForgeJson
{
    public static JsonSerializerOptions Options { get; } = Create();

    private static JsonSerializerOptions Create()
    {
        var o = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };
        o.Converters.Add(new JsonStringEnumConverter());
        return o;
    }

    public static string SerializeProfile(Profile profile) => JsonSerializer.Serialize(profile, Options);

    /// <summary>Parses and validates a profile. Throws <see cref="InvalidDataException"/> on bad input.</summary>
    public static Profile DeserializeProfile(string json)
    {
        Profile? profile;
        try
        {
            profile = JsonSerializer.Deserialize<Profile>(json, Options);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("Le fichier n'est pas un profil PadForge valide : " + ex.Message, ex);
        }

        if (profile is null) throw new InvalidDataException("Le fichier de profil est vide.");
        if (profile.SchemaVersion > Profile.CurrentSchemaVersion)
            throw new InvalidDataException($"Ce profil vient d'une version plus récente de PadForge (schéma {profile.SchemaVersion}).");

        profile.Name = string.IsNullOrWhiteSpace(profile.Name) ? "Profil importé" : profile.Name.Trim();
        profile.Description ??= "";
        profile.Mappings = (profile.Mappings ?? new())
            .Where(m => m?.Source is not null && m.Target is not null && m.Source.IsValid && m.Target.IsValid)
            .Select(m => new Mapping(m.Source.Normalize(), m.Target.Normalize())
            {
                Shifted = m.Shifted,
                TurboHz = Math.Clamp(m.TurboHz, 0, Mapping.MaxTurboHz),
                Macro = m.Macro?
                    .Where(s => s?.Output is { IsValid: true })
                    .Take(MacroStep.MaxSteps)
                    .Select(s => s with
                    {
                        Output = s.Output.Normalize(),
                        HoldMs = Math.Clamp(s.HoldMs, MacroStep.MinHoldMs, MacroStep.MaxMs),
                        PauseMs = Math.Clamp(s.PauseMs, 0, MacroStep.MaxMs),
                    })
                    .ToList(),
            })
            .ToList();
        if (LightColors.Parse(profile.LightColor) is null) profile.LightColor = null;
        profile.LeftDeadzone = Math.Clamp(profile.LeftDeadzone, 0, Profile.MaxDeadzone);
        profile.RightDeadzone = Math.Clamp(profile.RightDeadzone, 0, Profile.MaxDeadzone);
        profile.Shift = profile.Shift is { IsValid: true } shift ? shift.Normalize() : null;
        profile.MouseStick ??= new MouseStickSettings();
        profile.Blocking ??= new BlockingSettings();
        profile.PadMouse ??= new PadMouseSettings();
        profile.PadToPad ??= new PadToPadSettings();
        profile.Gyro ??= new GyroSettings();
        profile.Gyro.Sensitivity = Math.Clamp(profile.Gyro.Sensitivity, GyroSettings.MinSensitivity, GyroSettings.MaxSensitivity);
        profile.PadMouse.Speed = Math.Clamp(profile.PadMouse.Speed, 100, 5000);
        profile.PadMouse.Deadzone = Math.Clamp(profile.PadMouse.Deadzone, 0, 0.6);
        profile.PadMouse.Curve = Math.Clamp(profile.PadMouse.Curve, 1, 3);
        if (profile.Id == Guid.Empty) profile.Id = Guid.NewGuid();
        profile.SchemaVersion = Profile.CurrentSchemaVersion;
        return profile;
    }
}

/// <summary>
/// Stores one JSON file per profile plus a settings file, under a root folder
/// (by default %APPDATA%\PadForge). Writes are atomic (temp file + replace).
/// </summary>
public sealed class ProfileStore
{
    private readonly string _root;
    private string ProfilesDir => Path.Combine(_root, "profiles");
    private string SettingsPath => Path.Combine(_root, "settings.json");

    public ProfileStore(string rootDirectory)
    {
        _root = rootDirectory;
        Directory.CreateDirectory(ProfilesDir);
    }

    /// <summary>
    /// %APPDATA%\PadForge, or the folder named by the PADFORGE_DATA_DIR environment variable
    /// (portable use, tests).
    /// </summary>
    public static string DefaultRoot =>
        Environment.GetEnvironmentVariable("PADFORGE_DATA_DIR") is { Length: > 0 } custom
            ? custom
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PadForge");

    public string RootDirectory => _root;

    /// <summary>Loads every profile. Unreadable files are skipped and reported in <paramref name="errors"/>.</summary>
    public List<Profile> LoadProfiles(List<string>? errors = null)
    {
        var result = new List<Profile>();
        foreach (var file in Directory.EnumerateFiles(ProfilesDir, "*.json").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                var p = PadForgeJson.DeserializeProfile(File.ReadAllText(file));
                if (result.Any(x => x.Id == p.Id)) p.Id = Guid.NewGuid();
                result.Add(p);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                errors?.Add($"{Path.GetFileName(file)} : {ex.Message}");
            }
        }
        return result.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public void SaveProfile(Profile profile) =>
        WriteAtomic(PathFor(profile.Id), PadForgeJson.SerializeProfile(profile));

    public void DeleteProfile(Guid id)
    {
        var path = PathFor(id);
        if (File.Exists(path)) File.Delete(path);
    }

    public AppSettings LoadSettings()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsPath), PadForgeJson.Options) ?? new AppSettings();
                s.Animation ??= new AnimationSettings();
                s.Animation.Speed = Math.Clamp(s.Animation.Speed, 0.25, 2.0);
                s.Animation.Brightness = Math.Clamp(s.Animation.Brightness, 0.2, 1.5);
                s.Updates ??= new UpdateSettings();
                s.GameMode ??= new GameModeSettings();
                s.GameMode.Normalize();
                s.ToggleHotkey ??= new Hotkey(VirtualKey.F8);
                return s;
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            // Corrupt settings: fall back to defaults rather than refusing to start.
        }
        return new AppSettings();
    }

    public void SaveSettings(AppSettings settings) =>
        WriteAtomic(SettingsPath, JsonSerializer.Serialize(settings, PadForgeJson.Options));

    /// <summary>Creates the example profiles on first launch. Returns true if it did.</summary>
    public bool SeedDefaultsIfEmpty()
    {
        if (Directory.EnumerateFiles(ProfilesDir, "*.json").Any()) return false;
        foreach (var p in DefaultProfiles.All()) SaveProfile(p);
        return true;
    }

    public static void Export(Profile profile, string path) =>
        File.WriteAllText(path, PadForgeJson.SerializeProfile(profile));

    /// <summary>Reads a profile file and gives it a fresh identity so it never overwrites an existing one.</summary>
    public static Profile Import(string path)
    {
        var p = PadForgeJson.DeserializeProfile(File.ReadAllText(path));
        p.Id = Guid.NewGuid();
        return p;
    }

    private string PathFor(Guid id) => Path.Combine(ProfilesDir, id.ToString("D") + ".json");

    private static void WriteAtomic(string path, string content)
    {
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, content);
        File.Move(tmp, path, overwrite: true);
    }
}
