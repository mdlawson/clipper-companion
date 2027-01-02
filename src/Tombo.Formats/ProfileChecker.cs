using System.Text.Json;

namespace Tombo.Formats;

/// <summary>
/// Finds the mistakes in a profile file that somebody wrote by hand. Opening a file stops at the first one. This tries each setting on its own, so that all of them
/// can be corrected at once, and then the whole file.
/// </summary>
public static class ProfileChecker
{
    // The settings of one thing each. Names that aren't here would be ignored when the file is opened, so a typing mistake would go unnoticed.
    private static readonly Dictionary<string, string[]> EntryNames = new()
    {
        ["rapidTrigger"] = ["press", "release", "continuous"], ["tapHold"] = ["tap", "hold", "holdMs", "holdOnOtherKey"],
        ["macros"] = ["steps", "text", "whileHeld"], ["multiAction"] = ["deepAt", "actions"],
        ["controller"] = ["curve", "points", "square", "deeperWins", "diagonal"],
    };

    private static readonly Dictionary<string, string[]> SectionNames = new()
    {
        ["lighting"] = ["keys", "layers"], ["pressDistance"] = ["default", "keys"], ["flashTap"] = ["on", "keys", "mode", "colour"], ["controller"] = ["leftStick", "rightStick", "leftTrigger", "rightTrigger"],
    };

    private static readonly string[] ByKey = ["rapidTrigger", "indicators", "tapHold", "remap", "macros", "multiAction", "controller"];
    private static readonly string[] LayerNames = ["effect", "flags", "speed", "direction", "colours", "keys"];

    /// <summary>What is wrong, with the place in front. Empty when the app can open the file for <paramref name="basis"/>.</summary>
    /// <param name="basis">A profile of the same layout that the settings would go into.</param>
    public static IReadOnlyList<string> Problems(string text, StoredProfile basis)
    {
        JsonDocument json;
        try
        {
            json = JsonDocument.Parse(text);
        }
        catch (JsonException e)
        {
            return [$"This is not valid JSON, near line {e.LineNumber + 1}, character {e.BytePositionInLine + 1}."];
        }

        using (json)
        {
            if (json.RootElement.ValueKind != JsonValueKind.Object)
            {
                return ["This is not a Tombo profile file."];
            }

            JsonProperty[] sections = [.. json.RootElement.EnumerateObject()];
            JsonProperty[] header = [.. sections.Where(section => section.Name is "format" or "version")];
            if (ProblemOf(FileWith(header), basis) is { } notOurs)
            {
                return [notOurs];
            }

            var problems = new List<string>(Twice("", sections));
            string press = "";
            foreach (JsonProperty section in sections.Except(header).Where(section => section.Value.ValueKind != JsonValueKind.Null))
            {
                problems.AddRange(NameProblems(section));
                string[] found = [.. Pieces(section).Select(piece => ProblemOf(FileWith(header, piece.Json, section.Name == "multiAction" ? press : ""), basis) is { } problem
                    ? problem.StartsWith(section.Name, StringComparison.Ordinal) ? problem : $"{piece.Place}: {problem}" : null).OfType<string>()];
                problems.AddRange(found);
                if (section.Name == "pressDistance" && found.Length == 0)
                {
                    press = Text(section.Name, section.Value); // a deep press has to be below it
                }
            }

            return problems.Count > 0 ? [.. problems.Distinct()] : ProblemOf(text, basis) is { } together ? [together] : [];
        }
    }

    private static string? ProblemOf(string text, StoredProfile basis)
    {
        try
        {
            ProfileEditor.Apply(basis, ProfileDocument.Parse(text));
            return null;
        }
        catch (InvalidDataException e)
        {
            return e.Message;
        }
    }

    private static IEnumerable<(string Place, string Json)> Pieces(JsonProperty section)
    {
        (string name, JsonElement value) = (section.Name, section.Value);
        if (value.ValueKind != JsonValueKind.Object)
        {
            return [(name, Text(name, value))];
        }

        if (ByKey.Contains(name))
        {
            return value.EnumerateObject().Select(entry => ($"{name}: {entry.Name}", Text(name, $"{{{Text(entry.Name, entry.Value)}}}")));
        }

        if (name is "pressDistance" or "lighting" && value.TryGetProperty("keys", out JsonElement keys) && keys.ValueKind == JsonValueKind.Object && keys.EnumerateObject().Any())
        {
            return
            [
                .. value.TryGetProperty("default", out JsonElement usual) ? [($"{name}: default", Text(name, $"{{{Text("default", usual)}}}"))] : ((string, string)[])[],
                .. keys.EnumerateObject().Select(entry => ($"{name}: {entry.Name}", Text(name, $"{{\"keys\":{{{Text(entry.Name, entry.Value)}}}}}"))),
            ];
        }

        if (name == "lighting" && value.TryGetProperty("layers", out JsonElement layers) && layers.ValueKind == JsonValueKind.Array && layers.GetArrayLength() > 0)
        {
            return layers.EnumerateArray().Select((layer, i) => ($"{name}: layer {i + 1}", Text(name, $"{{\"layers\":[{layer.GetRawText()}]}}")));
        }

        return [(name, Text(name, value))];
    }

    private static IEnumerable<string> NameProblems(JsonProperty section)
    {
        (string name, JsonElement value) = (section.Name, section.Value);
        if (value.ValueKind != JsonValueKind.Object)
        {
            return [];
        }

        string[] problems = [.. Twice($"{name}: ", value.EnumerateObject())];
        if (SectionNames.TryGetValue(name, out string[]? known))
        {
            problems = [.. problems, .. Unknown(name, value, known)];
            if (name == "controller")
            {
                return [.. problems, .. value.EnumerateObject().SelectMany(entry => Unknown($"{name}: {entry.Name}", entry.Value, entry.Name.EndsWith("Trigger", StringComparison.Ordinal) ? EntryNames[name][..2] : EntryNames[name]))];
            }

            if (name != "flashTap" && value.TryGetProperty("keys", out JsonElement keys) && keys.ValueKind == JsonValueKind.Object)
            {
                problems = [.. problems, .. Twice($"{name}: ", keys.EnumerateObject())];
            }

            if (name == "lighting" && value.TryGetProperty("layers", out JsonElement layers) && layers.ValueKind == JsonValueKind.Array)
            {
                problems =
                [
                    .. problems, .. value.TryGetProperty("keys", out _) ? ["lighting: it has both \"keys\" and \"layers\". Only one of them can be used."] : (string[])[],
                    .. layers.EnumerateArray().SelectMany((layer, i) => Unknown($"{name}: layer {i + 1}", layer, LayerNames)),
                ];
            }
        }
        else if (EntryNames.TryGetValue(name, out known))
        {
            problems = [.. problems, .. value.EnumerateObject().SelectMany(entry => Unknown($"{name}: {entry.Name}", entry.Value, known))];
        }

        return problems;
    }

    private static IEnumerable<string> Unknown(string place, JsonElement value, string[] known) => value.ValueKind != JsonValueKind.Object ? []
        : value.EnumerateObject().Where(entry => !known.Contains(entry.Name)).Select(entry => $"{place}: \"{entry.Name}\" means nothing here. It can have {string.Join(", ", known)}.");

    /// <summary>The last of two would count, silently. Names of keys may differ in case.</summary>
    private static IEnumerable<string> Twice(string place, IEnumerable<JsonProperty> entries) =>
        entries.GroupBy(entry => entry.Name.Trim(), StringComparer.OrdinalIgnoreCase).Where(group => group.Count() > 1).Select(group => $"{place}\"{group.Key}\" is there twice.");

    private static string FileWith(IEnumerable<JsonProperty> header, params IEnumerable<string> sections) =>
        $"{{{string.Join(",", [.. header.Select(entry => Text(entry.Name, entry.Value)), .. sections.Where(section => section.Length > 0)])}}}";

    private static string Text(string name, JsonElement value) => Text(name, value.GetRawText());

    private static string Text(string name, string json) => $"{JsonSerializer.Serialize(name)}:{json}";
}
