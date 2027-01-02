using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace XLines.Desk.Hosting.Tests;

/// <summary>
/// The gate behind a host's own status-code pages, over a real loopback listener: what a visitor is
/// answered when they guess too often, and when another site sends them to sign-out.
/// </summary>
public class DeskAccessPipelineTests
{
    private const string Hash =
        "pbkdf2-sha256.600000.WS+gSSSb5yllgWZUr3o8XA==.E3SPAqf5NZGklCRLyeVnTXgvfy9d0DhRC8ZzXFUquHQ=";

    private static async Task<WebApplication> Start()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
        builder.Logging.ClearProviders();
        builder.Configuration.AddInMemoryCollection(
        [
            new KeyValuePair<string, string?>("Access:Mode", "Gated"),
            new KeyValuePair<string, string?>("Access:OperatorCodeHash", Hash),
        ]);
        builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
        builder.Services.AddAntiforgery();
        builder.Services.AddSingleton(new DeskBrand("X", "TEST", "test desk"));
        builder.Services.AddDeskAccess(builder.Configuration);

        var app = builder.Build();
        app.Urls.Add("http://127.0.0.1:0");
        app.UseStatusCodePagesWithReExecute("/not-found");
        app.UseDeskAccess();
        app.UseAntiforgery();
        app.MapDeskAccess();
        await app.StartAsync();
        return app;
    }

    private static HttpClient Client(WebApplication app)
        => new(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = new Uri(app.Urls.First()) };

    [Fact]
    public async Task The_sixth_guess_in_a_minute_is_told_to_wait()
    {
        await using var app = await Start();
        using var client = Client(app);

        HttpResponseMessage? answer = null;
        for (var i = 0; i < 6; i++)
        {
            answer?.Dispose();
            answer = await client.PostAsync("/signin",
                new FormUrlEncodedContent([new KeyValuePair<string, string>("code", "")]));
        }

        using (answer)
        {
            Assert.Equal(HttpStatusCode.TooManyRequests, answer!.StatusCode);
            Assert.Equal(TimeSpan.FromMinutes(1), answer.Headers.RetryAfter?.Delta);
            Assert.Equal("text/plain", answer.Content.Headers.ContentType?.MediaType);
            Assert.Equal("Too many attempts. Wait a minute, then try again.", await answer.Content.ReadAsStringAsync());
        }
    }

    [Theory]
    [InlineData("cross-site", "/")]
    [InlineData("same-origin", "/signin")]
    [InlineData(null, "/signin")]
    public async Task Sign_out_ignores_a_link_from_another_site(string? from, string sentTo)
    {
        await using var app = await Start();
        using var client = Client(app);
        using var request = new HttpRequestMessage(HttpMethod.Get, "/signout");
        if (from is not null)
            request.Headers.Add("Sec-Fetch-Site", from);

        using var answer = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Redirect, answer.StatusCode);
        Assert.Equal(sentTo, answer.Headers.Location?.OriginalString);
    }
}
