using System.Text.Json;
using Chat.API.IntegrationTests.Infrastructure;
using Chat.Api.Messaging;
using Chat.Messaging;
using Microsoft.Extensions.DependencyInjection;

namespace Chat.API.IntegrationTests.Messaging;

[Collection(ChatApiCollection.Name)]
public class MessageCreatedPublishTests(ChatApiFixture fixture)
{
    [Fact]
    public async Task Publish_PutsARawJsonCloudEventOnTheExchange()
    {
        // Arrange
        var queue = await fixture.Broker.BindQueueAsync("chat.message.created");
        var publisher = fixture.Factory.Services.GetRequiredService<IChatEventPublisher>();
        var messageId = Ulid.NewUlid().ToString();
        var conversationId = Ulid.NewUlid().ToString();
        var createdAt = new DateTimeOffset(2026, 12, 20, 10, 30, 15, 123, TimeSpan.Zero);

        // Act
        await publisher.PublishAsync(
            new MessageCreatedEvent(messageId, conversationId, "test-user-1", "test-user-2", "Test", null, createdAt),
            CancellationToken.None);

        // Assert
        using var json = await fixture.Broker.ReadJsonAsync(queue);
        json.ShouldNotBeNull();
        var root = json.RootElement;
        root.GetProperty("type").GetString().ShouldBe("com.socketchat.chat.message.created");
        root.GetProperty("source").GetString().ShouldBe("urn:socketchat:chat-api");
        root.GetProperty("specversion").GetString().ShouldBe("1.0");
        root.GetProperty("datacontenttype").GetString().ShouldBe("application/json");
        Guid.Parse(root.GetProperty("id").GetString()!).Version.ShouldBe(7);
        root.GetProperty("traceparent").GetString().ShouldNotBeNull().ShouldMatch("^00-[0-9a-f]{32}-[0-9a-f]{16}-0[01]$");

        var data = root.GetProperty("data");
        data.GetProperty("message_id").GetString().ShouldBe(messageId);
        data.GetProperty("conversation_id").GetString().ShouldBe(conversationId);
        data.GetProperty("sender_id").GetString().ShouldBe("test-user-1");
        data.GetProperty("recipient_id").GetString().ShouldBe("test-user-2");
        data.GetProperty("content").GetString().ShouldBe("Test");
        data.GetProperty("replied_to").ValueKind.ShouldBe(JsonValueKind.Null);
        data.GetProperty("created_at").GetDateTimeOffset().ShouldBe(createdAt);
    }
}
