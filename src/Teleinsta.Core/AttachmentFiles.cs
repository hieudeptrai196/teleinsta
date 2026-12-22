namespace Teleinsta.Core;

public static class AttachmentFiles
{
    private static readonly HashSet<string> _imageExtensions =
        new(StringComparer.OrdinalIgnoreCase) { ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp" };

    private static readonly HashSet<string> _videoExtensions =
        new(StringComparer.OrdinalIgnoreCase) { ".mp4", ".mov", ".webm" };

    public static Attachment Describe(string path)
    {
        var file = new FileInfo(path);
        var kind = _imageExtensions.Contains(file.Extension) ? AttachmentKind.Image
            : _videoExtensions.Contains(file.Extension) ? AttachmentKind.Video
            : AttachmentKind.File;
        return new Attachment(kind, file.Name, file.FullName, file.Exists ? file.Length : 0);
    }
}
