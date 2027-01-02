using System.Text.RegularExpressions;

namespace XLines.Web.Components.Panels;

/// <summary>
/// A run's recorded error as the desk says it. A run keeps an exception as its type and its message
/// ("HttpRequestException: …"), which is written for the log; Runs and History show a sentence
/// instead. What is not an exception — a budget refusal, a count of games with no answer — is
/// already a sentence and passes through, as do the words an exception is quoted after.
/// </summary>
public static partial class RunErrorWords
{
    public static string For(string? recorded)
    {
        if (string.IsNullOrWhiteSpace(recorded))
            return string.Empty;

        return Recorded().Match(recorded) is { Success: true } match
            ? recorded[..match.Index] + Say(match.Groups["type"].Value, match.Groups["message"].Value.Trim())
            : recorded;
    }

    private static string Say(string type, string message)
    {
        // Before the cancellations: an HTTP client's own time limit arrives as one.
        if (type.Contains("Timeout", StringComparison.Ordinal)
            || (IsCancellation(type) && Has(message, "timeout", "timed out")))
            return "The request timed out.";

        if (IsCancellation(type))
            return "The run was cancelled.";

        if (type is "HttpRequestException" or "SocketException")
        {
            if (Status().Match(message) is { Success: true } status)
                return status.Value switch
                {
                    "401" or "403" => "The provider refused the request.",
                    "429" => "The provider is limiting requests. Try again later.",
                    _ => $"The provider answered with an error ({status.Value})."
                };

            if (type == "SocketException"
                || Has(message, "no such host", "name or service not known", "name resolution", "refused",
                    "no connection could be made", "unreachable", "SSL connection"))
                return "The provider could not be reached.";
        }

        // Worded by the adapter that raised it. Only the exception it quotes in brackets goes.
        if (type == "OddsFetchFailedException")
            return Quoted().Replace(message, string.Empty);

        return message.Length == 0 ? "Unexpected error." : $"Unexpected error: {message}";
    }

    private static bool IsCancellation(string type) => type is "OperationCanceledException" or "TaskCanceledException";

    private static bool Has(string message, params string[] any)
        => any.Any(words => message.Contains(words, StringComparison.OrdinalIgnoreCase));

    [GeneratedRegex(@"\b(?<type>[A-Za-z_]\w*Exception)(?:`\d+)?: ?(?<message>.*)", RegexOptions.Singleline)]
    private static partial Regex Recorded();

    /// <summary>The status in .NET's own sentence: "…does not indicate success: 503 (Service Unavailable)."</summary>
    [GeneratedRegex(@"(?<=indicate success: )\d{3}")]
    private static partial Regex Status();

    [GeneratedRegex(@"\s*\([A-Za-z_]\w*Exception: .*\)", RegexOptions.Singleline)]
    private static partial Regex Quoted();
}
