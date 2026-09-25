namespace NtStreamer.Rtsp.Messages;

public class RtspRequestOptions : RtspRequestMessage
{
    public RtspRequestOptions()
    {
        Command = "OPTIONS * RTSP/1.0";
    }

    /// <summary>Создаёт OK-ответ со списком поддерживаемых методов в заголовке Public.</summary>
    public override RtspResponseMessage CreateResponse()
    {
        var response = base.CreateResponse();
        // Add generic supported operations.
        response.Headers.Add(RtspHeaderNames.Public, "OPTIONS,DESCRIBE,ANNOUNCE,SETUP,PLAY,PAUSE,TEARDOWN,GET_PARAMETER");

        return response;
    }
}
