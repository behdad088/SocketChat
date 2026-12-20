using System.Diagnostics;

namespace Chat.Messaging;

public static class CloudEventTelemetry
{
    public static Activity? StartCloudEventPublishActivity<TEvent>(
        this ActivitySource activitySource,
        CloudEvent<TEvent> cloudEvent,
        string exchangeName) where TEvent : class
    {
        var activity = activitySource.StartActivity(
            $"publish {exchangeName}",
            ActivityKind.Producer,
            parentContext: default,
            Tags(cloudEvent, exchangeName, "send"));

        if (activity is not null)
        {
            cloudEvent.TraceParent = activity.Id;
            cloudEvent.TraceState = activity.TraceStateString;
        }

        return activity;
    }

    public static Activity? StartCloudEventProcessActivity<TEvent>(
        this ActivitySource activitySource,
        CloudEvent<TEvent> cloudEvent,
        string exchangeName) where TEvent : class
    {
        ActivityContext.TryParse(cloudEvent.TraceParent, cloudEvent.TraceState, isRemote: true, out var parentContext);

        return activitySource.StartActivity(
            $"process {exchangeName}",
            ActivityKind.Consumer,
            parentContext,
            Tags(cloudEvent, exchangeName, "process"));
    }

    private static ActivityTagsCollection Tags<TEvent>(
        CloudEvent<TEvent> cloudEvent,
        string exchangeName,
        string operationType) where TEvent : class => new()
    {
        ["messaging.system"] = "rabbitmq",
        ["messaging.destination.name"] = exchangeName,
        ["messaging.operation.type"] = operationType,
        ["cloudevents.event_id"] = cloudEvent.Id,
        ["cloudevents.event_type"] = cloudEvent.Type,
        ["cloudevents.event_source"] = cloudEvent.Source,
        ["cloudevents.event_spec_version"] = cloudEvent.SpecVersion
    };
}
