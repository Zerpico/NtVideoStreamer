using System.Web;

namespace NtStreamer.Infrastructure.Utilities;

public class UrlParser
{
    public int Port { get; private set; } = 0;
    public string Protocol { get; set; }
    public string Host { get; private set; }
    public string Path { get; private set; }
    public string Param { get; private set; }
    public string Url { get; private set; }
    public string Vhost { get; init; } = "default";
    public string Type { get; set; } = "default";
    public string Username { get; private set; } = string.Empty;
    public string Password { get; private set; } = string.Empty;
    public IReadOnlyDictionary<string, string> VecParam { get; private set; }

    public UrlParser(string url) : this(new Uri(url)) { }

    public UrlParser(Uri uri)
    {
        Vhost = "default"; Type = "default";
        Url = uri.ToString(); Protocol = uri.Scheme; Port = uri.Port;
        Path = Protocol == Uri.UriSchemeFile ? uri.LocalPath : uri.AbsolutePath;
        var vecUser = uri.UserInfo.Split(':');
        if (vecUser.Length == 2) { Username = vecUser[0]; Password = vecUser[1]; }
        Param = uri.Query.TrimStart('?');
        VecParam = ParseQuery(uri.Query.TrimStart('?'));
        Host = uri.Host;
        if (Host.Length > 2 && Host[0] == '[')
        {
            Host = FindSubStr(Host, "[", "]");
            var port = FindSubStr(Host, "]:", "");
            if (!string.IsNullOrEmpty(port)) Port = int.Parse(port);
        }
        else
        {
            Host = FindSubStr(uri.Host, "", ":");
            string port = FindSubStr(uri.Host, ":", "");
            if (!string.IsNullOrEmpty(port)) Port = int.Parse(port);
        }
    }

    private IReadOnlyDictionary<string, string> ParseQuery(string query)
    {
        var paramCollection = HttpUtility.ParseQueryString(query.TrimStart('?'));
        return paramCollection.AllKeys.Cast<string>().ToDictionary(k => k, k => paramCollection[k] ?? string.Empty);
    }

    public static string UrlEncode(string url) => HttpUtility.UrlEncode(url);
    public static string UrlDecode(string url) => HttpUtility.UrlDecode(url);

    private static string FindSubStr(string buf, string start, string end, int bufSize = 0)
    {
        if (bufSize <= 0 || bufSize > buf.Length) bufSize = buf.Length;
        int msgStart = 0, msgEnd = bufSize, len = 0;
        if (!string.IsNullOrEmpty(start)) { len = start.Length; msgStart = buf.IndexOf(start); }
        if (msgStart == -1) return "";
        string bufStart = buf.Substring(msgStart + len);
        if (!string.IsNullOrEmpty(end)) { msgEnd = bufStart.IndexOf(end); if (msgEnd == -1) msgEnd = bufSize; }
        return bufStart.Substring(0, Math.Min(bufStart.Length, msgEnd));
    }
}
