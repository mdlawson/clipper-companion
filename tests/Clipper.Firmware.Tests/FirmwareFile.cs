using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;

namespace Clipper.Firmware.Tests;

/// <summary>Corsair's firmware 2.0.70. It is downloaded once, into a folder that git ignores, and never becomes part of this project.</summary>
internal static class FirmwareFile
{
    private const string Url = "https://www.corsair.com/firmware-storage/firmware/public/fw/CLIPPERPROMINI60_2.0.70.zip";
    private const string Name = "CLIPPERPROMINI60_App_v2.0.70.bin";
    private const string Hash = "1d9c26aa9f969ee08397d30f40e25ccbc10618a6aec0fb6f89b3d41462a0b142";

    private static readonly Lazy<(byte[]? Contents, string? Problem)> Loaded = new(Load);

    /// <summary>Why the firmware tests can't run, or null.</summary>
    public static string? Problem => Loaded.Value.Problem;

    public static byte[] Contents => Loaded.Value.Contents ?? throw new InvalidOperationException(Problem);

    private static (byte[]? Contents, string? Problem) Load()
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
            using Stream? entry = zip.GetEntry(Name)?.Open();
            using var contents = new MemoryStream();
            entry?.CopyTo(contents);
            return Convert.ToHexStringLower(SHA256.HashData(contents.ToArray())) == Hash
                ? (contents.ToArray(), null)
                : (null, $"NOT CHECKED against the firmware: {zipPath} is not firmware 2.0.70 as it was tested. Delete it and try again.");
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return (null, $"NOT CHECKED against the firmware: {e.Message} To get it by hand, open {Url} in a browser and save the file as {zipPath}.");
        }
    }

    private static byte[] Download()
    {
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("clipper-companion-tests");
        return client.GetByteArrayAsync(new Uri(Url)).GetAwaiter().GetResult();
    }

    private static string ThisFile([CallerFilePath] string path = "") => path;
}
