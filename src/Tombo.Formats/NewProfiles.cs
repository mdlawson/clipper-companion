using System.Text;

namespace Tombo.Formats;

/// <summary>Makes the contents of a new profile from one that the keyboard already has.</summary>
public static class NewProfiles
{
    public static StoredProfile Copy(StoredProfile profile, string name) => ProfileEditor.Apply(profile, new ProfileDocument { Name = name });

    /// <summary>Standard keys and distances, and a moving rainbow. The colours of the indicators stay as they are in <paramref name="basis"/>.</summary>
    public static StoredProfile Plain(StoredProfile basis, string name)
    {
        ProfileDocument document = ProfileDocument.Parse("""
            {
              "format": "tombo-profile", "version": 1,
              "lighting": { "layers": [ { "effect": "rainbow wave", "flags": 0, "speed": 4, "direction": 4, "colours": [], "keys": "all" } ] },
              "pressDistance": { "default": 2, "keys": {} },
              "rapidTrigger": {}, "tapHold": {}, "remap": {}, "macros": {}, "tapLock": [], "multiAction": {}
            }
            """);
        document.Name = name;
        document.FlashTap = basis.Document.FlashTap is { } flashTap ? flashTap with { IsOn = false } : null;
        document.Controller = basis.Document.Controller is null ? null : ControllerSettings.Standard;
        return ProfileEditor.Apply(basis, document);
    }

    /// <summary>The name itself, or with a number when there is one like it. Shortened to what the keyboard has room for.</summary>
    public static string FreeName(string name, IEnumerable<string> taken, KeyboardModel model)
    {
        HashSet<string> names = [.. taken];
        for (int i = 2; names.Contains(name); i++)
        {
            string number = $" {i}";
            string candidate = Shorten(name, model.MaxNameBytes - number.Length) + number;
            if (!names.Contains(candidate))
            {
                return candidate;
            }
        }

        return name;
    }

    private static string Shorten(string name, int room)
    {
        while (Encoding.UTF8.GetByteCount(name) > room)
        {
            name = name[..^(name.Length > 1 && char.IsLowSurrogate(name[^1]) ? 2 : 1)];
        }

        return name.TrimEnd();
    }
}
