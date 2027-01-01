using Chat.Messaging;
using FluentValidation;
using MassTransit;
using RabbitMQ.Client;
using Shared.Configurations;

namespace Chat.Api.Messaging;

public static class DependencyInjectionExtensions
{
    private const string MessageProcessedQueue = "chat.api.message.processed";

    public static IServiceCollection AddChatMessaging(
        this IServiceCollection services,
        ConfigurationManager configuration)
    {
        services.TrySetConfiguration<RabbitMqConfigurations>(configuration, out var rabbitMqConfigurations);

        services.AddChatEventPublisher("urn:socketchat:chat-api");
        services.AddConsumerRetry(configuration);
        // FastEndpoints only resolves validators that match an endpoint's request.
        services.AddSingleton<IValidator<MessageProcessedEvent>, MessageProcessedEventValidator>();

        services.AddMassTransit(x =>
        {
            x.AddConsumer<MessageProcessedConsumer>();
            x.AddConsumer<MessagePushConsumer>();

            x.UsingRabbitMq((context, cfg) =>
            {
                cfg.Host(new Uri(rabbitMqConfigurations.Uri), h =>
                {
                    h.Username(rabbitMqConfigurations.Username);
                    h.Password(rabbitMqConfigurations.Password);
                });
                cfg.ExpireDeadLetters();

                cfg.ClearSerialization();
                cfg.UseRawJsonSerializer(isDefault: true);

                cfg.Message<CloudEvent<MessageCreatedEvent>>(c => c.SetEntityName(MessageCreatedEvent.ExchangeName));
                cfg.Publish<CloudEvent<MessageCreatedEvent>>(p => p.ExchangeType = ExchangeType.Fanout);

                // Every Chat.API instance consumes from this one queue; SignalR's backplane reaches clients
                // connected to the other instances.
                cfg.ReceiveMessageProcessed<MessageProcessedConsumer>(context, MessageProcessedQueue);
                cfg.ReceiveMessageProcessed<MessagePushConsumer>(context, MessagePushConsumer.QueueName);
            });
        });

        return services;
    }

    private static void ReceiveMessageProcessed<TConsumer>(
        this IRabbitMqBusFactoryConfigurator cfg, IBusRegistrationContext context, string queue)
        where TConsumer : class, IConsumer<CloudEvent<MessageProcessedEvent>>
    {
        cfg.ReceiveEndpoint(queue, endpoint =>
        {
            endpoint.ConfigureConsumeTopology = false;
            endpoint.PublishFaults = false;
            endpoint.UseRawJsonDeserializer(RawSerializerOptions.AnyMessageType, isDefault: true);
            endpoint.Bind(MessageProcessedEvent.ExchangeName, exchange => exchange.ExchangeType = ExchangeType.Fanout);

            endpoint.UseConsumerRetry(context);

            endpoint.ConfigureConsumer<TConsumer>(context);
        });
    }
}
