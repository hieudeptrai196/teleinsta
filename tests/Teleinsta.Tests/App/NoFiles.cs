using Teleinsta.App.ViewModels;

namespace Teleinsta.Tests.App;

/// <summary>Records what the app would have done with files.</summary>
internal sealed class NoFiles : IFileActions
{
    private Action<bool>? _ended;

    public List<string> Actions { get; } = [];
    public string? Picked { get; set; }

    public string? Pick() => Picked;
    public void Open(string path, string name) => Actions.Add($"open {path}");
    public void Save(string path, string name) => Actions.Add($"save {path} as {name}");
    public void StopPlaying() => _ended = null;
    public void End(bool played) => _ended?.Invoke(played);

    public void Play(string path, Action<bool> ended)
    {
        Actions.Add($"play {path}");
        _ended = ended;
    }
}
