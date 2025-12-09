using System;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace NtStreamer.Common;

// MediaClientType.cs
public enum MediaClientType
{
    Push = 0,
    Pull,
    Both
}

public interface IMediaClient
{
    Task<bool> StartAsync(string localIp, int localPort, string url, int timeout);
    Task StopAsync();
    Task PauseAsync();
    void SetOnClose(Action onClose);
    void AddOnReady(object key, Action onReady);
    void SetTransType(int type);
    void GetProtocolAndType(out string protocol, out MediaClientType type);
    void SetRetryCount(int count);
}

public abstract class MediaClient : IDisposable
{
    private int _retryCount = 0;
    private int _localPort;
    private int _timeout = 0;
    private string _localIp = string.Empty;
    private string _url = string.Empty;

    private static readonly ConcurrentDictionary<string, IMediaClient> _mapMediaClient = new();
    private static readonly ConcurrentDictionary<string, Func<MediaClientType, string, string, IMediaClient>> _mapCreateClient = new();

    public abstract void Dispose();

    public static void AddMediaClient(string key, IMediaClient client)
    {
        _mapMediaClient[key] = client;
    }

    public static void DelMediaClient(string key)
    {
        _mapMediaClient.TryRemove(key, out _);
    }

    public static IMediaClient GetMediaClient(string key)
    {
        _mapMediaClient.TryGetValue(key, out var client);
        return client;
    }

    public static IReadOnlyDictionary<string, IMediaClient> GetAllMediaClient() =>
        new Dictionary<string, IMediaClient>(_mapMediaClient);

    public static void ForEachMediaClient(Action<IMediaClient> func)
    {
        foreach (var client in _mapMediaClient.Values)
        {
            func(client);
        }
    }

    public static void RegisterCreateClient(string protocol, Func<MediaClientType, string, string, IMediaClient> cb)
    {
        _mapCreateClient[protocol] = cb;
    }

    public virtual Task<bool> StartAsync(string localIp, int localPort, string url, int timeout)
    {
        _localIp = localIp;
        _localPort = localPort;
        _timeout = timeout;
        _url = url;
        return Task.FromResult(false);
    }

    public virtual Task StopAsync() => Task.CompletedTask;
    public virtual Task PauseAsync() => Task.CompletedTask;

    public virtual void SetOnClose(Action onClose) { }
    public virtual void AddOnReady(object key, Action onReady) { }
    public virtual void SetTransType(int type) { }

    public virtual void GetProtocolAndType(out string protocol, out MediaClientType type)
    {
        protocol = string.Empty;
        type = MediaClientType.Push;
    }

    public virtual void SetRetryCount(int count) => _retryCount = count;

    public static IMediaClient CreateClient(string protocol, string path, MediaClientType type)
    {
        var pathParts = path.Split('/');
        if (_mapCreateClient.TryGetValue(protocol, out var createFunc))
        {
            var client = createFunc(type, pathParts.Length > 0 ? pathParts[0] : string.Empty,
                                  pathParts.Length > 1 ? pathParts[1] : string.Empty);
            client.SetTransType(0);
            return client;
        }

        return null;
    }
}