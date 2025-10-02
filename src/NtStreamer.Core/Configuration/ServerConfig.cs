namespace NtStreamer.Core.Configuration;

public interface IServerConfig<T>
{
    public T CreateDefault();
}
public class ServerConfig : IServerConfig<ServerConfig>
{
    public int HttpPort { get; set; }
    public int RtspPort { get; set; }

    public ServerConfig CreateDefault()
    {
        return new ServerConfig
        {
            HttpPort = 8080,
            RtspPort = 8554
        };
    }
}