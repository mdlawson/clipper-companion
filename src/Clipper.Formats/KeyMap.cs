using System.Collections;
using System.Globalization;

namespace Clipper.Formats;

/// <summary>
/// Settings by key name, in the order a JavaScript object keeps them: whole numbers first, ascending, then the order of adding.
/// The order decides how files are laid out, so the same profile always gives the same bytes.
/// </summary>
public sealed class KeyMap<T> : IEnumerable<KeyValuePair<string, T>>
{
    private readonly SortedDictionary<uint, T> _numbers = [];
    private readonly OrderedDictionary<string, T> _names = [];

    public int Count => _numbers.Count + _names.Count;

    public IEnumerable<string> Names => this.Select(entry => entry.Key);

    public T this[string name]
    {
        get => TryGet(name, out T? value) ? value! : throw new KeyNotFoundException(name);
        set
        {
            if (AsNumber(name) is { } number)
            {
                _numbers[number] = value;
            }
            else
            {
                _names[name] = value;
            }
        }
    }

    public bool TryGet(string name, out T? value) =>
        AsNumber(name) is { } number ? _numbers.TryGetValue(number, out value) : _names.TryGetValue(name, out value);

    public bool Contains(string name) => TryGet(name, out _);

    public bool Remove(string name) => AsNumber(name) is { } number ? _numbers.Remove(number) : _names.Remove(name);

    /// <summary>For collection initialisers.</summary>
    public void Add(string name, T value) => this[name] = value;

    public IEnumerator<KeyValuePair<string, T>> GetEnumerator() =>
        _numbers.Select(n => KeyValuePair.Create(n.Key.ToString(CultureInfo.InvariantCulture), n.Value)).Concat(_names).GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    private static uint? AsNumber(string name) =>
        uint.TryParse(name, NumberStyles.None, CultureInfo.InvariantCulture, out uint number) && number < uint.MaxValue
        && number.ToString(CultureInfo.InvariantCulture) == name ? number : null;
}
