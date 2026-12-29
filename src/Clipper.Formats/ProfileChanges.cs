namespace Clipper.Formats;

/// <summary>The words for what an edited profile changes. Every line says what a setting will be.</summary>
public static class ProfileChanges
{
    /// <summary>One line per change, in the order of the views. Empty when nothing changed.</summary>
    public static IReadOnlyList<Detail> Describe(ProfileDocument before, ProfileDocument after, bool isIso)
    {
        string[] board = [.. Keys.OnBoard(isIso).Order().Select(Keys.Label)];
        return
        [
            .. before.HasSame("name", after) || after.Name is null ? (Detail[])[] : [new("Name", after.Name)],
            .. before.HasSame("lighting", after) || after.Lighting is null ? [] : Lighting(before.Lighting?.VisibleColours(isIso), after.Lighting, board),
            .. Indicators(before.Indicators, after.Indicators),
            .. ByKey(before, after, OwnAction).Select(line => new Detail(line.Name, line.Value)),
            .. ByKey(before, after, FnAction).Select(line => new Detail($"Fn+{line.Name}", line.Value)),
            .. after.Press is { } press ? Grouped(board, key => before.Press?.Of(key), press.Of, "Press distance", mm => $"{mm:0.0} mm") : [],
            .. after.RapidTrigger is null ? [] : Grouped(board, key => Rapid(before, key), key => Rapid(after, key), "Rapid Trigger", text => text!),
            .. before.HasSame("flashTap", after) || after.FlashTap is not { } tap ? [] : (Detail[])[new("FlashTap", Words(tap), tap.IsOn || before.FlashTap?.Colour != tap.Colour ? Rgba.Parse(tap.Colour) : null)],
        ];
    }

    private static IEnumerable<Detail> Lighting(KeyMap<string>? before, LightingSettings after, string[] board)
    {
        if (after.Layers is { } layers)
        {
            foreach (LayerSettings layer in layers)
            {
                yield return new("Lighting", layer.Keys is null ? $"{layer.Effect} on all keys" : $"{layer.Effect} on {layer.Keys.Count} keys");
            }

            yield break;
        }

        string? Before(string key) => before?.TryGet(key, out string? colour) == true ? colour : null;
        string? After(string key) => after.Keys?.TryGet(key, out string? colour) == true ? colour : null;
        bool wasAnimated = before is null;
        foreach (var group in board.Where(key => wasAnimated || Before(key) != After(key)).GroupBy(After))
        {
            yield return group.Key is null
                ? new("No light", KeyList(group, board))
                : new($"Colour {Rgba.Parse(group.Key)}", KeyList(group, board), Rgba.Parse(group.Key));
        }
    }

    private static IEnumerable<Detail> Indicators(KeyMap<string>? before, KeyMap<string>? after)
    {
        foreach ((string name, string colour) in after ?? [])
        {
            if (before?.TryGet(name, out string? old) != true || old != colour)
            {
                yield return new($"{ProfileDescriptions.IndicatorName(name)} indicator", Rgba.Parse(colour).ToString(), Rgba.Parse(colour));
            }
        }
    }

    private static IEnumerable<(string Name, string Value)> ByKey(ProfileDocument before, ProfileDocument after, Func<ProfileDocument, string, string> action) =>
        after.CanChangeActions
            ? Keys.OnBoard(isIso: true).Union(Keys.OnBoard(isIso: false)).Order().Select(Keys.Label).Distinct()
                .Select(key => (Name: key, Before: action(before, key), After: action(after, key)))
                .Where(line => line.Before != line.After).Select(line => (line.Name, line.After.Split('\0')[0]))
            : [];

    // After a zero character come details that must count as a change but are private or too long to show.
    private static string OwnAction(ProfileDocument document, string key) =>
        document.TapHold?.TryGet(key, out TapHoldSettings? both) == true
            ? $"tap sends {both!.Tap}, hold sends {both.Hold} after {both.HoldMs} ms{(both.IsHeldByOtherKey ? " or when another key is pressed" : "")}"
        : document.TapLock?.Contains(key) == true ? "Tap Lock"
        : document.MultiAction?.TryGet(key, out MultiActionSettings? multi) == true
            ? $"{multi!.Actions.Count} action{(multi.Actions.Count == 1 ? "" : "s")}\0{multi.DeepAt}{string.Join(";", multi.Actions)}"
        : Action(document, key);

    private static string FnAction(ProfileDocument document, string key) => Action(document, "Fn+" + key);

    private static string Action(ProfileDocument document, string name) =>
        document.Remap?.TryGet(name, out string? sends) == true ? sends == ProfileDocument.Nothing ? "does nothing" : $"sends {sends}"
        : document.Macros?.TryGet(name, out MacroSettings? macro) == true
            ? $"{(macro!.Text is null ? "macro" : "types text")}\0{macro.IsWhileHeld}{macro.Text}{string.Join(";", macro.Steps ?? [])}"
        : "its normal job";

    private static string? Rapid(ProfileDocument document, string key) =>
        document.RapidTrigger?.TryGet(key, out RapidTriggerSettings? rapid) == true
            ? $"press {rapid!.Press:0.0} mm, release {rapid.Release:0.0} mm{(rapid.IsContinuous ? ", continuous" : "")}" : "off";

    private static string Words(FlashTapSettings tap) => !tap.IsOn ? "off"
        : $"{tap.FirstKey} and {tap.SecondKey}, {tap.Mode switch { "last" => "the last key wins", "first" => "the first key wins", _ => "neither is sent" }}";

    private static IEnumerable<Detail> Grouped<T>(string[] board, Func<string, T> before, Func<string, T> after, string what, Func<T, string> words) =>
        board.Where(key => !Equals(before(key), after(key))).GroupBy(after).Select(group => new Detail(what, $"{words(group.Key)}: {KeyList(group, board)}"));

    private static string KeyList(IEnumerable<string> keys, string[] board) =>
        keys.ToArray() is var list && list.Length == board.Length ? "all keys" : string.Join(", ", list);
}
