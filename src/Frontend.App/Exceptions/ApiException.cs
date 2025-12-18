using System.Text;

namespace NtStreamer.Frontend.Exceptions;

public partial class ApiException : Exception
{
    public int StatusCode { get; private set; }

    public string Response { get; private set; }

    public IReadOnlyDictionary<string, IEnumerable<string>> Headers { get; private set; }

    public ApiException(string message, int statusCode, string response, IReadOnlyDictionary<string, IEnumerable<string>> headers, Exception innerException)
        : base(ToBaseMessage(message, statusCode, response), innerException)            
    {
        StatusCode = statusCode;
        Response = response;
        Headers = headers;
    }

    private static string ToBaseMessage(string message, int statusCode, string response)
    {
        StringBuilder sb = new StringBuilder();
        sb.Append(message);
        sb.Append($"Status: {statusCode}");
        sb.Append($"Response: {response ?? "(null)"}");
        return sb.ToString();        
    }

    public override string ToString()
    {
        return string.Format("HTTP Response: \n\n{0}\n\n{1}", Response, base.ToString());
    }
}


public partial class ApiException<TResult> : ApiException
{
    public TResult Result { get; private set; }

    public ApiException(string message, int statusCode, string response, IReadOnlyDictionary<string, IEnumerable<string>> headers, TResult result, Exception innerException)
        : base(message, statusCode, response, headers, innerException)
    {
        Result = result;
    }
}