using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System;
using System.Collections.Generic;
using System.Threading;

namespace NtStreamer.Common;

// MediaClientType.cs
public enum MediaClientType
{
    Push = 0,
    Pull,
    Both
}

public abstract class MediaClient : IDisposable
{
    // Делегаты для создания клиентов
    public delegate MediaClient CreateClientDelegate(MediaClientType type, string appName, string streamName);
    public delegate void ClientActionDelegate(MediaClient client);
    public delegate void SimpleActionDelegate();

    // Статические поля
    private static readonly ReaderWriterLockSlim MapLock = new();
    private static readonly Dictionary<string, MediaClient> MapMediaClient = new();
    private static readonly Dictionary<string, CreateClientDelegate> MapCreateClient = new();

    // Статические методы
    public static void AddMediaClient(string key, MediaClient client)
    {
        Console.WriteLine($"add MediaClient: {key}");
        MapLock.EnterWriteLock();
        try
        {
            MapMediaClient[key] = client;
        }
        finally
        {
            MapLock.ExitWriteLock();
        }
    }

    public static void RemoveMediaClient(string key)
    {
        Console.WriteLine($"del MediaClient: {key}");
        MapLock.EnterWriteLock();
        try
        {
            MapMediaClient.Remove(key);
        }
        finally
        {
            MapLock.ExitWriteLock();
        }
    }

    public static MediaClient? GetMediaClient(string key)
    {
        MapLock.EnterReadLock();
        try
        {
            return MapMediaClient.GetValueOrDefault(key);
        }
        finally
        {
            MapLock.ExitReadLock();
        }
    }

    public static Dictionary<string, MediaClient> GetAllMediaClient()
    {
        MapLock.EnterReadLock();
        try
        {
            return new Dictionary<string, MediaClient>(MapMediaClient);
        }
        finally
        {
            MapLock.ExitReadLock();
        }
    }

    public static void ForEachMediaClient(ClientActionDelegate action)
    {
        MapLock.EnterReadLock();
        try
        {
            foreach (var client in MapMediaClient.Values)
            {
                action(client);
            }
        }
        finally
        {
            MapLock.ExitReadLock();
        }
    }

    public static MediaClient? CreateClient(string protocol, string path, MediaClientType type)
    {
        var vecPath = path.Split('/');
        if (vecPath.Length < 2)
            return null;

        if (MapCreateClient.TryGetValue(protocol, out var creator))
        {
            var client = creator(type, vecPath[0], vecPath[1]);
            client.SetTransType(0);
            return client;
        }

        return null;
    }

    public static void RegisterCreateClient(string protocol, CreateClientDelegate creator)
    {
        MapCreateClient[protocol] = creator;
    }

    // Абстрактные методы
    public abstract bool Start(string localIp, int localPort, string url, int timeout);
    public abstract void Stop();
    public abstract void Pause();
    public abstract void SetOnClose(SimpleActionDelegate callback);
    public abstract void AddOnReady(object key, SimpleActionDelegate onReady);
    public abstract void SetTransType(int type);
    public abstract void GetProtocolAndType(out string protocol, out MediaClientType type);

    // Виртуальные методы с реализацией по умолчанию
    public virtual void SetRetryCount(int count)
    {
        _retryCount = count;
    }

    // Реализация IDisposable
    public virtual void Dispose()
    {
        // Базовая реализация очистки ресурсов
        // Производные классы должны переопределять этот метод при необходимости
    }

   
    protected int _retryCount = 0;
    protected int _localPort;
    protected int _timeout = 0;
    protected string _localIp = string.Empty;
    protected string _url = string.Empty;

    // Свойства для доступа к защищенным полям
    public int RetryCount => _retryCount;
    public int LocalPort => _localPort;
    public int Timeout => _timeout;
    public string LocalIp => _localIp;
    public string Url => _url;
}