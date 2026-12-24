using System.Text.Json.Serialization;

namespace SketchupLink.Client;

public abstract class BridgeResponse
{
    [JsonPropertyName("ok")]
    public bool Ok { get; init; }

    [JsonPropertyName("command")]
    public string? Command { get; init; }

    [JsonPropertyName("error")]
    public string? Error { get; init; }

    public void EnsureSuccess(string fallbackError = "SketchUp rejected the command.")
    {
        if (!Ok)
        {
            throw new InvalidOperationException(Error ?? fallbackError);
        }
    }
}
