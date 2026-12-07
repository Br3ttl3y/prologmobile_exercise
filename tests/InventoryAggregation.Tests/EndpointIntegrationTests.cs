using System.Net;
using InventoryAggregation.Api.Options;
using Microsoft.AspNetCore.Mvc.Testing;

namespace InventoryAggregation.Tests;

/// <summary>
/// Endpoint-level tests through the real host (WebApplicationFactory). Configuration is supplied
/// per test via UseSetting, so nothing leaks into the process environment.
/// </summary>
public class EndpointIntegrationTests
{
    private const string BaseUrlKey = $"{InventoryApiOptions.SectionName}:BaseUrl";
    private const string ApiKeyKey = $"{InventoryApiOptions.SectionName}:ApiKey";
    private const string MaxRetriesKey = $"{InventoryApiOptions.SectionName}:MaxRetries";

    [Fact]
    public async Task UpstreamFailureSurfacesAs502ProblemJson()
    {
        using var factory = NewFactory();
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/inventory/summary");

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.StartsWith("application/problem+json", response.Content.Headers.ContentType!.MediaType);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("Upstream inventory API unavailable", body); // the generic title — no upstream detail leaks
    }

    [Fact]
    public void InvalidPageSizeFailsAtStartup_NotOnFirstRequest()
    {
        // A PageSize outside the upstream's 1-25 limit must die at startup — not as an unhandled
        // 500 on every request.
        using var factory = NewFactory($"{InventoryApiOptions.SectionName}:PageSize", "30");

        var ex = Record.Exception(() => factory.CreateClient());

        Assert.NotNull(ex);
        Assert.Contains("PageSize", MessageChain(ex), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SuccessfulFetchThroughTheRealHost_ReturnsCategorySummary()
    {
        // A real (local, in-process) upstream on a loopback port serves one short page, so the fetch
        // stops after a single request. No fakes above the HTTP boundary.
        using var upstream = LocalUpstream.Start();
        using var factory = NewFactory(
            BaseUrlKey, $"http://127.0.0.1:{upstream.Port}",
            $"{InventoryApiOptions.SectionName}:MinRequestIntervalMs", "0");
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/inventory/summary");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("Electronics", body);
        Assert.Contains("home & kitchen", body); // the upstream's padded label is trimmed for display
    }

    private static WebApplicationFactory<Program> NewFactory(params string[] settings)
    {
        // Defaults shared by every test: a base URL nothing listens on (port 9, "discard"), so the
        // failure tests get a deterministic connection refusal — and no retries, so they fail fast.
        var all = new List<string> { BaseUrlKey, "http://127.0.0.1:9", ApiKeyKey, "test-key", MaxRetriesKey, "0" };
        all.AddRange(settings);

        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            for (var i = 0; i < all.Count; i += 2)
                builder.UseSetting(all[i], all[i + 1]);
        });
    }

    private static string MessageChain(Exception ex)
    {
        var messages = new List<string>();
        for (var e = ex; e is not null; e = e.InnerException)
            messages.Add(e.Message);
        return string.Join(" > ", messages);
    }
}