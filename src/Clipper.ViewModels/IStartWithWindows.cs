namespace ClipperCompanion.ViewModels;

/// <summary>Whether Windows starts the app when the person signs in.</summary>
public interface IStartWithWindows
{
    /// <summary>Whether it is on, and why it can't be changed here or an empty text.</summary>
    Task<(bool IsOn, string Locked)> ReadAsync();

    Task<(bool IsOn, string Locked)> ChangeAsync(bool isOn);
}
