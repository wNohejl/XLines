using XLines.Web.Components.Panels;

namespace XLines.Web.Tests;

/// <summary>A run's recorded error, in words: no exception type reaches the Runs or History windows.</summary>
public class RunErrorWordsTests
{
    [Theory]
    [InlineData("TimeoutException: espn: /scoreboard took longer than 10 s; the next poll asks again", "The request timed out.")]
    [InlineData("TaskCanceledException: The request was canceled due to the configured HttpClient.Timeout of 30 seconds elapsing.", "The request timed out.")]
    [InlineData("TaskCanceledException: A task was canceled.", "The run was cancelled.")]
    [InlineData("HttpRequestException: Response status code does not indicate success: 401 (Unauthorized).", "The provider refused the request.")]
    [InlineData("HttpRequestException: Response status code does not indicate success: 429 (Too Many Requests).", "The provider is limiting requests. Try again later.")]
    [InlineData("HttpRequestException: Response status code does not indicate success: 503 (Service Unavailable).", "The provider answered with an error (503).")]
    [InlineData("HttpRequestException: No such host is known. (api.the-odds-api.com:443)", "The provider could not be reached.")]
    [InlineData("HttpRequestException: No connection could be made because the target machine actively refused it.", "The provider could not be reached.")]
    [InlineData("DbUpdateException: the write failed.", "Unexpected error: the write failed.")]
    [InlineData("OddsFetchFailedException: the-odds-api: mlb answered and could not be read (JsonException: bad (1) token).",
        "the-odds-api: mlb answered and could not be read.")]
    public void An_exception_reads_as_a_sentence(string recorded, string said)
        => Assert.Equal(said, RunErrorWords.For(recorded));

    /// <summary>The sentence an exception is quoted after is kept.</summary>
    [Fact]
    public void Words_before_the_exception_stay()
        => Assert.Equal("Stopped after 8 consecutive failures against 'espn'. Last error: The request timed out.",
            RunErrorWords.For("Stopped after 8 consecutive failures against 'espn'. Last error: TimeoutException: too slow"));

    [Theory]
    [InlineData("Skipped: source is at its configured rate/credit budget.")]
    [InlineData("2 of 8 games without plays (0 failed).")]
    [InlineData("Stopped by the operator.")]
    public void A_sentence_passes_through(string recorded) => Assert.Equal(recorded, RunErrorWords.For(recorded));

    [Fact]
    public void Nothing_recorded_says_nothing() => Assert.Equal(string.Empty, RunErrorWords.For(null));
}
