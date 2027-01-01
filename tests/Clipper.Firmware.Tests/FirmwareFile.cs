using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;

namespace Clipper.Firmware.Tests;

/// <summary>Corsair's firmware of one keyboard. It is downloaded once, into a folder that git ignores, and never becomes part of this project.</summary>
/// <param name="product">The name that Corsair's files start with.</param>
/// <param name="hash">The SHA-256 of the program, so that the addresses in the emulators are right.</param>
internal sealed class FirmwareFile(string product, string version, string hash)
{
    private (byte[]? Contents, string? Problem)? _loaded;
    private readonly Lock _loading = new();

    public static FirmwareFile Clipper { get; } = new("CLIPPERPROMINI60", "2.0.70", "1d9c26aa9f969ee08397d30f40e25ccbc10618a6aec0fb6f89b3d41462a0b142");

    public static FirmwareFile Vanguard { get; } = new("VANGUARDPRO96", "2.8.171", "72131be2bb9509a609067d5ceb76575fb023fdef0e9f968108064351b9ae87f7");

    /// <summary>Why the tests with this firmware can't run, or null.</summary>
    public string? Problem => Loaded.Problem;

    public byte[] Contents => Loaded.Contents ?? throw new InvalidOperationException(Problem);

    private (byte[]? Contents, string? Problem) Loaded
    {
        get
        {
            lock (_loading)
            {
                return _loaded ??= Load();
            }
        }
    }

    private string Url => $"https://www.corsair.com/firmware-storage/firmware/public/fw/{product}_{version}.zip";

    private (byte[]? Contents, string? Problem) Load()
    {
        string folder = Path.Combine(Path.GetDirectoryName(ThisFile())!, ".cache");
        string zipPath = Path.Combine(folder, Path.GetFileName(Url));
        try
        {
            if (!File.Exists(zipPath))
            {
                byte[] download = Download();
                Directory.CreateDirectory(folder);
                File.WriteAllBytes(zipPath, download);
            }

            using ZipArchive zip = ZipFile.OpenRead(zipPath);
            using Stream? entry = zip.GetEntry($"{product}_App_v{version}.bin")?.Open();
            using var contents = new MemoryStream();
            entry?.CopyTo(contents);
            return Convert.ToHexStringLower(SHA256.HashData(contents.ToArray())) == hash
                ? (contents.ToArray(), null)
                : (null, $"NOT CHECKED against the firmware: {zipPath} is not firmware {version} as it was tested. Delete it and try again.");
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return (null, $"NOT CHECKED against the firmware: {e.Message} To get it by hand, open {Url} in a browser and save the file as {zipPath}.");
        }
    }

    private byte[] Download()
    {
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("clipper-companion-tests");
        return client.GetByteArrayAsync(new Uri(Url)).GetAwaiter().GetResult();
    }

    private static string ThisFile([CallerFilePath] string path = "") => path;
}
