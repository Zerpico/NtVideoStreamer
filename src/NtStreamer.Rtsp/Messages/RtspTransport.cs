using System;
using System.Collections.Generic;
using System.Diagnostics.Contracts;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace NtStreamer.Rtsp.Messages;

public class RtspTransport
{

    // RFC 2326 Transport grammar:
    //   Transport      = "Transport" ":" 1#transport-spec
    //   transport-spec = transport-protocol/profile[/lower-transport] *parameter
    //   transport-protocol = "RTP"; profile = "AVP"; lower-transport = "TCP" | "UDP"
    //   parameters: unicast|multicast, destination, interleaved, append, ttl,
    //               layers, port, client_port, server_port, ssrc, mode
    /// <summary>Транспортный протокол (пока только RTP).</summary>
    [Serializable]
    public enum TransportType
    {
        RTP,
    }

    /// <summary>Профиль транспорта (RTP/AVP)</summary>
    [Serializable]
    public enum ProfileType
    {
        AVP,
    }

    /// <summary>Нижний транспорт: UDP или TCP</summary>
    [Serializable]
    public enum LowerTransportType
    {
        UDP,
        TCP,
    }

    /// <summary>Транспортный протокол</summary>
    public TransportType Transport { get; set; }
    /// <summary>Профиль (AVP)</summary>
    public ProfileType Profile { get; set; }
    /// <summary>Нижний транспорт; по умолчанию UDP</summary>
    public LowerTransportType LowerTransport { get; set; } = LowerTransportType.UDP;

    /// <summary>В RFC по умолчанию multicast = true</summary>
    public bool IsMulticast { get; set; } = true;

    /// <summary> Адрес назначения (destination)</summary>
    public string? Destination { get; set; }
    /// <summary> Адрес источника (source)</summary>
    public string? Source { get; set; }
    /// <summary> Пара interleaved-каналов для RTP/RTCP по TCP (channel-channel)</summary>
    public PortCouple? Interleaved { get; set; }
    /// <summary> Признак append </summary>
    public bool IsAppend { get; set; }
    /// <summary> TTL для multicast </summary>
    public int TTL { get; set; }
    /// <summary> Число слоёв multicast </summary>
    public int Layers { get; set; }
    /// <summary> Порт (port) </summary>
    public PortCouple? Port { get; set; }
    /// <summary> Клиентские порты (client_port) </summary>
    public PortCouple? ClientPort { get; set; }
    /// <summary> Серверные порты (server_port) </summary>
    public PortCouple? ServerPort { get; set; }
    /// <summary> SSRC потока </summary>
    public string? SSrc { get; set; }
    /// <summary> Режим (по умолчанию PLAY)
    public string? Mode { get; set; } = "PLAY";

    /// <summary>Разбирает строку Transport: protocol/profile[/lower-transport];param=value...</summary>
    /// <param name="aTransportString">Строка заголовка Transport.</param>
    /// <returns>Разобранный транспорт.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="aTransportString"/> равен null.</exception>
    public static RtspTransport Parse(string aTransportString)
    {
        if (aTransportString is null)
            throw new ArgumentNullException(nameof(aTransportString));
        Contract.EndContractBlock();

        var returnValue = new RtspTransport();

        string[] transportPart = aTransportString.Split(';');
        string[] transportProtocolPart = transportPart[0].Split('/');

        ReadTransport(returnValue, transportProtocolPart);
        ReadProfile(returnValue, transportProtocolPart);
        ReadLowerTransport(returnValue, transportProtocolPart);

        foreach (string part in transportPart)
        {
            string[] subPart = part.Split('=');

            switch (subPart[0].ToUpperInvariant())
            {
                case "UNICAST":
                    returnValue.IsMulticast = false;
                    break;
                case "MULTICAST":
                    returnValue.IsMulticast = true;
                    break;
                case "DESTINATION":
                    if (subPart.Length == 2)
                        returnValue.Destination = subPart[1];
                    break;
                case "SOURCE":
                    if (subPart.Length == 2)
                        returnValue.Source = subPart[1];
                    break;
                case "INTERLEAVED":
                    returnValue.IsMulticast = false;
                    if (subPart.Length < 2)
                        throw new ArgumentException("interleaved value invalid", nameof(aTransportString));
                    returnValue.Interleaved = PortCouple.Parse(subPart[1]);
                    break;
                case "APPEND":
                    returnValue.IsAppend = true;
                    break;
                case "TTL":
                    if (subPart.Length < 2 || !int.TryParse(subPart[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var ttl))
                        throw new ArgumentException("TTL value invalid", nameof(aTransportString));
                    returnValue.TTL = ttl;
                    break;
                case "LAYERS":
                    if (subPart.Length < 2 || !int.TryParse(subPart[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var layers))
                        throw new ArgumentException("Layers value invalid", nameof(aTransportString));
                    returnValue.Layers = layers;
                    break;
                case "PORT":
                    if (subPart.Length < 2)
                        throw new ArgumentException("Port value invalid", nameof(aTransportString));
                    returnValue.Port = PortCouple.Parse(subPart[1]);
                    break;
                case "CLIENT_PORT":
                    if (subPart.Length < 2)
                        throw new ArgumentException("client_port value invalid", nameof(aTransportString));
                    returnValue.ClientPort = PortCouple.Parse(subPart[1]);
                    break;
                case "SERVER_PORT":
                    if (subPart.Length < 2)
                        throw new ArgumentException("server_port value invalid", nameof(aTransportString));
                    returnValue.ServerPort = PortCouple.Parse(subPart[1]);
                    break;
                case "SSRC":
                    if (subPart.Length < 2)
                        throw new ArgumentException("ssrc value invalid", nameof(aTransportString));
                    returnValue.SSrc = subPart[1];
                    break;
                case "MODE":
                    if (subPart.Length < 2)
                        throw new ArgumentException("mode value invalid", nameof(aTransportString));
                    returnValue.Mode = subPart[1];
                    break;
            }
        }
        return returnValue;
    }

    private static void ReadLowerTransport(RtspTransport returnValue, string[] transportProtocolPart)
    {
        if (transportProtocolPart.Length != 3)
            return;

        if (!Enum.TryParse(transportProtocolPart[2], out LowerTransportType lowerTransport))
            throw new ArgumentException("Lower transport type invalid", nameof(transportProtocolPart));
        returnValue.LowerTransport = lowerTransport;
    }

    private static void ReadProfile(RtspTransport returnValue, string[] transportProtocolPart)
    {
        if (transportProtocolPart.Length < 2 || !Enum.TryParse(transportProtocolPart[1], out ProfileType profile))
            throw new ArgumentException("Transport profile type invalid", nameof(transportProtocolPart));
        returnValue.Profile = profile;
    }

    private static void ReadTransport(RtspTransport returnValue, string[] transportProtocolPart)
    {
        if (!Enum.TryParse(transportProtocolPart[0], out TransportType transport))
            throw new ArgumentException("Transport type invalid", nameof(transportProtocolPart));
        returnValue.Transport = transport;
    }

    /// <summary>Сериализует транспорт обратно в строку заголовка Transport.</summary>
    public override string ToString()
    {
        var transportString = new StringBuilder();
        transportString.Append(Transport)
            .Append('/')
            .Append(Profile)
            .Append('/')
            .Append(LowerTransport);
        if (LowerTransport == LowerTransportType.TCP)
        {
            transportString.Append(";unicast");
        }
        if (LowerTransport == LowerTransportType.UDP)
        {
            transportString.Append(';');
            transportString.Append(IsMulticast ? "multicast" : "unicast");
        }
        if (Destination is not null)
        {
            transportString.Append(";destination=").Append(Destination);
        }
        if (Source is not null)
        {
            transportString.Append(";source=").Append(Source);
        }
        if (Interleaved is not null)
        {
            transportString.Append(";interleaved=").Append(Interleaved);
        }
        if (IsAppend)
        {
            transportString.Append(";append");
        }
        if (TTL > 0)
        {
            transportString.Append(";ttl=").Append(TTL);
        }
        if (Layers > 0)
        {
            transportString.Append(";layers=").Append(Layers);
        }
        if (Port is not null)
        {
            transportString.Append(";port=").Append(Port);
        }
        if (ClientPort is not null)
        {
            transportString.Append(";client_port=").Append(ClientPort);
        }
        if (ServerPort is not null)
        {
            transportString.Append(";server_port=").Append(ServerPort);
        }
        if (SSrc is not null)
        {
            transportString.Append(";ssrc=").Append(SSrc);
        }
        if (Mode != null && !string.Equals(Mode, "PLAY", StringComparison.Ordinal))
        {
            transportString.Append(";mode=").Append(Mode);
        }
        return transportString.ToString();
    }
}
