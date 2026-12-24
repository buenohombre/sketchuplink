using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace SketchupLink.Client;

public sealed class SketchUpSession : IAsyncDisposable
{
    private static readonly UTF8Encoding Utf8WithoutBom = new(false);
    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();
    private readonly string _host;
    private readonly int _port;
    private string? _sessionToken;

    private SketchUpSession(string host, int port, string sessionToken)
    {
        _host = host;
        _port = port;
        _sessionToken = sessionToken;
    }

    public static async Task<SketchUpSession> CreateAsync(
        string host = "127.0.0.1",
        int port = 43125,
        CancellationToken cancellationToken = default)
    {
        var response = await SendRequestAsync<OpenSessionResponse>(
            host,
            port,
            new { command = "open_session" },
            cancellationToken);

        if (!response.Ok || string.IsNullOrWhiteSpace(response.SessionToken))
        {
            throw new InvalidOperationException(
                response.Error ?? "SketchUp did not return a session token.");
        }

        return new SketchUpSession(host, port, response.SessionToken);
    }

    public async ValueTask DisposeAsync()
    {
        var token = _sessionToken;
        if (token is null)
        {
            return;
        }

        _sessionToken = null;
        var response = await SendRequestAsync<CloseSessionResponse>(
            _host,
            _port,
            new { command = "close_session", session_token = token },
            CancellationToken.None);
        response.EnsureSuccess();
    }

    internal string GetSessionToken()
    {
        return _sessionToken
            ?? throw new ObjectDisposedException(nameof(SketchUpSession));
    }

    internal async Task<TResponse> SendRequestAsync<TResponse>(
        object request,
        CancellationToken cancellationToken = default)
        where TResponse : BridgeResponse
    {
        var host = _host;
        var port = _port;
        var token = GetSessionToken();
        var enrichedRequest = JsonSerializer.SerializeToElement(
            request,
            request.GetType());
        var body = new Dictionary<string, object?>();
        foreach (var property in enrichedRequest.EnumerateObject())
        {
            body[property.Name] = property.Value;
        }
        body["session_token"] = token;

        return await SendRequestAsync<TResponse>(host, port, body, cancellationToken);
    }

    #region private methods

    private static async Task<TResponse> SendRequestAsync<TResponse>(
        string host,
        int port,
        object request,
        CancellationToken cancellationToken)
        where TResponse : BridgeResponse
    {
        using var client = new TcpClient();
        await client.ConnectAsync(host, port, cancellationToken);

        await using var stream = client.GetStream();
        using var reader = new StreamReader(
            stream,
            Utf8WithoutBom,
            detectEncodingFromByteOrderMarks: false,
            leaveOpen: true);
        await using var writer = new StreamWriter(
            stream,
            Utf8WithoutBom,
            bufferSize: 1024,
            leaveOpen: true)
        {
            NewLine = "\n",
            AutoFlush = true
        };

        var json = JsonSerializer.Serialize(request);
        await writer.WriteLineAsync(json.AsMemory(), cancellationToken);
        var responseLine = await reader.ReadLineAsync(cancellationToken);

        if (string.IsNullOrWhiteSpace(responseLine))
        {
            throw new IOException("SketchUp closed the connection without a response.");
        }

        return JsonSerializer.Deserialize<TResponse>(responseLine, JsonOptions)
            ?? throw new IOException("SketchUp returned an invalid response.");
    }

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new SketchUpObjectJsonConverter());
        return options;
    }

    #endregion
}
