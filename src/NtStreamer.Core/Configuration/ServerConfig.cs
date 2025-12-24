namespace NtStreamer.Core.Configuration;

public interface ICreatableConfig<T>
{
    public T CreateDefault();
}

public enum LogLevelConfig
{
    None,
    Debug,
    Info,
    Warn,
    Error
}

public class ServerConfig : ICreatableConfig<ServerConfig>
{
    public HttpConfig Http { get; set; } = default!;
    public RtspConfig Rtsp { get; set; } = default!;
    public CommonConfig Common { get; set; } = default!;

    public ServerConfig CreateDefault()
    {
        return new ServerConfig
        {
            Http = new(8080),
            Rtsp = new(8554),
            Common = new()
        };
    }
}

public record HttpConfig(int Port, LogLevelConfig LogLevel = LogLevelConfig.Info);
public record RtspConfig(int Port, LogLevelConfig LogLevel = LogLevelConfig.Info);
public record CommonConfig(LogLevelConfig LogLevel = LogLevelConfig.Info);