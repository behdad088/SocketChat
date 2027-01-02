using System.Net.Http.Headers;
using System.Text.Json;
using Chat.Api.Calls;
using Chat.Api.Hubs;
using Chat.Api.Presence;
using Chat.Api.Push;
using Chat.Api.Redis;
using Chat.Messaging;
using Chat.Storage.Commands;
using Chat.Storage.Queries;
using Marten;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using StackExchange.Redis;
using Testcontainers.PostgreSql;
using Testcontainers.RabbitMq;
using Testcontainers.Redis;

namespace Chat.API.IntegrationTests.Infrastructure;

public class ChatApiFixture : IAsyncLifetime
{
    private const ushort RabbitMqPort = 5672;

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder()
        .WithImage("postgres:16-alpine")
        .WithDatabase("chat_api_test")
        .WithUsername("postgres")
        .WithPassword("postgres")
        .Build();

    private readonly RedisContainer _redis = new RedisBuilder()
        .WithImage("redis:7-alpine")
        .Build();

    private readonly RabbitMqContainer _rabbitMq = new RabbitMqBuilder()
        .WithImage("rabbitmq:4-alpine")
        .WithUsername("rabbitmq")
        .WithPassword("rabbitmq")
        .Build();

    public WebApplicationFactory<Chat.Api.Program> Factory { get; private set; } = null!;

    public string PostgresConnectionString => _postgres.GetConnectionString();

    public string RedisConnectionString => _redis.GetConnectionString();

    public ChatEventBroker Broker { get; private set; } = null!;

    public ChatSeed Seed { get; private set; } = null!;

    public ChatFaults Faults { get; } = new();

    public RecordingWebPushSender Push { get; } = new();

    public async Task InitializeAsync()
    {
        await Task.WhenAll(_postgres.StartAsync(), _redis.StartAsync(), _rabbitMq.StartAsync());

        Environment.SetEnvironmentVariable("ConnectionStrings__ChatDB", PostgresConnectionString);
        Environment.SetEnvironmentVariable("ConnectionStrings__Redis", RedisConnectionString);
        Environment.SetEnvironmentVariable("Authentication__Authority", TestTokens.Issuer);
        Environment.SetEnvironmentVariable("Authentication__Audience", TestTokens.Audience);
        Environment.SetEnvironmentVariable("Logger__elasticsearch", "http://localhost:9200");
        Environment.SetEnvironmentVariable(
            "RabbitMQ__Uri", $"rabbitmq://{_rabbitMq.Hostname}:{_rabbitMq.GetMappedPublicPort(RabbitMqPort)}");
        Environment.SetEnvironmentVariable("RabbitMQ__Username", "rabbitmq");
        Environment.SetEnvironmentVariable("RabbitMQ__Password", "rabbitmq");
        Factory = CreateHost();
        await WaitForHealthyBusAsync();
        Seed = new ChatSeed(Factory.Services);

        Broker = await ChatEventBroker.CreateAsync(_rabbitMq.GetConnectionString());
    }

    // Limits high enough that no test reaches one unless it sets its own.
    private static readonly string[] RateLimitJars =
        ["SendBurst", "SendHourly", "Edit", "LookupMinute", "LookupDaily", "NewChat", "Requests", "Call", "CallSignal"];

    public WebApplicationFactory<Chat.Api.Program> CreateHost() =>
        new WebApplicationFactory<Chat.Api.Program>().WithWebHostBuilder(builder => RateLimitJars
            .Aggregate(builder, (host, jar) => host.UseSetting($"RateLimits:{jar}:Capacity", "100000"))
            .UseSetting("Presence:ConnectionTtl", "00:00:02")
            .UseSetting("Presence:HeartbeatInterval", "00:00:00.5")
            .UseSetting("Presence:OfflineGrace", "00:00:00.3")
            .UseSetting("Presence:SweepInterval", "00:00:00.1")
            .UseSetting("Presence:OfflineClaimLease", "00:00:01")
            .UseSetting("WebPush:PublicKey", TestWebPush.PublicKey)
            .UseSetting("WebPush:PrivateKey", TestWebPush.PrivateKey)
            .UseSetting("WebPush:Subject", TestWebPush.Subject)
            .UseSetting("WebPush:AdditionalEndpointHosts:0", "push.test")
            .UseSetting("Turn:Secret", TestTurn.Secret)
            .UseSetting("Turn:StunUrls:0", TestTurn.StunUrl)
            .UseSetting("Turn:TurnUrls:0", TestTurn.TurnUrl)
            .UseSetting("Calls:RingTimeout", "00:00:03")
            .UseSetting("Calls:ConnectTimeout", "00:00:02")
            .UseSetting("Calls:RejoinGrace", "00:00:02")
            .UseSetting("Calls:PushDelay", "00:00:00.5")
            .UseSetting("Calls:EntryFirstRetry", "00:00:02")
            .UseSetting("Calls:ClaimLease", "00:00:02")
            .UseSetting("Calls:SweepInterval", "00:00:00.1")
            .ConfigureTestServices(services =>
            {
                services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
                {
                    var configuration = new OpenIdConnectConfiguration { Issuer = TestTokens.Issuer };
                    configuration.SigningKeys.Add(TestTokens.SigningKey);
                    options.ConfigurationManager =
                        new StaticConfigurationManager<OpenIdConnectConfiguration>(configuration);
                });
                services.AddSingleton<IPendingMessageCache>(provider => new FaultyPendingMessageCache(
                    ActivatorUtilities.CreateInstance<PendingMessageCache>(provider), Faults));
                services.AddSingleton<IWebPushSender>(Push);
                services.AddSingleton<IPresenceStore>(provider => new FaultyPresenceStore(
                    ActivatorUtilities.CreateInstance<PresenceStore>(provider), Faults));
                services.AddSingleton<ICallStore>(provider => new FaultyCallStore(
                    ActivatorUtilities.CreateInstance<CallStore>(provider), Faults));
                services.AddSingleton<IChatEventPublisher>(provider => new FaultyChatEventPublisher(
                    ActivatorUtilities.CreateInstance<ChatEventPublisher>(provider, "urn:socketchat:chat-api"), Faults));
                services.ConfigureMarten(options =>
                {
                    options.Listeners.Add(new MessageCommitListener(Faults));
                    options.Logger(new DatabaseFaultLogger(Faults));
                });
                services.AddSingleton<ListConversationPeers>(provider =>
                {
                    var query = provider.GetRequiredService<ListConversationPeersQuery>();
                    return (session, parameters, ct) => Faults.TakePeerLookupFailure(parameters.UserId)
                        ? throw new InvalidOperationException("test")
                        : query.Execute(session, parameters, ct);
                });
                services.AddSingleton<SetLastOnline>(provider =>
                {
                    var command = provider.GetRequiredService<SetLastOnlineCommand>();
                    return (session, parameters) =>
                    {
                        if (Faults.LastOnlineFails(parameters.UserId))
                            throw new InvalidOperationException("test");
                        command.Execute(session, parameters);
                    };
                });
                services.AddSingleton<GetMessageChanges>(provider =>
                {
                    var query = provider.GetRequiredService<GetMessageChangesQuery>();
                    return async (session, parameters, ct) =>
                    {
                        foreach (var checkpoint in parameters.Checkpoints)
                            await Faults.RunBeforeMessageChangesAsync(checkpoint.ConversationId);
                        return await query.Execute(session, parameters, ct);
                    };
                });
            }));

    public static HubConnection BuildConnection(WebApplicationFactory<Chat.Api.Program> host, string? token)
    {
        var url = token is null ? $"http://localhost{ChatHub.Path}" : $"http://localhost{ChatHub.Path}?access_token={token}";
        return new HubConnectionBuilder()
            .WithUrl(url, options =>
            {
                options.Transports = HttpTransportType.LongPolling;
                options.HttpMessageHandlerFactory = _ => host.Server.CreateHandler();
            })
            .Build();
    }

    public async Task<HubConnection> ConnectAsync(WebApplicationFactory<Chat.Api.Program> host, string? token)
    {
        var connection = BuildConnection(host, token);
        try
        {
            await connection.StartAsync();
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    // The handshake completes before SignalR subscribes the user's channel, so a message sent as
    // soon as StartAsync returns can be published to no subscriber. Each host subscribes once per user.
    public async Task WaitForUserSubscribersAsync(string userId, int hosts)
    {
        await using var redis = await ConnectionMultiplexer.ConnectAsync(RedisConnectionString);
        var server = redis.GetServer(redis.GetEndPoints()[0]);
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (true)
        {
            var channels = (RedisResult[])server.Execute("PUBSUB", "CHANNELS", $"*:user:{userId}")!;
            if (channels.Length == 1)
            {
                var subscribers = (RedisResult[])server.Execute("PUBSUB", "NUMSUB", (string)channels[0]!)!;
                if ((long)subscribers[1] >= hosts)
                    return;
            }

            if (DateTime.UtcNow > deadline)
                throw new TimeoutException($"{hosts} host(s) did not subscribe the channel of {userId}.");
            await Task.Delay(50);
        }
    }

    // The host serves requests before the bus connects. A fanout exchange drops events that reach it before
    // the queue is bound, and the bus reports Healthy only once its receive endpoint is ready.
    private async Task WaitForHealthyBusAsync()
    {
        using var client = Factory.CreateClient();
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (true)
        {
            using var response = await client.GetAsync("/hc");
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var status = body.RootElement.GetProperty("entries").GetProperty("masstransit-bus")
                .GetProperty("status").GetString();
            if (status == "Healthy")
                return;

            if (DateTime.UtcNow > deadline)
                throw new TimeoutException($"The bus did not report Healthy; last status {status}.");
            await Task.Delay(100);
        }
    }

    public async Task<IReadOnlyList<(string Queue, int Prefetch)>> ListConsumersAsync()
    {
        var result = await _rabbitMq.ExecAsync(
            ["rabbitmqctl", "list_consumers", "--quiet", "--no-table-headers", "queue_name", "prefetch_count"]);
        return result.Stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Split('\t'))
            .Select(columns => (columns[0], int.Parse(columns[1])))
            .ToList();
    }

    public HttpClient CreateClient(string? token = null)
    {
        var client = Factory.CreateClient();
        if (token is not null)
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    public async Task DisposeAsync()
    {
        await Broker.DisposeAsync();
        await Factory.DisposeAsync();
        await Task.WhenAll(
            _postgres.DisposeAsync().AsTask(), _redis.DisposeAsync().AsTask(), _rabbitMq.DisposeAsync().AsTask());
    }
}
