using System.IO;

namespace Teleinsta.App.Desktop;

public static class SavedFiles
{
    /// <summary>A safe file name from what the sender called it, with an extension if that is known.</summary>
    public static string Name(string name, string path)
    {
        var invalid = Path.GetInvalidFileNameChars();
        // Direction marks can make "gpj.exe" look like "exe.jpg".
        var safe = new string([.. name.Where(c => !char.IsControl(c) && char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.Format)
            .Select(c => invalid.Contains(c) ? '_' : c)]).Trim(' ', '.');
        safe = safe.Length == 0 ? "tep" : safe;
        var extension = Path.GetExtension(path);
        return Path.HasExtension(safe) || extension.Length == 0 ? safe : safe + extension;
    }
}
