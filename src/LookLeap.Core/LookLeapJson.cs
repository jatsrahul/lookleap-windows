using System.Globalization;
using System.Text;
using System.Text.Json;

namespace LookLeap.Core;

/// <summary>
/// How LookLeap's data is written as JSON and read back. The names in the
/// file are the property names with a small first letter ("cameraID",
/// "layoutSignature"), the same names the Mac app writes.
///
/// Two kinds of reading, as on the Mac:
/// - Settings are read tolerantly. A missing, unknown or malformed value falls
///   back to its default, so an older or hand-edited file keeps working.
/// - A calibration is read strictly. A calibration with a piece missing is
///   worse than none, so one bad profile means "no profiles" and the user is
///   asked to calibrate again.
///
/// Everything is written by hand with the reader and writer of
/// System.Text.Json instead of its automatic mapping, so that each of these
/// rules is visible here and nothing depends on reflection.
/// </summary>
public static class LookLeapJson
{
    private static readonly JsonWriterOptions Indented = new() { Indented = true };

    // Writing. Keys are written in alphabetical order, as the Mac app does, so
    // two files with the same content are the same text.

    public static string Encode(StoredState state) => Text(writer => Write(writer, state));
    public static string Encode(LookLeapSettings settings) => Text(writer => Write(writer, settings));
    public static string Encode(CalibrationProfile profile) => Text(writer => Write(writer, profile));
    public static string Encode(GazeModel model) => Text(writer => Write(writer, model));
    public static string Encode(TargetStats stats) => Text(writer => Write(writer, stats));
    public static string Encode(JumpStats stats) => Text(writer => Write(writer, stats));
    public static string Encode(AssistStats stats) => Text(writer => Write(writer, stats));

    // Reading. Except for the settings and the stored state, these throw when
    // the text is not what Encode writes.

    /// <summary>Never throws for a JSON object: whatever cannot be read is replaced by its default.</summary>
    public static StoredState DecodeStoredState(string json) => Parse(json, ReadStoredState);
    /// <summary>Never throws for a JSON object: whatever cannot be read is replaced by its default.</summary>
    public static LookLeapSettings DecodeSettings(string json) => Parse(json, ReadSettings);
    public static CalibrationProfile DecodeProfile(string json) => Parse(json, ReadProfile);
    public static GazeModel DecodeGazeModel(string json) => Parse(json, ReadModel);
    public static TargetStats DecodeTargetStats(string json) => Parse(json, ReadTargetStats);
    public static JumpStats DecodeJumpStats(string json) => Parse(json, ReadJumpStats);
    public static AssistStats DecodeAssistStats(string json) => Parse(json, ReadAssistStats);

    private static string Text(Action<Utf8JsonWriter> write)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, Indented))
        {
            write(writer);
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static T Parse<T>(string json, Func<JsonElement, T> read)
    {
        using var document = JsonDocument.Parse(json);
        return read(document.RootElement);
    }

    // Names of enum values in the file: the C# name with a small first letter,
    // which is the name the Mac app uses ("lastPosition", "excellent").

    internal static string Name<T>(T value) where T : struct, Enum
    {
        var name = value.ToString();
        return char.ToLowerInvariant(name[0]) + name[1..];
    }

    internal static T? EnumNamed<T>(string? name) where T : struct, Enum
    {
        foreach (var value in Enum.GetValues<T>())
        {
            if (Name(value) == name) return value;
        }
        return null;
    }

    // Stored state

    private static void Write(Utf8JsonWriter writer, StoredState state)
    {
        writer.WriteStartObject();
        writer.WriteStartObject("profiles");
        foreach (var key in state.Profiles.Keys.Order(StringComparer.Ordinal))
        {
            writer.WritePropertyName(key);
            Write(writer, state.Profiles[key]);
        }
        writer.WriteEndObject();
        writer.WritePropertyName("settings");
        Write(writer, state.Settings);
        writer.WriteEndObject();
    }

    private static StoredState ReadStoredState(JsonElement json)
    {
        Require(json, JsonValueKind.Object);
        var settings = new LookLeapSettings();
        if (json.TryGetProperty("settings", out var storedSettings))
        {
            try
            {
                settings = ReadSettings(storedSettings);
            }
            catch (Exception)
            {
                // Not an object at all: the defaults.
            }
        }
        var profiles = new Dictionary<string, CalibrationProfile>();
        if (json.TryGetProperty("profiles", out var storedProfiles))
        {
            try
            {
                Require(storedProfiles, JsonValueKind.Object);
                foreach (var entry in storedProfiles.EnumerateObject())
                {
                    profiles[entry.Name] = ReadProfile(entry.Value);
                }
            }
            catch (Exception)
            {
                // One profile that cannot be read spoils the lot, as on the Mac.
                profiles.Clear();
            }
        }
        return new StoredState(settings, profiles);
    }

    // Settings

    private static void Write(Utf8JsonWriter writer, LookLeapSettings settings)
    {
        writer.WriteStartObject();
        writer.WriteBoolean("blinkScroll", settings.BlinkScroll);
        if (settings.CameraID is not null) writer.WriteString("cameraID", settings.CameraID);
        writer.WriteBoolean("checkForUpdates", settings.CheckForUpdates);
        writer.WriteBoolean("enabled", settings.Enabled);
        writer.WriteBoolean("focusWindowAfterJump", settings.FocusWindowAfterJump);
        writer.WriteBoolean("followInside", settings.FollowInside);
        writer.WriteBoolean("hotkeyEnabled", settings.HotkeyEnabled);
        writer.WriteBoolean("ignoreLookingAway", settings.IgnoreLookingAway);
        writer.WriteString("jumpTarget", Name(settings.JumpTarget));
        writer.WriteBoolean("learnFromMouse", settings.LearnFromMouse);
        writer.WriteNumber("mouseGrace", settings.MouseGrace);
        writer.WriteBoolean("pauseOnBattery", settings.PauseOnBattery);
        writer.WriteString("responsiveness", Name(settings.Responsiveness));
        writer.WriteBoolean("sendWindowHotkey", settings.SendWindowHotkey);
        writer.WriteString("sensitivity", Name(settings.Sensitivity));
        writer.WriteBoolean("showJumpHighlight", settings.ShowJumpHighlight);
        writer.WriteBoolean("warpOnTouch", settings.WarpOnTouch);
        writer.WriteEndObject();
    }

    private static LookLeapSettings ReadSettings(JsonElement json)
    {
        Require(json, JsonValueKind.Object);
        var d = new LookLeapSettings();

        bool Flag(string key, bool fallback) =>
            json.TryGetProperty(key, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False
                ? value.GetBoolean()
                : fallback;
        string? Word(string key) =>
            json.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

        var grace = d.MouseGrace;
        if (json.TryGetProperty("mouseGrace", out var storedGrace) && storedGrace.ValueKind == JsonValueKind.Number
            && storedGrace.TryGetDouble(out var seconds))
        {
            grace = seconds;
        }

        return new LookLeapSettings
        {
            Enabled = Flag("enabled", d.Enabled),
            CameraID = Word("cameraID") ?? d.CameraID,
            Responsiveness = EnumNamed<Responsiveness>(Word("responsiveness")) ?? d.Responsiveness,
            JumpTarget = EnumNamed<JumpTarget>(Word("jumpTarget")) ?? d.JumpTarget,
            ShowJumpHighlight = Flag("showJumpHighlight", d.ShowJumpHighlight),
            FocusWindowAfterJump = Flag("focusWindowAfterJump", d.FocusWindowAfterJump),
            IgnoreLookingAway = Flag("ignoreLookingAway", d.IgnoreLookingAway),
            MouseGrace = double.IsFinite(grace) ? Numbers.Min(Numbers.Max(grace, 0), 10) : d.MouseGrace,
            HotkeyEnabled = Flag("hotkeyEnabled", d.HotkeyEnabled),
            Sensitivity = EnumNamed<Sensitivity>(Word("sensitivity")) ?? d.Sensitivity,
            PauseOnBattery = Flag("pauseOnBattery", d.PauseOnBattery),
            CheckForUpdates = Flag("checkForUpdates", d.CheckForUpdates),
            LearnFromMouse = Flag("learnFromMouse", d.LearnFromMouse),
            // Settings saved before these switches existed do not have the keys:
            // every one of them is then off.
            WarpOnTouch = Flag("warpOnTouch", d.WarpOnTouch),
            FollowInside = Flag("followInside", d.FollowInside),
            BlinkScroll = Flag("blinkScroll", d.BlinkScroll),
            SendWindowHotkey = Flag("sendWindowHotkey", d.SendWindowHotkey),
        };
    }

    // Calibration profile

    private static void Write(Utf8JsonWriter writer, CalibrationProfile profile)
    {
        writer.WriteStartObject();
        writer.WriteString("cameraID", profile.CameraID);
        // Whole seconds in universal time, the form the Mac app writes.
        writer.WriteString(
            "createdAt",
            profile.CreatedAt.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture));
        writer.WriteString("layoutSignature", profile.LayoutSignature);
        if (profile.LearnedShift is { } shift) Write(writer, "learnedShift", shift);
        writer.WritePropertyName("model");
        Write(writer, profile.Model);
        writer.WritePropertyName("quality");
        Write(writer, profile.Quality);
        writer.WriteNumber("version", profile.Version);
        writer.WriteEndObject();
    }

    private static CalibrationProfile ReadProfile(JsonElement json)
    {
        Require(json, JsonValueKind.Object);
        // A date and time of day with a time zone, as in "2027-01-15T08:00:00Z".
        // Nothing else is taken for a date.
        var created = DateTimeOffset.ParseExact(
            String(json, "createdAt"),
            ["yyyy-MM-dd'T'HH:mm:ssK", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK"],
            CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal);
        return new CalibrationProfile(
            String(json, "layoutSignature"), String(json, "cameraID"), created,
            ReadModel(json.GetProperty("model")), ReadQuality(json.GetProperty("quality")))
        {
            Version = Whole(json, "version"),
            LearnedShift = json.TryGetProperty("learnedShift", out var shift) && shift.ValueKind != JsonValueKind.Null
                ? NumberList(shift)
                : null,
        };
    }

    private static void Write(Utf8JsonWriter writer, CalibrationQuality quality)
    {
        writer.WriteStartObject();
        writer.WriteNumber("accuracy", quality.Accuracy);
        writer.WriteString("featureSet", quality.FeatureSet);
        writer.WriteString("grade", Name(quality.Grade));
        writer.WriteStartObject("perScreen");
        foreach (var key in quality.PerScreen.Keys.Order(StringComparer.Ordinal))
        {
            writer.WriteNumber(key, quality.PerScreen[key]);
        }
        writer.WriteEndObject();
        writer.WriteEndObject();
    }

    private static CalibrationQuality ReadQuality(JsonElement json)
    {
        Require(json, JsonValueKind.Object);
        var perScreen = new Dictionary<string, double>();
        var stored = json.GetProperty("perScreen");
        Require(stored, JsonValueKind.Object);
        foreach (var entry in stored.EnumerateObject()) perScreen[entry.Name] = Number(entry.Value);
        var grade = EnumNamed<CalibrationGrade>(String(json, "grade"))
            ?? throw new FormatException("unknown calibration grade");
        return new CalibrationQuality(Number(json.GetProperty("accuracy")), perScreen, grade, String(json, "featureSet"));
    }

    // Model

    private static void Write(Utf8JsonWriter writer, GazeModel model)
    {
        writer.WriteStartObject();
        writer.WriteStartArray("activeFeatures");
        foreach (var feature in model.ActiveFeatures) writer.WriteNumberValue(feature);
        writer.WriteEndArray();
        writer.WriteString("featureSetName", model.FeatureSetName);
        writer.WriteStartArray("regions");
        foreach (var region in model.Regions) Write(writer, region);
        writer.WriteEndArray();
        Write(writer, "scale", model.Scale);
        writer.WriteStartArray("targets");
        foreach (var target in model.Targets) Write(writer, target);
        writer.WriteEndArray();
        writer.WriteNumber("typicalSpan", model.TypicalSpan);
        writer.WriteEndObject();
    }

    private static GazeModel ReadModel(JsonElement json)
    {
        Require(json, JsonValueKind.Object);
        return new GazeModel(
            Items(json, "targets").Select(ReadTargetStats).ToArray(),
            Items(json, "regions").Select(ReadRegion).ToArray(),
            Items(json, "activeFeatures").Select(Whole).ToArray(),
            NumberList(json.GetProperty("scale")),
            String(json, "featureSetName"),
            Number(json.GetProperty("typicalSpan")));
    }

    private static void Write(Utf8JsonWriter writer, ScreenRegion region)
    {
        writer.WriteStartObject();
        Write(writer, "alongU", region.AlongU);
        Write(writer, "alongV", region.AlongV);
        writer.WriteStartArray("dots");
        foreach (var dot in region.Dots) Write(writer, null, dot);
        writer.WriteEndArray();
        writer.WriteBoolean("isPatch", region.IsPatch);
        Write(writer, "origin", region.Origin);
        writer.WriteString("screenID", region.ScreenID);
        writer.WriteEndObject();
    }

    private static ScreenRegion ReadRegion(JsonElement json)
    {
        Require(json, JsonValueKind.Object);
        return new ScreenRegion(
            String(json, "screenID"), NumberList(json.GetProperty("origin")), NumberList(json.GetProperty("alongU")),
            NumberList(json.GetProperty("alongV")), Flag(json, "isPatch"), Items(json, "dots").Select(NumberList));
    }

    private static void Write(Utf8JsonWriter writer, TargetStats stats)
    {
        writer.WriteStartObject();
        writer.WriteNumber("count", stats.Count);
        writer.WriteBoolean("learned", stats.Learned);
        Write(writer, "mean", stats.Mean);
        writer.WriteString("screenID", stats.ScreenID);
        writer.WriteNumber("u", stats.U);
        writer.WriteNumber("v", stats.V);
        Write(writer, "variance", stats.Variance);
        writer.WriteEndObject();
    }

    private static TargetStats ReadTargetStats(JsonElement json)
    {
        Require(json, JsonValueKind.Object);
        // Profiles saved before learned dots existed do not have this key.
        // Every dot in them came from a calibration.
        var learned = json.TryGetProperty("learned", out var mark) && mark.ValueKind == JsonValueKind.True;
        return new TargetStats(
            String(json, "screenID"), Number(json.GetProperty("u")), Number(json.GetProperty("v")),
            NumberList(json.GetProperty("mean")), NumberList(json.GetProperty("variance")), Whole(json, "count"), learned);
    }

    // Statistics

    private static void Write(Utf8JsonWriter writer, JumpStats stats)
    {
        writer.WriteStartObject();
        writer.WriteNumber("confirmed", stats.Confirmed);
        writer.WriteNumber("jumps", stats.Jumps);
        writer.WriteNumber("manualCrossings", stats.ManualCrossings);
        writer.WriteNumber("undone", stats.Undone);
        writer.WriteEndObject();
    }

    private static JumpStats ReadJumpStats(JsonElement json)
    {
        Require(json, JsonValueKind.Object);
        return new JumpStats(
            Whole(json, "jumps"), Whole(json, "undone"), Whole(json, "confirmed"), Whole(json, "manualCrossings"));
    }

    private static void Write(Utf8JsonWriter writer, AssistStats stats)
    {
        writer.WriteStartObject();
        writer.WriteNumber("follows", stats.Follows);
        writer.WriteNumber("gazeLandings", stats.GazeLandings);
        writer.WriteNumber("scrollSessions", stats.ScrollSessions);
        writer.WriteNumber("warps", stats.Warps);
        writer.WriteEndObject();
    }

    private static AssistStats ReadAssistStats(JsonElement json)
    {
        Require(json, JsonValueKind.Object);
        return new AssistStats(
            Whole(json, "gazeLandings"), Whole(json, "warps"), Whole(json, "scrollSessions"), Whole(json, "follows"));
    }

    // Small pieces

    private static void Write(Utf8JsonWriter writer, string? name, IReadOnlyList<double> values)
    {
        if (name is null) writer.WriteStartArray();
        else writer.WriteStartArray(name);
        foreach (var value in values) writer.WriteNumberValue(value);
        writer.WriteEndArray();
    }

    private static void Require(JsonElement json, JsonValueKind kind)
    {
        if (json.ValueKind != kind) throw new FormatException($"expected {kind}, found {json.ValueKind}");
    }

    private static string String(JsonElement json, string key)
    {
        var value = json.GetProperty(key);
        Require(value, JsonValueKind.String);
        return value.GetString()!;
    }

    private static bool Flag(JsonElement json, string key)
    {
        var value = json.GetProperty(key);
        if (value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
        {
            throw new FormatException($"expected true or false for {key}");
        }
        return value.GetBoolean();
    }

    private static double Number(JsonElement json)
    {
        Require(json, JsonValueKind.Number);
        return json.GetDouble();
    }

    private static int Whole(JsonElement json, string key) => Whole(json.GetProperty(key));

    private static int Whole(JsonElement json)
    {
        Require(json, JsonValueKind.Number);
        if (json.TryGetInt32(out var whole)) return whole;
        // "3.0" is still three.
        var value = json.GetDouble();
        if (value != Math.Floor(value) || Math.Abs(value) > int.MaxValue) throw new FormatException("expected a whole number");
        return (int)value;
    }

    private static IEnumerable<JsonElement> Items(JsonElement json, string key)
    {
        var value = json.GetProperty(key);
        Require(value, JsonValueKind.Array);
        return value.EnumerateArray();
    }

    private static double[] NumberList(JsonElement json)
    {
        Require(json, JsonValueKind.Array);
        return json.EnumerateArray().Select(Number).ToArray();
    }
}
