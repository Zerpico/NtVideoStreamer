using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace NtStreamer.Common;

public class ClientInfo
{
    public required string Ip { get; set; }
    public int Port { get; set; }
    public required string Protocol { get; set; }
    public uint CreateTime { get; set; } = 0;
    public float Bitrate { get; set; }

    public Dictionary<string, string> Info { get; set; } = new();
    public Action? Close;
};

public class StreamStatusInfo
{
    public StreamStatusInfo()
    {}
    public StreamStatusInfo(bool isOrigin, string protocol, string path, string vhost,
        string type, string status, string action, string errorCode)
    {
        IsOrigin = isOrigin;
        Protocol = protocol;
        Path = path;
        Vhost = vhost;
        Type = type;
        Status = status;
        Action = action;
        ErrorCode = errorCode;
    }

    public bool IsOrigin { get; set; } = false;
    public string Protocol { get; set; } = string.Empty;
    public string Path { get; set; } = string.Empty;
    public string Vhost { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty;
    public string ErrorCode { get; set; } = string.Empty;
}

// 流的心跳
public class StreamHeartbeatInfo
{
    public int PlayerCount { get; set; } = 0;
    public ulong Bytes { get; set; } = 0;
    public ulong CreateTime { get; set; } = 0;
    public ulong CurrentTime { get; set; } = 0;
    public float Bitrate { get; set; } = 0;
    public string Protocol { get; set; } = string.Empty;
    public string Uri { get; set; } = string.Empty;
    public string Vhost { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
}

// Параметры запроса аутентификации
public class PublishInfo
{
    public string Protocol { get; set; } = string.Empty;
    public string Uri { get; set; } = string.Empty;
    public string Vhost { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public string Params { get; set; } = string.Empty;
}

// Параметры возврата аутентификации
public class PublishResponse
{
    public bool AuthResult { get; set; } = false;
    public string AppName { get; set; } = string.Empty;
    public string StreamName { get; set; } = string.Empty;
    public string Error { get; set; } = string.Empty;
}

// Параметры запроса аутентификации
public class PlayInfo
{
    public string Protocol { get; set; } = string.Empty;
    public string Uri { get; set; } = string.Empty;
    public string Vhost { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public string Params { get; set; } = string.Empty;
}

// Параметры возврата аутентификации
public class PlayResponse
{
    public bool AuthResult { get; set; } = false;
    public string Error { get; set; } = string.Empty;
}

public class PlayerInfo
{
    public string Protocol { get; set; } = string.Empty;
    public string Uri { get; set; } = string.Empty;
    public string Vhost { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public string Ip { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public int Port { get; set; } = 0;
}

public class ServerInfo
{
    public string Ip { get; set; } = string.Empty;
    public int Port { get; set; } = 0;
    public ushort HttpServerPort { get; set; } = 0;
    public ushort RtspServerPort { get; set; } = 0;
    public ushort RtmpServerPort { get; set; } = 0;
    public ulong OriginCount { get; set; } = 0;
    public ulong PlayerCount { get; set; } = 0;
    public float MemUsage { get; set; } = 0;
}

public class RegisterServerInfo
{
    public string Ip { get; set; } = string.Empty;
    public int Port { get; set; } = 0;
    public ushort HttpServerPort { get; set; } = 0;
    public ushort RtspServerPort { get; set; } = 0;
    public ushort RtmpServerPort { get; set; } = 0;
    public ushort Jt1078ServerPort { get; set; } = 0;
}

public class OnRecordInfo
{
    public ulong StartTime { get; set; } = 0;
    public ulong EndTime { get; set; } = 0;
    public ulong FileSize { get; set; } = 0;
    public ulong Duration { get; set; } = 0;
    public string FilePath { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public string Uri { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
}

public class OnStreamNotFoundInfo
{
    public string Uri { get; set; } = string.Empty;
}

public class OnStreamNotFoundResponse
{
    public string Uri { get; set; } = string.Empty;
    public string PullUrl { get; set; } = string.Empty;
}



public abstract class HookBase
{
    // Константы
    public const string MEDIA_HOOK = "MediaHook";

    public abstract void OnStreamStatus(StreamStatusInfo info);
    public abstract void OnStreamHeartbeat(StreamHeartbeatInfo info);
    public abstract Task<PublishResponse> OnPublish(PublishInfo info);
    public abstract Task<PlayResponse> OnPlay(PlayInfo info);
    public abstract void OnPlayer(PlayerInfo info);
    public abstract void OnNonePlayer(string protocol, string uri, string vhost, string type);
    public abstract void OnKeepAlive(ServerInfo info);
    public abstract void OnRegisterServer(RegisterServerInfo info);
    public abstract void OnRecord(OnRecordInfo info);
    public abstract Task<OnStreamNotFoundResponse> OnStreamNotFound(OnStreamNotFoundInfo info);
}


// HookManager
public class HookManager
{
    // Делегаты
    public delegate Task HookReportFunc(string url, string method, string msg,
        Func<string, JsonDocument, Task>? callback = null);

    // Singleton instance
    private static readonly Lazy<HookManager> _instance = new Lazy<HookManager>(() => new HookManager());
    public static HookManager Instance => _instance.Value;

    private readonly ReaderWriterLockSlim _lock = new ReaderWriterLockSlim();
    private readonly Dictionary<string, HookBase> _mapHook = new Dictionary<string, HookBase>();
    private HookReportFunc _onHookReport;

    private HookManager() { }

    public void AddHook(string hookName, HookBase hook)
    {
        _lock.EnterWriteLock();
        try
        {
            _mapHook[hookName] = hook;
        }
        finally
        {
            _lock.ExitWriteLock();
        }
    }

    public HookBase? GetHook(string hookName)
    {
        _lock.EnterReadLock();
        try
        {
            return _mapHook.GetValueOrDefault(hookName);
        }
        finally
        {
            _lock.ExitReadLock();
        }
    }

    public void SetOnHookReportByHttp(HookReportFunc func)
    {
        _onHookReport = func;
    }

    public async Task ReportByHttp(string url, string method, string msg,
        Func<string, JsonDocument, Task>? callback = null)
    {
        if (_onHookReport != null)
        {
            await _onHookReport(url, method, msg, callback);
        }
    }

    // Дополнительные методы для удобства
    public Dictionary<string, HookBase> GetAllHooks()
    {
        _lock.EnterReadLock();
        try
        {
            return new Dictionary<string, HookBase>(_mapHook);
        }
        finally
        {
            _lock.ExitReadLock();
        }
    }

    public bool RemoveHook(string hookName)
    {
        _lock.EnterWriteLock();
        try
        {
            return _mapHook.Remove(hookName);
        }
        finally
        {
            _lock.ExitWriteLock();
        }
    }

    public void ClearHooks()
    {
        _lock.EnterWriteLock();
        try
        {
            _mapHook.Clear();
        }
        finally
        {
            _lock.ExitWriteLock();
        }
    }
}