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

    [Fact]
    public async Task Startup_WithRabbitMqUnreachable_StartsAndReportsTheBusNotHealthy()
    {
        await using var host = fixture.Factory.WithWebHostBuilder(builder =>
            builder.UseSetting("RabbitMQ:Uri", "rabbitmq://localhost:1"));

        // A host that waits for the broker never finishes starting, so the request is bounded.
        var response = await Task.Run(async () =>
        {
            using var client = host.CreateClient();
            return await client.GetAsync("/hc");
        }).WaitAsync(TimeSpan.FromSeconds(20));

        (await HealthStatusAsync(response, "masstransit-bus")).ShouldNotBe("Healthy");
        (await HealthStatusAsync(response, "postgres")).ShouldBe("Healthy");
        (await HealthStatusAsync(response, "redis")).ShouldBe("Healthy");
    }

    private static async Task<string?> HealthStatusAsync(HttpResponseMessage response, string entry)
    {
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return body.RootElement.GetProperty("entries").GetProperty(entry).GetProperty("status").GetString();
    }
}
