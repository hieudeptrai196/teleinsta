using System.Text.RegularExpressions;

namespace Teleinsta.App.Connections;

public static class SignInAddress
{
    /// <summary>
    /// Whether the page shows that signing in is over. The part after "#" is ignored: signing in to one site
    /// through another leaves things like "#_=_" there.
    /// </summary>
    public static bool IsDone(string doneUrl, string address) =>
        Regex.IsMatch(address.Split('#')[0], doneUrl, RegexOptions.None, TimeSpan.FromSeconds(1));
}
