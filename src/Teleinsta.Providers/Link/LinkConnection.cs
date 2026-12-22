using System.Diagnostics;
using System.Text;

namespace Teleinsta.Providers.Link;

/// <summary>A running connector. Closing its input makes it stop by itself.</summary>
public interface ILinkConnection : IAsyncDisposable
{
    TextWriter Input { get; }
    TextReader Output { get; }
}

public sealed class LinkProcess : ILinkConnection
{
    private readonly Process _process;

    /// <exception cref="IOException">The program is missing or cannot run.</exception>
    public LinkProcess(string path)
    {
        try
        {
            _process = Process.Start(new ProcessStartInfo(path)
            {
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                StandardInputEncoding = new UTF8Encoding(false),
                StandardOutputEncoding = Encoding.UTF8,
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = Path.GetDirectoryName(path),
            })!;
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            throw new IOException("The connector could not be started.", e);
        }
    }

    public TextWriter Input => _process.StandardInput;
    public TextReader Output => _process.StandardOutput;

    public async ValueTask DisposeAsync()
    {
        try
        {
            _process.StandardInput.Close();
            await _process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(6));
        }
        catch (Exception e) when (e is TimeoutException or IOException)
        {
            _process.Kill();
        }

        _process.Dispose();
    }
}
