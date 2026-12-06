using System.Text.Json;
using System.Text.Json.Nodes;

namespace BluRayGeometryCalibration;

/// <summary>
/// Writes DiscImageStudio schema-v4 preset data. The standalone tool has no DIS dependency;
/// this only reproduces the documented JSON shape (bluRayPresets entries) so the result can be
/// merged into %LOCALAPPDATA%\DiscImageStudio\disc-presets.json.
/// </summary>
public static class DisPreset
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static JsonObject CreatePreset(CalibrationResult result, DiscProfile profile, string? id = null)
    {
        string presetId = id ?? "read-timing-" + DateTime.UtcNow.ToString("yyyyMMddHHmmss");
        return new JsonObject
        {
            ["id"] = presetId,
            ["displayName"] = "BD read-timing",
            ["description"] = string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"Read-timing calibration: inner {result.InnerRadiusMm:F4} mm, outer {result.OuterRadiusMm:F4} mm, rms {result.RmsResidualMm:F4} mm."),
            ["totalSectors"] = profile.TotalSectors,
            ["usableSectors"] = profile.TotalSectors,
            ["innerRadiusMm"] = result.InnerRadiusMm,
            ["outerRadiusMm"] = result.OuterRadiusMm,
            ["invertMapping"] = false,
            // The constant-pitch fit is the validated model; cubic coefficients are 0.
            ["pitchLinear"] = 0.0,
            ["pitchQuadratic"] = 0.0,
            ["pitchCubic"] = 0.0,
        };
    }

    public static JsonObject CreateDocument(JsonObject preset) => new()
    {
        ["schemaVersion"] = 4,
        ["cdPresets"] = new JsonArray(),
        ["dvdPresets"] = new JsonArray(),
        ["bluRayPresets"] = new JsonArray(preset.DeepClone()),
    };

    public static void WriteFragment(string path, JsonObject preset)
        => File.WriteAllText(path, CreateDocument(preset).ToJsonString(Options));

    /// <summary>Merges (or replaces by id) into an existing DIS user-preset file, with a backup.</summary>
    public static string Merge(string path, JsonObject preset)
    {
        JsonObject root;
        string backup = "";
        if (File.Exists(path))
        {
            root = JsonNode.Parse(File.ReadAllText(path)) as JsonObject
                ?? throw new InvalidOperationException("Existing preset file is not a JSON object.");
            backup = path + "." + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".bak";
            File.Copy(path, backup, true);
        }
        else
        {
            root = new JsonObject
            {
                ["schemaVersion"] = 4,
                ["cdPresets"] = new JsonArray(),
                ["dvdPresets"] = new JsonArray(),
            };
        }

        if (root["bluRayPresets"] is not JsonArray presets)
        {
            presets = new JsonArray();
            root["bluRayPresets"] = presets;
        }
        string id = preset["id"]!.GetValue<string>();
        for (int i = presets.Count - 1; i >= 0; i--)
        {
            if (presets[i]?["id"]?.GetValue<string>() == id) presets.RemoveAt(i);
        }
        presets.Add(preset.DeepClone());
        if (root["schemaVersion"] is null) root["schemaVersion"] = 4;
        File.WriteAllText(path, root.ToJsonString(Options));
        return backup;
    }
}
