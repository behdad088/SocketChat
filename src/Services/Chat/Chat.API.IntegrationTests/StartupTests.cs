using System.Net;
using System.Text.Json;
using Chat.API.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using StackExchange.Redis;

namespace Chat.API.IntegrationTests;

[Collection(ChatApiCollection.Name)]
public class StartupTests(ChatApiFixture fixture)
{
    [Fact]
    public async Task Startup_CreatesChatSchema_AndReportsPostgresHealthy()
    {
        using var client = fixture.Factory.CreateClient();

        var response = await client.GetAsync("/hc");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        body.RootElement.GetProperty("entries").GetProperty("postgres").GetProperty("status").GetString()
            .ShouldBe("Healthy");

        await using var connection = new NpgsqlConnection(fixture.PostgresConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "select to_regclass('public.mt_doc_profiledocument')::text", connection);
        (await command.ExecuteScalarAsync()).ShouldBe("mt_doc_profiledocument");
    }

    [Fact]
    public async Task Startup_ReportsRedisHealthy()
    {
        using var client = fixture.Factory.CreateClient();

        var response = await client.GetAsync("/hc");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await HealthStatusAsync(response, "redis")).ShouldBe("Healthy");
    }

    [Fact]
    public async Task Startup_ReportsTheRabbitMqBusHealthy()
    {
        using var client = fixture.Factory.CreateClient();

        var response = await client.GetAsync("/hc");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await HealthStatusAsync(response, "masstransit-bus")).ShouldBe("Healthy");
    }

    [Fact]
    public async Task Startup_WithRedisUnreachable_StartsAndReportsRedisUnhealthy()
    {
        // Port 1 has no listener, so every connection attempt is refused.
        // UseSetting reaches Program.cs, which reads the connection string before the host is built.
        await using var host = fixture.Factory.WithWebHostBuilder(builder =>
            builder.UseSetting("ConnectionStrings:Redis", "localhost:1,connectTimeout=500"));
        using var client = host.CreateClient();

        var response = await client.GetAsync("/hc");

        response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        (await HealthStatusAsync(response, "redis")).ShouldBe("Unhealthy");
        (await HealthStatusAsync(response, "postgres")).ShouldBe("Healthy");
        host.Services.GetRequiredService<IConnectionMultiplexer>().IsConnected.ShouldBeFalse();
    }

    private static async Task<string?> HealthStatusAsync(HttpResponseMessage response, string entry)
    {
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return body.RootElement.GetProperty("entries").GetProperty(entry).GetProperty("status").GetString();
    }
}
