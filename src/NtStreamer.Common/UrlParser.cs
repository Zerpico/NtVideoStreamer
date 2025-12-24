using NtStreamer.Common.Util;
using System.Web;
using static NtStreamer.Common.Define;

namespace NtStreamer.Common;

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

    public UrlParser(string url) : this(new Uri(url))
    {
    }

    public UrlParser(Uri uri)
    {
        Vhost = DEFAULT_VHOST;
        Type = DEFAULT_TYPE;

        Url = uri.ToString();
        Protocol = uri.Scheme;
        Port = uri.Port;
        Path = Protocol == Uri.UriSchemeFile ? uri.AbsolutePath : uri.LocalPath;

        var host = uri.Host;
        var vecUser = uri.UserInfo.Split(':');
        if (vecUser.Length == 2)
        {
            Username = vecUser[0];
            Password = vecUser[1];
        }

        Param = uri.Query.TrimStart('?');
        VecParam = ParseQuery(uri.Query.TrimStart('?'));

        if (host.Length > 2 && host[0] == '[')
        {
            Host = host.FindSubStr("[", "]");
            var port = host.FindSubStr("]:", "");
            if (!string.IsNullOrEmpty(port))
                Port = int.Parse(port);
        }
        else
        {
            Host = host.FindSubStr("", ":");
            string port = host.FindSubStr(":", "");
            if (!string.IsNullOrEmpty(port))
                Port = int.Parse(port);
        }
    }
   
    private IReadOnlyDictionary<string, string> ParseQuery(string query)
    {
        var paramCollection = HttpUtility.ParseQueryString(query.TrimStart('?'));
        return paramCollection.AllKeys.Cast<string>().ToDictionary(k => k, k => paramCollection[k] ?? string.Empty);
    }

    public static string UrlEncode(string url)
        => HttpUtility.UrlEncode(url);

    public static string UrlDecode(string url)
        => HttpUtility.UrlDecode(url);
};