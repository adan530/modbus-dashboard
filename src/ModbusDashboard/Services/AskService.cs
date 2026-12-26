using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ModbusDashboard.Services;

public sealed class AiOptions
{
    /// <summary>Any OpenAI-compatible endpoint: Ollama on this machine, OpenAI, and others.</summary>
    public string BaseUrl { get; set; } = "http://localhost:11434/v1";
    public string Model { get; set; } = "llama3.2";
    /// <summary>Not needed for Ollama. Set it with the AI__ApiKey environment variable, never in appsettings.json.</summary>
    public string ApiKey { get; set; } = "";
    /// <summary>0 gives the most consistent answers. Leave it out for services that don't accept it.</summary>
    public double? Temperature { get; set; }
}

public sealed record Answer(string Text, string Facts);

/// <summary>Answers questions about a device from its live readings. Read-only: it has no way to write registers.</summary>
public sealed class AskService(HttpClient http, IConfiguration config, ILogger<AskService> log)
{
    public const int MaxQuestionLength = 300;

    // Tested against llama3.2 (3B). Small models follow short, literal rules best.
    const string Instructions = """
        You explain live readings from an industrial device to the person operating it.
        Answer the question in 1 to 3 short plain sentences, without Markdown. Use only the facts below, with their values and times.
        If asked why a reading moved, give only the reason written next to that reading. If its reason is unknown, say the readings don't show why. Never link two readings yourself.
        If the facts have a WARNING, say it first. If asked whether something is normal, OK or safe, say what the facts say about its limits. If no limits are set for it, say you can't tell. Never promise that it is safe.
        You can't change the device. If asked to, say the operator can use "Write a register".
        If something is not listed below, say this device does not measure it.
        """;

    static readonly JsonSerializerOptions SkipNulls = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    readonly AiOptions _ai = config.GetSection("AI").Get<AiOptions>() ?? new();

    public async Task<Answer> AskAsync(Device device, string question, CancellationToken ct = default)
    {
        question = question.Trim();
        if (question.Length is 0 or > MaxQuestionLength)
            throw new InvalidOperationException($"Ask a question of up to {MaxQuestionLength} characters.");

        var facts = DeviceSnapshot.Build(device);

        var body = JsonSerializer.Serialize(new
        {
            model = _ai.Model,
            temperature = _ai.Temperature,
            messages = new[]
            {
                new { role = "system", content = $"{Instructions}\n\nFacts:\n{facts}" },
                new { role = "user", content = question }
            }
        }, SkipNulls);

        // StringContent sends a Content-Length header. JsonContent doesn't, and some small AI servers need it.
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{_ai.BaseUrl.TrimEnd('/')}/chat/completions")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };
        if (_ai.ApiKey != "") request.Headers.Authorization = new("Bearer", _ai.ApiKey);

        try
        {
            using var response = await http.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
            {
                log.LogWarning("AI service returned {Status}: {Body}", (int)response.StatusCode, await response.Content.ReadAsStringAsync(ct));
                throw new InvalidOperationException(Explain(response.StatusCode));
            }

            var reply = await response.Content.ReadFromJsonAsync<ChatReply>(ct);
            var text = reply?.Choices?.FirstOrDefault()?.Message?.Content?.Trim();
            return string.IsNullOrEmpty(text)
                ? throw new InvalidOperationException("The AI service sent an empty answer. Try again.")
                : new Answer(text, facts);
        }
        catch (HttpRequestException ex)
        {
            log.LogWarning("AI service unreachable: {Error}", ex.Message);
            throw new InvalidOperationException($"Can't reach the AI service at {_ai.BaseUrl}. The README explains how to start one.");
        }
        catch (JsonException)
        {
            throw new InvalidOperationException($"{_ai.BaseUrl} did not send a valid AI answer. Check the AI settings.");
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new InvalidOperationException("The AI service took too long to answer. Try again or use a smaller model.");
        }
    }

    string Explain(HttpStatusCode status) => status switch
    {
        HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => "The AI service rejected the API key. Check AI__ApiKey.",
        HttpStatusCode.NotFound => $"The AI service doesn't have the model \"{_ai.Model}\". With Ollama, run: ollama pull {_ai.Model}",
        HttpStatusCode.TooManyRequests => "The AI service is busy or your account limit is reached. Try again later.",
        _ => $"The AI service returned an error ({(int)status})."
    };

    sealed record ChatReply([property: JsonPropertyName("choices")] List<Choice>? Choices);
    sealed record Choice([property: JsonPropertyName("message")] Message? Message);
    sealed record Message([property: JsonPropertyName("content")] string? Content);
}
