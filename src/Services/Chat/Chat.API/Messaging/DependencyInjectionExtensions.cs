using Chat.Messaging;
using FluentValidation;
using MassTransit;
using Microsoft.Extensions.DependencyInjection.Extensions;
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

        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<IChatEventPublisher, ChatEventPublisher>();
        // FastEndpoints only resolves validators that match an endpoint's request.
        services.AddSingleton<IValidator<MessageProcessedEvent>, MessageProcessedEventValidator>();

        // Host start waits until the queue is bound; a fanout exchange drops events that reach it before a
        // queue is bound.
        services.AddOptions<MassTransitHostOptions>().Configure(options => options.WaitUntilStarted = true);

        services.AddMassTransit(x =>
        {
            x.AddConsumer<MessageProcessedConsumer>();

            x.UsingRabbitMq((context, cfg) =>
            {
                cfg.Host(new Uri(rabbitMqConfigurations.Uri), h =>
                {
                    h.Username(rabbitMqConfigurations.Username);
                    h.Password(rabbitMqConfigurations.Password);
                });

                cfg.ClearSerialization();
                cfg.UseRawJsonSerializer(isDefault: true);

                cfg.Message<CloudEvent<MessageCreatedEvent>>(c => c.SetEntityName(MessageCreatedEvent.ExchangeName));
                cfg.Publish<CloudEvent<MessageCreatedEvent>>(p => p.ExchangeType = ExchangeType.Fanout);

                // Every Chat.API instance consumes from this one queue; SignalR's backplane reaches clients
                // connected to the other instances.
                cfg.ReceiveEndpoint(MessageProcessedQueue, endpoint =>
                {
                    endpoint.ConfigureConsumeTopology = false;
                    endpoint.PublishFaults = false;
                    endpoint.UseRawJsonDeserializer(RawSerializerOptions.AnyMessageType, isDefault: true);
                    endpoint.Bind(MessageProcessedEvent.ExchangeName, exchange => exchange.ExchangeType = ExchangeType.Fanout);

                    endpoint.UseMessageRetry(retry =>
                    {
                        retry.Ignore<ValidationException>();
                        retry.Incremental(10, TimeSpan.FromMilliseconds(50), TimeSpan.FromMilliseconds(100));
                    });

                    endpoint.ConfigureConsumer<MessageProcessedConsumer>(context);
                });
            });
        });

        return services;
    }
}
