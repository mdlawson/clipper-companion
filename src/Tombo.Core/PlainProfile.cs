using Tombo.Core.Simulation;
using Tombo.Formats;

namespace Tombo.Core;

/// <summary>A profile with standard keys and distances, made without a keyboard. For checking and describing profile files, never for storing.</summary>
public static class PlainProfile
{
    public static StoredProfile For(KeyLayout layout) =>
        NewProfiles.Plain(StoredProfile.ReadAll(SimulatedKeyboard.WithSampleProfiles(model: layout.Model).Files, layout).Select(entry => entry.Profile).OfType<StoredProfile>().First(profile => profile.Document.CanChangeActions), "Profile");
}
