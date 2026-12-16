// GatewayChatConsole — a minimal ChatGPT/Ollama-style chat client, but talking
// to YOUR Universal LLM Gateway instead of any single provider directly.
//
// This is intentionally plain HttpClient + System.Text.Json with no reference
// to any LlmGateway.* project: it's a stand-in for "any external application"
// (a real desktop app, a web backend, a mobile app's server, etc.) using the
// gateway exactly the way it would use OpenAI's API — same request shape,
// same streaming format, different base URL and key.
//
// Usage:
//   dotnet run --project samples\GatewayChatConsole
//   dotnet run --project samples\GatewayChatConsole -- --model auto
//   dotnet run --project samples\GatewayChatConsole -- --model gemma3:1b --base-url http://localhost:5080
//
// API key resolution, in order:
//   1. --api-key <key> on the command line
//   2. GATEWAY_API_KEY environment variable
//   3. scripts\.gateway-api-key.txt, found by walking up from this exe's
//      folder until the repo's "scripts" directory is found (the same file
//      Bootstrap-GatewayApiKey.ps1 writes)

using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

var options = ParseArgs(args);
var jsonOpts = new JsonSerializerOptions(JsonSerializerDefaults.Web);

var apiKey = options.ApiKey
    ?? Environment.GetEnvironmentVariable("GATEWAY_API_KEY")
    ?? FindSavedApiKey();

if (string.IsNullOrWhiteSpace(apiKey))
{
    WriteError("No API key found.");
    Console.WriteLine("Provide one via --api-key <key>, the GATEWAY_API_KEY environment variable,");
    Console.WriteLine(@"or run .\scripts\Bootstrap-GatewayApiKey.ps1 from the repo root first.");
    return 1;
}

var model = options.Model ?? "auto";
string? systemPrompt = null;
var history = new List<ChatMessage>();

using var http = new HttpClient { BaseAddress = new Uri(options.BaseUrl) };
http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
http.Timeout = Timeout.InfiniteTimeSpan; // we enforce our own Ctrl+C cancellation below

using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    // First Ctrl+C cancels the in-flight request (if any); a second press
    // lets the process die normally instead of hanging forever.
    if (!cts.IsCancellationRequested)
    {
        e.Cancel = true;
        cts.Cancel();
        WriteInfo("\n(cancelled — press Enter, or Ctrl+C again to exit)");
    }
};

PrintBanner(options.BaseUrl, model);

while (true)
{
    Console.ForegroundColor = ConsoleColor.Cyan;
    Console.Write("you> ");
    Console.ResetColor();

    var input = Console.ReadLine();
    if (input is null) break; // EOF (e.g. piped input ended)
    input = input.Trim();
    if (input.Length == 0) continue;

    if (input.StartsWith('/'))
    {
        var shouldExit = HandleCommand(input, ref model, ref systemPrompt, history, options.BaseUrl);
        if (shouldExit) break;
        continue;
    }

    history.Add(new ChatMessage("user", input));

    var messages = new List<ChatMessage>();
    if (!string.IsNullOrWhiteSpace(systemPrompt)) messages.Add(new ChatMessage("system", systemPrompt));
    messages.AddRange(history);

    Console.ForegroundColor = ConsoleColor.Green;
    Console.Write($"{model}> ");
    Console.ResetColor();

    string? assistantText;
    try
    {
        if (cts.IsCancellationRequested)
        {
            // Reset after a prior cancellation so the next turn can run.
            cts.TryReset();
        }
        assistantText = await StreamChatAsync(http, options.BaseUrl, model, messages, jsonOpts, cts.Token);
    }
    catch (OperationCanceledException)
    {
        assistantText = null;
    }
    catch (HttpRequestException ex)
    {
        WriteError($"\nRequest failed: {ex.Message}");
        assistantText = null;
    }

    Console.WriteLine();
    Console.WriteLine();

    if (!string.IsNullOrEmpty(assistantText))
    {
        history.Add(new ChatMessage("assistant", assistantText));
    }
    else
    {
        // Don't leave a dangling unanswered user turn in history.
        history.RemoveAt(history.Count - 1);
    }
}

return 0;

// ---------------------------------------------------------------------
// Streaming call to POST /v1/chat/completions, printing tokens live and
// returning the full assembled text so it can be appended to history.
// ---------------------------------------------------------------------
static async Task<string?> StreamChatAsync(
    HttpClient http, string baseUrl, string model, List<ChatMessage> messages, JsonSerializerOptions jsonOpts, CancellationToken cancellationToken)
{
    var requestBody = new ChatCompletionRequest
    {
        Model = model,
        Stream = true,
        Messages = messages,
    };

    using var request = new HttpRequestMessage(HttpMethod.Post, "v1/chat/completions")
    {
        Content = JsonContent(requestBody, jsonOpts),
    };

    using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

    if (!response.IsSuccessStatusCode)
    {
        var errorBody = await response.Content.ReadAsStringAsync(cancellationToken);
        WriteError($"\nHTTP {(int)response.StatusCode}: {errorBody}");
        return null;
    }

    var sb = new StringBuilder();
    await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
    using var reader = new StreamReader(stream, Encoding.UTF8);

    string? line;
    while (!cancellationToken.IsCancellationRequested && (line = await reader.ReadLineAsync(cancellationToken)) is not null)
    {
        if (string.IsNullOrWhiteSpace(line) || !line.StartsWith("data:", StringComparison.Ordinal)) continue;

        var payload = line["data:".Length..].Trim();
        if (payload == "[DONE]") break;

        ChatCompletionChunk? chunk;
        try
        {
            chunk = JsonSerializer.Deserialize<ChatCompletionChunk>(payload, jsonOpts);
        }
        catch (JsonException)
        {
            continue; // skip malformed/partial lines rather than aborting the whole stream
        }

        var delta = chunk?.Choices?.FirstOrDefault()?.Delta?.Content;
        if (!string.IsNullOrEmpty(delta))
        {
            Console.Write(delta);
            sb.Append(delta);
        }
    }

    return sb.ToString();
}

static HttpContent JsonContent(object body, JsonSerializerOptions jsonOpts) =>
    new StringContent(JsonSerializer.Serialize(body, jsonOpts), Encoding.UTF8, "application/json");

static bool HandleCommand(
    string input, ref string model, ref string? systemPrompt, List<ChatMessage> history, string baseUrl)
{
    var parts = input.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
    var command = parts[0].ToLowerInvariant();
    var arg = parts.Length > 1 ? parts[1].Trim() : null;

    switch (command)
    {
        case "/exit":
        case "/quit":
            return true;

        case "/model":
            if (string.IsNullOrWhiteSpace(arg))
            {
                WriteInfo($"Current model: {model}");
            }
            else
            {
                model = arg;
                WriteInfo($"Model set to: {model}");
            }
            return false;

        case "/system":
            systemPrompt = string.IsNullOrWhiteSpace(arg) ? null : arg;
            WriteInfo(systemPrompt is null ? "System prompt cleared." : $"System prompt set: {systemPrompt}");
            return false;

        case "/clear":
            history.Clear();
            WriteInfo("Conversation history cleared.");
            return false;

        case "/help":
            PrintBanner(baseUrl, model);
            return false;

        default:
            WriteError($"Unknown command: {command} (try /help)");
            return false;
    }
}

static string? FindSavedApiKey()
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    for (var i = 0; i < 8 && dir is not null; i++, dir = dir.Parent)
    {
        var candidate = Path.Combine(dir.FullName, "scripts", ".gateway-api-key.txt");
        if (File.Exists(candidate))
        {
            return File.ReadAllText(candidate).Trim();
        }
    }
    return null;
}

static CommandLineOptions ParseArgs(string[] args)
{
    string? apiKey = null;
    string? model = null;
    var baseUrl = "http://localhost:5080";

    for (var i = 0; i < args.Length; i++)
    {
        switch (args[i])
        {
            case "--api-key" when i + 1 < args.Length:
                apiKey = args[++i];
                break;
            case "--model" when i + 1 < args.Length:
                model = args[++i];
                break;
            case "--base-url" when i + 1 < args.Length:
                baseUrl = args[++i].TrimEnd('/');
                break;
        }
    }

    return new CommandLineOptions(apiKey, model, baseUrl);
}

static void PrintBanner(string baseUrl, string model)
{
    Console.ForegroundColor = ConsoleColor.DarkGray;
    Console.WriteLine("Universal LLM Gateway — chat console");
    Console.WriteLine($"  gateway:  {baseUrl}");
    Console.WriteLine($"  model:    {model}");
    Console.WriteLine("  commands: /model <name>  /system <prompt>  /clear  /exit");
    Console.ResetColor();
    Console.WriteLine();
}

static void WriteInfo(string message)
{
    Console.ForegroundColor = ConsoleColor.DarkGray;
    Console.WriteLine(message);
    Console.ResetColor();
}

static void WriteError(string message)
{
    Console.ForegroundColor = ConsoleColor.Red;
    Console.WriteLine(message);
    Console.ResetColor();
}

// ---------------------------------------------------------------------
// Wire types — same OpenAI-compatible shape the gateway's /v1/chat/completions
// speaks. A real application would usually get these for free from an
// existing OpenAI-compatible SDK instead of hand-rolling them like this.
// ---------------------------------------------------------------------

internal record CommandLineOptions(string? ApiKey, string? Model, string BaseUrl);

internal sealed record ChatMessage(
    [property: JsonPropertyName("role")] string Role,
    [property: JsonPropertyName("content")] string Content);

internal sealed class ChatCompletionRequest
{
    [JsonPropertyName("model")] public required string Model { get; init; }
    [JsonPropertyName("stream")] public bool Stream { get; init; }
    [JsonPropertyName("messages")] public required List<ChatMessage> Messages { get; init; }
}

internal sealed class ChatCompletionChunk
{
    [JsonPropertyName("choices")] public List<ChatCompletionChunkChoice>? Choices { get; init; }
}

internal sealed class ChatCompletionChunkChoice
{
    [JsonPropertyName("delta")] public ChatCompletionDelta? Delta { get; init; }
}

internal sealed class ChatCompletionDelta
{
    [JsonPropertyName("content")] public string? Content { get; init; }
}
