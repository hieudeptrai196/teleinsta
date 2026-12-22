using System.IO;
using System.Security.Cryptography;
using System.Windows;
using Teleinsta.Providers.Link;

namespace Teleinsta.App.Connections;

/// <summary>Starts the connector that ships next to the app.</summary>
internal static class LinkStarter
{
    /// <returns>The running connector, or null and the reason in words for the user.</returns>
    public static async Task<(LinkProvider? Link, string? Problem)> StartAsync(string dataDirectory)
    {
        var program = Path.Combine(AppContext.BaseDirectory, "connector", "teleinsta-link.exe");
        var storage = Path.Combine(dataDirectory, "link");
        var keyFile = Path.Combine(dataDirectory, "secrets", "storage.key");
        if (!File.Exists(program))
        {
            return (null, "Thiếu bộ kết nối nên chưa nhận được tin thật. Hãy cài lại ứng dụng.");
        }

        for (var resetOffered = false; ; resetOffered = true)
        {
            LinkProvider? link = null;
            try
            {
                link = new LinkProvider(() => new LinkProcess(program), storage, StorageKey.GetOrCreate(keyFile), TimeProvider.System);
                await link.StartAsync(CancellationToken.None);
                return (link, null);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException or TimeoutException)
            {
                if (link is not null)
                {
                    await link.DisposeAsync();
                }

                var wrongKey = e is CryptographicException || e is LinkException { Message: "wrong storage key" };
                if (!wrongKey || resetOffered || !AskToReset())
                {
                    return (null, "Không mở được kết nối nên chưa nhận được tin mới. Hãy tắt hẳn ứng dụng rồi mở lại.");
                }

                File.Delete(keyFile);
                if (Directory.Exists(storage))
                {
                    Directory.Delete(storage, recursive: true);
                }
            }
        }
    }

    private static bool AskToReset() => MessageBox.Show(
        "Dữ liệu đã lưu được khóa cho một tài khoản Windows hoặc máy khác nên không mở được.\n\n"
        + "Xóa dữ liệu đó trên máy này để đăng nhập lại từ đầu? Tin nhắn trên mạng không bị ảnh hưởng.",
        "Kết nối", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
}
