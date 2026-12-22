namespace Teleinsta.App.ViewModels;

/// <summary>What the app can do with files on this computer.</summary>
public interface IFileActions
{
    /// <summary>Returns null if the user changed their mind.</summary>
    string? Pick();

    /// <summary>Shows pictures and videos; offers to save anything else.</summary>
    void Open(string path, string name);

    void Save(string path, string name);

    /// <param name="ended">Gets false if the sound could not be played. Not called after <see cref="StopPlaying"/>.</param>
    void Play(string path, Action<bool> ended);

    void StopPlaying();
}
