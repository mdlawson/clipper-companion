using System.Text.RegularExpressions;
using Tombo.Cli;
using Tombo.Core.Simulation;
using Tombo.Formats;

namespace Tombo.Core.Tests;

public sealed partial class CommandLineTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("tombo-cli-").FullName;
    private readonly List<string> _opened = [];

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void TheExampleInTheHelpIsFine()
    {
        Assert.Contains("\"name\": \"Shooter\"", Run("--help").Output);
        (int code, string output, string errors) = Run("check", Save(HelpTexts.Example));
        Assert.Equal((0, ""), (code, errors));
        Assert.StartsWith("OK. The app can open this file.", output);
        Assert.Contains("there is no program", output); // the path in the example is made up
    }

    /// <summary>An agent copies these, so each has to work as it is.</summary>
    [Fact]
    public void EveryExampleOfASectionIsFine()
    {
        string help = Run("help", "format").Output;
        MatchCollection examples = SectionPattern().Matches(help);
        foreach (string section in (string[])["pressDistance", "rapidTrigger", "flashTap", "remap", "tapHold", "tapLock", "multiAction", "macros", "lighting", "indicators"])
        {
            string example = Assert.Single(examples, match => match.Groups[1].Value == section).Groups[2].Value;
            (int code, _, string errors) = Run("check", Save(File($"\"{section}\": {example}")));
            Assert.Equal((section, 0, ""), (section, code, errors));
        }

        string controller = Assert.Single(examples, match => match.Groups[1].Value == "controller").Groups[2].Value;
        Assert.Equal(0, Run("check", Save(File($"\"controller\": {controller}, \"remap\": {{ \"W\": \"Left stick up\" }}", version: 3))).Code);

        string layer = LayerPattern().Match(help).Value;
        Assert.Equal(0, Run("check", Save(File($"\"lighting\": {{ \"layers\": [{layer}] }}"))).Code);
    }

    [Fact]
    public void TheHelpNamesEverySettingAndKey()
    {
        string help = Run("help", "format").Output;
        Assert.All(Keys.SendNames, name => Assert.Contains(name, help));
        Assert.All(KeyboardModel.Clipper.Iso.Keys.Select(Keys.Label), name => Assert.Contains(name, help));
        Assert.All(AnimatedEffect.All, effect => Assert.Contains($"\"{effect.Name}\"", help));
        Assert.All(ControllerTargets.Names, name => Assert.Contains(name, help));
        Assert.DoesNotContain("controller", Run("help", "format", "--keyboard=vanguard-pro-96").Output, StringComparison.OrdinalIgnoreCase);
        Assert.All((string[])["name", "note", "sources", "programs", "controller"], section => Assert.Contains($"\n\"{section}\" ", help));
    }

    [Fact]
    public void EveryMistakeIsFoundAtOnce()
    {
        string file = Save(File("""
            "pressDistance": { "default": 2.0, "keys": { "W": 0.05, "Up": 1.2, "S": 1.25 } },
            "rapidTrigger": { "A": { "press": 0.3 }, "D": { "press": 0.3, "release": 9, "relase": 0.3 } },
            "remap": { "Q": "Foo", "Fn": "A" },
            "macros": { "G": { "steps": ["A down"] } },
            "sources": ["example.com"],
            "programs": ["game.exe"],
            "colour": "red"
            """));
        (int code, string output, string errors) = Run("check", file);
        Assert.Equal((1, ""), (code, output));
        foreach (string place in (string[])["pressDistance: W: ", "pressDistance: Up: ", "pressDistance: S: ", "rapidTrigger: A: \"release\" is missing", "rapidTrigger: D: \"relase\" means nothing",
            "rapidTrigger: D: The Rapid Trigger release", "remap: Q: ", "remap: Fn: ", "macros: G: ", "sources: ", "programs: ", "colour: "])
        {
            Assert.Contains($"\n{place}", "\n" + errors);
        }

        Assert.Equal(13, errors.Trim().Split('\n').Length); // and the line that says where to read more
    }

    [Theory]
    [InlineData("""{ "format": "tombo-profile", "version": 2, }""", "not valid JSON, near line 1")]
    [InlineData("[]", "not a Tombo profile file")]
    [InlineData("""{ "format": "tombo-backup", "version": 1 }""", "not a Tombo profile file")]
    [InlineData("""{ "format": "tombo-profile", "version": 4 }""", "newer version")]
    [InlineData("""{ "format": "tombo-profile", "version": 1, "note": "Why" }""", "\"version\": 2")]
    [InlineData("""{ "format": "tombo-profile", "version": 2, "remap": { "W": "A", "w": "B" } }""", "there twice")]
    [InlineData("""{ "format": "tombo-profile", "version": 2, "remap": { "W": "A" }, "tapLock": ["W"] }""", "both remap and Tap Lock")]
    [InlineData("""{ "format": "tombo-profile", "version": 2, "programs": ["\\\\server\\share\\game.exe"] }""", "on a drive of this PC")]
    [InlineData("""{ "format": "tombo-profile", "version": 2, "sources": ["file:///C:/secret.txt"] }""", "web addresses")]
    public void AFileThatCannotBeUsedIsExplained(string text, string problem)
    {
        (int code, _, string errors) = Run("check", Save(text));
        Assert.Equal(1, code);
        Assert.Contains(problem, errors);
    }

    [Fact]
    public void AKeyOfOneLayoutIsPointedOut()
    {
        (int code, string output, string errors) = Run("check", Save(File("\"pressDistance\": { \"keys\": { \"#\": 1.0 } }")));
        Assert.Equal(0, code);
        Assert.StartsWith("Only on an ANSI keyboard: pressDistance: #: ", errors);
        Assert.Contains("ISO layout only", output);
    }

    [Fact]
    public void MacrosAndTextAreHiddenUnlessAskedFor()
    {
        string file = Save(File("\"macros\": { \"G\": { \"text\": \"secret words\" } }, \"remap\": { \"Q\": \"E\" }"));
        foreach (string[] options in (string[][])[[], ["--json"]])
        {
            (int code, string output, string errors) = Run(["show", file, .. options]);
            Assert.Equal(0, code);
            Assert.DoesNotContain("secret", output + errors);
            Assert.Contains("--macros", output + errors);
            Assert.Contains("secret words", Run(["show", file, "--macros", .. options]).Output);
        }

        Assert.Null(ProfileDocument.Parse(Run("show", file, "--json").Output).Macros); // so that they stay as they are on the keyboard
    }

    [Fact]
    public void ABackupShowsEachProfile()
    {
        string file;
        using (KeyboardSession session = KeyboardSession.Start(SimulatedKeyboard.WithSampleProfiles()))
        {
            file = Save(BackupReader.Read(session).ToJson());
        }

        (int code, string output, _) = Run("show", file);
        Assert.Equal(0, code);
        Assert.Contains("Profile 1: Everyday", output);
        Assert.Contains("Profile 2: Café 日本", output);
        Assert.DoesNotContain("Hello world", output);
        Assert.Equal(2, Run("show", file, "--json").Code);
        Assert.Equal("Café 日本", ProfileDocument.Parse(Run("show", file, "--json", "--profile=2").Output).Name);
        Assert.Equal(2, Run("show", file, "--profile=9").Code);
    }

    [Fact]
    public void OnlyAGoodFileIsOpened()
    {
        Assert.Equal(1, Run("open", Save(File("\"remap\": { \"Q\": \"Foo\" }"))).Code);
        Assert.Empty(_opened);

        string file = Save(HelpTexts.Example);
        Assert.Equal(0, Run("open", file).Code);
        Assert.Equal(file, SuggestedFile.Of(Assert.Single(_opened)));
        Assert.DoesNotContain("--simulate", _opened[0]);
    }

    [Theory]
    [InlineData(@"--suggest=""C:\My files\a b.json""", @"C:\My files\a b.json")]
    [InlineData(@"""C:\App\Tombo.App.exe"" --simulate --suggest=""C:\a.json""", @"C:\a.json")]
    [InlineData(@"""--suggest=C:\My files\a.json""", @"C:\My files\a.json")]
    [InlineData(@"--suggest=""a.json""", null)]
    [InlineData("--simulate", null)]
    [InlineData(null, null)]
    public void TheAppFindsTheFileInItsCommandLine(string? commandLine, string? file) => Assert.Equal(file, SuggestedFile.Of(commandLine));

    /// <summary>At a first start the app gets each argument by itself, without the quotes.</summary>
    [Theory]
    [InlineData(@"C:\a.json", "Tombo.App.exe", "--simulate", @"--suggest=C:\a.json")]
    [InlineData(@"C:\My files\a b.json", "Tombo.App.exe", @"--suggest=C:\My files\a b.json")]
    [InlineData(null, "Tombo.App.exe", "--suggest=a.json")]
    [InlineData(null, "Tombo.App.exe", "--simulate")]
    public void TheAppFindsTheFileAtAFirstStart(string? file, params string[] arguments) => Assert.Equal(file, SuggestedFile.Of(arguments));

    [Theory]
    [InlineData("save", "file.json")]
    [InlineData("check")]
    [InlineData("check", "a.json", "b.json")]
    [InlineData("check", "a.json", "--force")]
    public void WrongUsePointsToTheHelp(params string[] arguments)
    {
        (int code, _, string errors) = Run(arguments);
        Assert.Equal(2, code);
        Assert.Contains("--help", errors);
    }

    /// <summary>The tool can't reach a keyboard, whatever an agent does with it.</summary>
    [Fact]
    public void TheToolHasNoUsb() => Assert.DoesNotContain(typeof(Commands).Assembly.GetReferencedAssemblies(), assembly => assembly.Name is "Tombo.Hid" or "Tombo.ViewModels" or "Tombo.App");

    [Fact]
    public void AProfileForTheVanguardNeedsItsName()
    {
        string file = Save(File("\"remap\": { \"Num 5\": \"A\" }"));
        (int code, _, string errors) = Run("check", file);
        Assert.Equal(1, code);
        Assert.Contains("--keyboard=vanguard-pro-96", errors);
        (code, string output, _) = Run("check", file, "--keyboard=vanguard-pro-96");
        Assert.Equal(0, code);
        Assert.Contains("nobody has tried", output);
        Assert.Contains("Num 5: sends A", Run("show", file).Output);
        Assert.Equal(0, Run("open", file, "--keyboard=vanguard-pro-96").Code);
        Assert.Equal(2, Run("check", file, "--keyboard=other").Code);
        string help = Run("help", "format", "--keyboard=vanguard-pro-96").Output;
        Assert.Contains("1 to 33 letters", help);
        Assert.Contains("no press distance", help);
        Assert.DoesNotContain("no press distance", Run("help", "format").Output);
    }

    private static string File(string sections, int version = 2) => $"{{ \"format\": \"tombo-profile\", \"version\": {version}, {sections} }}";

    private string Save(string text)
    {
        string path = Path.Combine(_folder, $"{Guid.NewGuid():N}.json");
        System.IO.File.WriteAllText(path, text);
        return path;
    }

    private (int Code, string Output, string Errors) Run(params string[] arguments)
    {
        var (output, errors) = (new StringWriter { NewLine = "\n" }, new StringWriter { NewLine = "\n" });
        int code = new Commands(output, errors, commandLine =>
        {
            _opened.Add(commandLine);
            return null;
        }).Run(arguments);
        return (code, output.ToString(), errors.ToString());
    }

    [GeneratedRegex("^\"(\\w+)\" +([\\[{].*)$", RegexOptions.Multiline)]
    private static partial Regex SectionPattern();

    [GeneratedRegex("\\{ \"effect\".*\\}")]
    private static partial Regex LayerPattern();
}
