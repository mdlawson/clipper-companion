using System.Collections.ObjectModel;
using Clipper.Formats;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ClipperCompanion.ViewModels;

/// <summary>One of several actions of a key: what it sends, from when, and until when.</summary>
public sealed partial class ActionRow : ObservableObject
{
    private const string Once = "Once";
    private static readonly string[] Points = ["press", "deep press", "deep release", "release"];

    private readonly int _index;
    private readonly Action<int, (string Key, string When)?> _change;
    private (string Key, string When) _action;

    /// <param name="change">Gets the row's number and the new action, or null to remove it.</param>
    public ActionRow(int index, Action<int, (string Key, string When)?> change)
    {
        (_index, _change) = (index, change);
        Sends = new Choice(name => _change(_index, _action with { Key = name }));
        From = new Choice(name =>
        {
            string from = name.ToLowerInvariant();
            _change(_index, _action with { When = Until is { } until && Array.IndexOf(Points, until) > Array.IndexOf(Points, from) ? $"{from} to {until}" : from });
        });
        To = new Choice(name => _change(_index, _action with { When = name == Once ? Start : $"{Start} to {name.ToLowerInvariant()}" }));
    }

    public string Title => $"Action {_index + 1}";

    public string SendsId => $"ActionSends{_index + 1}";

    public string FromId => $"ActionFrom{_index + 1}";

    public string ToId => $"ActionTo{_index + 1}";

    public string RemoveId => $"ActionRemove{_index + 1}";

    public string RemoveName => $"Remove action {_index + 1}";

    public Choice Sends { get; }

    public Choice From { get; }

    public Choice To { get; }

    [ObservableProperty]
    public partial bool CanRemove { get; private set; }

    private string Start => _action.When.Split(" to ")[0];

    private string? Until => _action.When.Split(" to ") is [_, var until] ? until : null;

    /// <summary>Shows these actions, and keeps the rows that are there, because one of them may be handling a choice right now.</summary>
    public static void Show(ObservableCollection<ActionRow> rows, IReadOnlyList<(string Key, string When)> actions, Action<int, (string Key, string When)?> change)
    {
        while (rows.Count > actions.Count)
        {
            rows.RemoveAt(rows.Count - 1);
        }

        while (rows.Count < actions.Count)
        {
            rows.Add(new ActionRow(rows.Count, change));
        }

        for (int i = 0; i < rows.Count; i++)
        {
            rows[i].Show(actions[i], actions.Count > 1);
        }
    }

    public void Remove() => _change(_index, null);

    private static string Capital(string text) => char.ToUpperInvariant(text[0]) + text[1..];

    private void Show((string Key, string When) action, bool canRemove)
    {
        _action = action;
        CanRemove = canRemove;
        Sends.Show(Keys.SendNames, action.Key);
        From.Show([.. Points.Select(Capital)], Capital(Start));
        To.Show([Once, .. Points.Skip(Array.IndexOf(Points, Start) + 1).Select(Capital)], Until is { } until ? Capital(until) : Once);
    }
}
