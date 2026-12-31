using Chat.EventProcessor.IntegrationTests.Infrastructure;
using Chat.Messaging;
using FluentValidation;
using MassTransit;
using static Chat.EventProcessor.IntegrationTests.Infrastructure.IdentityEventPublisher;

namespace Chat.EventProcessor.IntegrationTests.Messaging;

[Collection(EventProcessorCollection.Name)]
public class DeadLetterExpiryTests(EventProcessorFixture fixture)
{
    private const string ProbeQueue = "dead-letter-expiry-test";

    private static readonly TimeSpan SevenDays = TimeSpan.FromDays(7);
    private static readonly TimeSpan DeadLetterTimeout = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task ErrorAndSkippedQueuesExpireMessagesAfterSevenDays()
    {
        var bus = Bus.Factory.CreateUsingRabbitMq(cfg =>
        {
            cfg.Host(fixture.RabbitMqUri, host =>
            {
                host.Username("rabbitmq");
                host.Password("rabbitmq");
            });
            cfg.ExpireDeadLetters();
            cfg.ReceiveEndpoint(ProbeQueue, endpoint => endpoint.Consumer<FailingProbeConsumer>());
        });
        await bus.StartAsync();
        try
        {
            var endpoint = await bus.GetSendEndpoint(new Uri($"queue:{ProbeQueue}"));
            await endpoint.Send(new ExpiryProbe());
            await endpoint.Send(new UnconsumedProbe());

            (await WaitForMessageAsync($"{ProbeQueue}_error")).ShouldBeTrue();
            (await WaitForMessageAsync($"{ProbeQueue}_skipped")).ShouldBeTrue();

            (await fixture.Identity.HasMessageTtlAsync($"{ProbeQueue}_error", SevenDays)).ShouldBeTrue();
            (await fixture.Identity.HasMessageTtlAsync($"{ProbeQueue}_skipped", SevenDays)).ShouldBeTrue();
            (await fixture.Identity.HasMessageTtlAsync(ProbeQueue, SevenDays)).ShouldBeFalse();
        }
        finally
        {
            await bus.StopAsync();
        }
    }

    [Theory]
    [InlineData("chat.identity.user.created", UserCreatedExchange)]
    [InlineData("chat.eventprocessor.message.created", "chat.message.created")]
    public async Task DeadLetteredEventsExpireAfterSevenDays(string queue, string exchange)
    {
        // No CloudEvent type, so the consumer rejects it with a ValidationException.
        var id = await fixture.Identity.PublishBodyAsync(exchange, "{}");

        (await fixture.Identity.WaitForErrorQueueAsync(queue, id)).ShouldNotBeNull();
        (await fixture.Identity.HasMessageTtlAsync($"{queue}_error", SevenDays)).ShouldBeTrue();
        (await fixture.Identity.HasMessageTtlAsync(queue, SevenDays)).ShouldBeFalse();
    }

    private async Task<bool> WaitForMessageAsync(string queue)
    {
        var deadline = DateTime.UtcNow + DeadLetterTimeout;
        while (DateTime.UtcNow < deadline)
        {
            if (await fixture.Identity.CountMessagesIfExistsAsync(queue) > 0)
                return true;
            await Task.Delay(100);
        }

        return false;
    }

    public sealed record ExpiryProbe;

    public sealed record UnconsumedProbe;

    private sealed class FailingProbeConsumer : IConsumer<ExpiryProbe>
    {
        public Task Consume(ConsumeContext<ExpiryProbe> context) =>
            throw new ValidationException("Test probe always fails.");
    }
}
