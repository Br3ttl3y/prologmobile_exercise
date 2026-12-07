using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;

namespace InventoryAggregation.Tests;

/// <summary>
/// One integration test through the real host: proves the composition root wires everything up
/// and that an upstream failure surfaces as a 502 Problem+JSON — never as an unhandled exception.
/// The "upstream" is http://127.0.0.1:9 (the discard port): connection is refused instantly, no network needed.
/// </summary>
public class EndpointIntegrationTests : IDisposable
{
    private readonly WebApplicationFactory<Program> _factory;

    public EndpointIntegrationTests()
    {
        Environment.SetEnvironmentVariable("InventoryApi__BaseUrl", "http://127.0.0.1:9");
        Environment.SetEnvironmentVariable("InventoryApi__ApiKey", "test-key");
        Environment.SetEnvironmentVariable("InventoryApi__MaxRetries", "0"); // fail on the first refused connection
        _factory = new WebApplicationFactory<Program>();
    }

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task UpstreamFailureMapsTo502ProblemJson()
    {
        var client = _factory.CreateClient();

        using var response = await client.GetAsync("/api/inventory/summary");

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("Upstream inventory API unavailable", body);
    }
}
