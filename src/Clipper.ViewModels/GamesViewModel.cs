using System.Collections.ObjectModel;
using System.Runtime.InteropServices;
using Clipper.Core;
using Clipper.Formats;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ClipperCompanion.ViewModels;

/// <summary>One line in the list of games.</summary>
public sealed record GameItem(GameRule Rule, string Profile)
{
    public string Name => Rule.Name;

    public string Program => Rule.Program;

    public string SpokenName => $"{Name}, {Profile}";
}

/// <summary>A program that can be added.</summary>
public sealed record ProgramItem(string Path)
{
    public override string ToString() => System.IO.Path.GetFileNameWithoutExtension(Path);
}

/// <summary>A profile that a game can get.</summary>
public sealed record ProfileChoice(ushort Id, string Name)
{
    public override string ToString() => Name;
}

/// <summary>The person's list of games with a profile for each. A line there lets the app switch to that profile without asking.</summary>
/// <param name="use">Makes the list count, and keeps it. Returns what went wrong, or an empty text.</param>
/// <param name="runningPrograms">The files of the programs that have a window now.</param>
public sealed partial class GamesViewModel(GameRules rules, string? problem, Func<GameRules, Task<string>> use, IStartWithWindows startup, Func<IReadOnlyList<string>> runningPrograms) : ObservableObject
{
    private GameRules _rules = rules;
    private bool _isShowing;

    public string Explanation { get; } =
        $"When a program on this list comes to the front, the keyboard switches to its profile without asking. {AutoSwitcher.BeforeLeaving.TotalSeconds:0} seconds after you leave it, the profile from before comes back. "
        + "If you switch with the Fn keys meanwhile, your choice stays. What is stored in the profiles never changes. The app has to be running, but its window can be closed.";

    public ObservableCollection<GameItem> Items { get; } = [];

    public ObservableCollection<ProgramItem> Programs { get; } = [];

    public ObservableCollection<ProfileChoice> Profiles { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    public partial GameItem? Selected { get; set; }

    public bool HasSelection => Selected is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanAdd), nameof(ProgramPath))]
    public partial ProgramItem? Program { get; set; }

    public string ProgramPath => Program?.Path ?? "Start the game first and pick it here, or choose its file.";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanAdd))]
    public partial ProfileChoice? Profile { get; set; }

    public bool CanAdd => Program is not null && Profile is not null;

    [ObservableProperty]
    public partial bool IsEmpty { get; private set; }

    [ObservableProperty]
    public partial bool IsOn { get; set; }

    /// <summary>What went wrong with the list, or an empty text.</summary>
    [ObservableProperty]
    public partial string Problem { get; private set; } = problem ?? "";

    /// <summary>Why nothing is switched although the list says so, or an empty text.</summary>
    [ObservableProperty]
    public partial string Paused { get; private set; } = "";

    [ObservableProperty]
    public partial bool StartsWithWindows { get; set; }

    /// <summary>Why that can't be changed, or an empty text.</summary>
    [ObservableProperty]
    public partial string StartupNote { get; private set; } = "";

    /// <summary>Called before the list is shown.</summary>
    public async Task LoadAsync(IReadOnlyList<ProfileChoice> profiles, string paused)
    {
        Paused = paused;
        Profiles.Clear();
        foreach (ProfileChoice profile in profiles)
        {
            Profiles.Add(profile);
        }

        (Program, Profile) = (null, null);
        ShowRules();
        IReadOnlyList<string> running = await Task.Run(runningPrograms);
        Programs.Clear();
        foreach (string path in running)
        {
            Programs.Add(new ProgramItem(path));
        }

        await ShowStartupAsync(startup.ReadAsync);
    }

    /// <summary>For a program that isn't running.</summary>
    public void Choose(string path)
    {
        ProgramItem? item = Programs.FirstOrDefault(program => program.Path.Equals(path, StringComparison.OrdinalIgnoreCase));
        if (item is null)
        {
            Programs.Insert(0, item = new ProgramItem(path));
        }

        Program = item;
    }

    /// <summary>The person's yes to every later switch for this program. Only the dialog calls this, when its button is pressed.</summary>
    public async Task AddGameAsync()
    {
        if (Program is not { } program || Profile is not { } profile)
        {
            return;
        }

        try
        {
            await UseAsync(_rules.With(new GameRule(program.Path, profile.Id)));
            Selected = Items.FirstOrDefault(item => item.Program == program.Path);
            Program = null;
        }
        catch (InvalidDataException e)
        {
            Problem = e.Message;
        }
    }

    /// <summary>The person's yes to these programs of a suggested profile. Only the page calls this, after the person left them chosen and pressed the button.</summary>
    public async Task AddSuggestedAsync(IReadOnlyList<string> programs, ushort profileId)
    {
        if (programs.Count == 0)
        {
            return;
        }

        try
        {
            await UseAsync(programs.Aggregate(_rules, (rules, program) => rules.With(new GameRule(program, profileId))));
        }
        catch (InvalidDataException e)
        {
            Problem = e.Message;
        }
    }

    public Task RemoveAsync() => Selected is { } item ? UseAsync(_rules.Without(item.Program)) : Task.CompletedTask;

    /// <summary>For a profile that was deleted.</summary>
    public Task ForgetProfileAsync(ushort id) => _rules.Rules.Any(rule => rule.ProfileId == id) ? UseAsync(_rules.WithoutProfile(id)) : Task.CompletedTask;

    private async Task UseAsync(GameRules rules)
    {
        _rules = rules;
        ShowRules();
        Problem = await use(rules);
    }

    private void ShowRules()
    {
        _isShowing = true;
        string? selected = Selected?.Program;
        Items.Clear();
        foreach (GameRule rule in _rules.Rules.OrderBy(rule => rule.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            Items.Add(new GameItem(rule, Profiles.FirstOrDefault(profile => profile.Id == rule.ProfileId)?.Name
                ?? (Profiles.Count == 0 ? "Not known until the keyboard is connected" : "No longer on the keyboard")));
        }

        Selected = Items.FirstOrDefault(item => item.Program == selected);
        IsEmpty = Items.Count == 0;
        IsOn = _rules.IsOn;
        _isShowing = false;
    }

    private async Task ShowStartupAsync(Func<Task<(bool IsOn, string Locked)>> ask)
    {
        bool isOn;
        try
        {
            (isOn, StartupNote) = await ask();
        }
        catch (Exception e) when (e is COMException or ArgumentException or InvalidOperationException)
        {
            (isOn, StartupNote) = (false, "Windows doesn't offer this now.");
        }

        _isShowing = true;
        StartsWithWindows = isOn;
        _isShowing = false;
    }

    partial void OnIsOnChanged(bool value)
    {
        if (!_isShowing)
        {
            _ = UseAsync(_rules.Turn(value));
        }
    }

    partial void OnStartsWithWindowsChanged(bool value)
    {
        if (!_isShowing)
        {
            _ = ShowStartupAsync(() => startup.ChangeAsync(value));
        }
    }
}
