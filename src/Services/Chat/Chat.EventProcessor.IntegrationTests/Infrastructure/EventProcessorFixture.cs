using Chat.EventProcessor.ProfileSync;
using Chat.Messaging;
using Chat.Storage.Commands;
using Chat.Storage.Documents;
using Marten;
using MassTransit;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Testcontainers.PostgreSql;
using Testcontainers.RabbitMq;

namespace Chat.EventProcessor.IntegrationTests.Infrastructure;

public class EventProcessorFixture : IAsyncLifetime
{
    private const ushort RabbitMqPort = 5672;

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder()
        .WithImage("postgres:16-alpine")
        .WithDatabase("chat_eventprocessor_test")
        .WithUsername("postgres")
        .WithPassword("postgres")
        .Build();

    private readonly RabbitMqContainer _rabbitMq = new RabbitMqBuilder()
        .WithImage("rabbitmq:4-alpine")
        .WithUsername("rabbitmq")
        .WithPassword("rabbitmq")
        .Build();

    public WebApplicationFactory<Chat.EventProcessor.Program> Factory { get; private set; } = null!;

    public string PostgresConnectionString => _postgres.GetConnectionString();

    public Uri RabbitMqUri => new($"rabbitmq://{_rabbitMq.Hostname}:{_rabbitMq.GetMappedPublicPort(RabbitMqPort)}");

    public IdentityEventPublisher Identity { get; private set; } = null!;

    public ConsumedMessages Consumed { get; } = new();

    public WriteConflicts Conflicts { get; } = new();

    public PersistFaults PersistFaults { get; } = new();

    public PublishFaults PublishFaults { get; } = new();

    public FakeIdentityUsers IdentityUsers { get; } = new();

    public int RetryLimit =>
        Factory.Services.GetRequiredService<IOptions<ConsumerRetryOptions>>().Value.RetryLimit;

    public async Task InitializeAsync()
    {
        await Task.WhenAll(_postgres.StartAsync(), _rabbitMq.StartAsync());

        Environment.SetEnvironmentVariable("ConnectionStrings__ChatDB", PostgresConnectionString);
        Environment.SetEnvironmentVariable(
            "RabbitMQ__Uri", RabbitMqUri.OriginalString);
        Environment.SetEnvironmentVariable("RabbitMQ__Username", "rabbitmq");
        Environment.SetEnvironmentVariable("RabbitMQ__Password", "rabbitmq");
        Environment.SetEnvironmentVariable("ProfileSync__IdentityBaseAddress", "http://localhost");
        Environment.SetEnvironmentVariable("ProfileSync__ClientSecret", "test-secret");
        Environment.SetEnvironmentVariable("ProfileSync__FirstDelay", "01:00:00");
        // Twelve fast retries: more than the eight an unexpected error gets.
        for (var index = 0; index < 12; index++)
            Environment.SetEnvironmentVariable($"ConsumerRetry__Intervals__{index}", "00:00:00.02");

        Factory = new WebApplicationFactory<Chat.EventProcessor.Program>().WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services =>
            {
                services.AddConsumeObserver(_ => Consumed);
                services.AddSingleton<UpsertProfile>(provider => Conflicts.Wrap(
                    provider.GetRequiredService<UpsertProfileCommand>().Execute,
                    provider.GetRequiredService<IDocumentStore>()));
                services.AddSingleton<PersistMessage>(provider => PersistFaults.Wrap(
                    provider.GetRequiredService<PersistMessageCommand>().Execute,
                    provider.GetRequiredService<IDocumentStore>()));
                services.AddSingleton<IChatEventPublisher>(provider => PublishFaults.Wrap(
                    ActivatorUtilities.CreateInstance<ChatEventPublisher>(
                        provider, "urn:socketchat:chat-eventprocessor")));
                services.AddSingleton<IIdentityUsers>(IdentityUsers);
            }));

        // Starts the host, which binds the queues before any test publishes.
        _ = Factory.Services;

        Identity = await IdentityEventPublisher.CreateAsync(_rabbitMq.GetConnectionString());
    }

    public async Task<ProfileDocument?> LoadProfileAsync(string userId)
    {
        await using var session = Factory.Services.GetRequiredService<IDocumentStore>().QuerySession();
        return await session.LoadAsync<ProfileDocument>(userId);
    }

    public async Task ResetProfilesAsync()
    {
        await using var session = Factory.Services.GetRequiredService<IDocumentStore>().LightweightSession();
        session.DeleteWhere<ProfileDocument>(_ => true);
        await session.SaveChangesAsync();
    }

    public async Task StoreProfileAsync(ProfileDocument profile)
    {
        await using var session = Factory.Services.GetRequiredService<IDocumentStore>().LightweightSession();
        session.Store(profile);
        await session.SaveChangesAsync();
    }

    public async Task<(string ConversationId, string UserId, string PeerId)> StartConversationAsync()
    {
        var (userId, peerId) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        await using var session = Factory.Services.GetRequiredService<IDocumentStore>().LightweightSession();
        var result = await new StartConversationCommand().Execute(
            session, new StartConversationParameters(userId, peerId, DateTimeOffset.UtcNow), CancellationToken.None);
        await session.SaveChangesAsync();
        return (result.ConversationId, userId, peerId);
    }

    public async Task<MessageDocument?> LoadMessageAsync(string messageId)
    {
        await using var session = Factory.Services.GetRequiredService<IDocumentStore>().QuerySession();
        return await session.LoadAsync<MessageDocument>(messageId);
    }

    public async Task DisposeAsync()
    {
        await Identity.DisposeAsync();
        await Factory.DisposeAsync();
        await Task.WhenAll(_postgres.DisposeAsync().AsTask(), _rabbitMq.DisposeAsync().AsTask());
    }
}
