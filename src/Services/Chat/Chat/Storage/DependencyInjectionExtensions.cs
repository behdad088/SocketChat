using Chat.Storage.Commands;
using Chat.Storage.Queries;
using JasperFx;
using Marten;
using Microsoft.Extensions.DependencyInjection;
using Weasel.Core;

namespace Chat.Storage;

public static class DependencyInjectionExtensions
{
    public static IServiceCollection AddChatStorage(this IServiceCollection services, string connectionString)
    {
        services
            .AddMarten(options => ConfigureMarten(options, connectionString))
            .UseLightweightSessions()
            .ApplyAllDatabaseChangesOnStartup();

        
        services.AddSingleton<UpsertProfileCommand>();
        services.AddSingleton<UpsertProfile>(sp => sp.GetRequiredService<UpsertProfileCommand>().Execute);
        
        services.AddSingleton<SetLastOnlineCommand>();
        services.AddSingleton<SetLastOnline>(sp => sp.GetRequiredService<SetLastOnlineCommand>().Execute);
        
        services.AddSingleton<GetProfileQuery>();
        services.AddSingleton<FindProfileByEmailQuery>();
        services.AddSingleton<FindProfileByEmail>(sp => sp.GetRequiredService<FindProfileByEmailQuery>().Execute);
        services.AddSingleton<GetProfile>(sp =>  sp.GetRequiredService<GetProfileQuery>().Execute);
        
        services.AddSingleton<GetProfilesQuery>();
        services.AddSingleton<GetProfiles>(sp => sp.GetRequiredService<GetProfilesQuery>().Execute);

        services.AddSingleton<ListProfileVersionsQuery>();
        services.AddSingleton<ListProfileVersions>(sp => sp.GetRequiredService<ListProfileVersionsQuery>().Execute);

        services.AddSingleton<DeleteUserDataCommand>();
        services.AddSingleton<DeleteUserData>(sp => sp.GetRequiredService<DeleteUserDataCommand>().Execute);

        services.AddSingleton<StartConversationCommand>();
        services.AddSingleton<StartConversation>(sp => sp.GetRequiredService<StartConversationCommand>().Execute);

        services.AddSingleton<GetChannelQuery>();
        services.AddSingleton<GetChannel>(sp => sp.GetRequiredService<GetChannelQuery>().Execute);

        services.AddSingleton<GetConversationQuery>();
        services.AddSingleton<GetConversation>(sp => sp.GetRequiredService<GetConversationQuery>().Execute);

        services.AddSingleton<SetChannelPreferencesCommand>();
        services.AddSingleton<SetChannelPreferences>(sp => sp.GetRequiredService<SetChannelPreferencesCommand>().Execute);
        
        services.AddSingleton<ListUserChannelsQuery>();
        services.AddSingleton<ListUserChannels>(sp => sp.GetRequiredService<ListUserChannelsQuery>().Execute);

        services.AddSingleton<SetReadReceiptsCommand>();
        services.AddSingleton<SetReadReceipts>(sp => sp.GetRequiredService<SetReadReceiptsCommand>().Execute);

        services.AddSingleton<GetUserSettingsQuery>();
        services.AddSingleton<GetUserSettings>(sp => sp.GetRequiredService<GetUserSettingsQuery>().Execute);

        services.AddSingleton<SavePushSubscriptionCommand>();
        services.AddSingleton<SavePushSubscription>(sp => sp.GetRequiredService<SavePushSubscriptionCommand>().Execute);

        services.AddSingleton<TrimPushSubscriptionsCommand>();
        services.AddSingleton<TrimPushSubscriptions>(
            sp => sp.GetRequiredService<TrimPushSubscriptionsCommand>().Execute);

        services.AddSingleton<DeletePushSubscriptionCommand>();
        services.AddSingleton<DeletePushSubscription>(
            sp => sp.GetRequiredService<DeletePushSubscriptionCommand>().Execute);

        services.AddSingleton<ListPushSubscriptionsQuery>();
        services.AddSingleton<ListPushSubscriptions>(sp => sp.GetRequiredService<ListPushSubscriptionsQuery>().Execute);

        services.AddSingleton<ListConversationPeersQuery>();
        services.AddSingleton<ListConversationPeers>(
            sp => sp.GetRequiredService<ListConversationPeersQuery>().Execute);

        services.AddSingleton<MarkChannelReadCommand>();
        services.AddSingleton<MarkChannelRead>(sp => sp.GetRequiredService<MarkChannelReadCommand>().Execute);

        services.AddSingleton<PersistMessageCommand>();
        services.AddSingleton<PersistMessage>(sp => sp.GetRequiredService<PersistMessageCommand>().Execute);

        services.AddSingleton<GetMessageQuery>();
        services.AddSingleton<GetMessage>(sp => sp.GetRequiredService<GetMessageQuery>().Execute);

        services.AddSingleton<GetMessagesPageQuery>();
        services.AddSingleton<GetMessagesPage>(sp => sp.GetRequiredService<GetMessagesPageQuery>().Execute);

        services.AddSingleton<GetMessageChangesQuery>();
        services.AddSingleton<GetMessageChanges>(sp => sp.GetRequiredService<GetMessageChangesQuery>().Execute);

        services.AddSingleton<EditMessageCommand>();
        services.AddSingleton<EditMessage>(sp => sp.GetRequiredService<EditMessageCommand>().Execute);

        services.AddSingleton<DeleteMessageCommand>();
        services.AddSingleton<DeleteMessage>(sp => sp.GetRequiredService<DeleteMessageCommand>().Execute);

        services.AddSingleton<SetReactionCommand>();
        services.AddSingleton<SetReaction>(sp => sp.GetRequiredService<SetReactionCommand>().Execute);

        services.AddSingleton<RemoveReactionCommand>();
        services.AddSingleton<RemoveReaction>(sp => sp.GetRequiredService<RemoveReactionCommand>().Execute);

        services.AddSingleton<PersistMessageCommand>();
        services.AddSingleton<PersistMessage>(sp => sp.GetRequiredService<PersistMessageCommand>().Execute);

        services.AddSingleton<GetMessageQuery>();
        services.AddSingleton<GetMessage>(sp => sp.GetRequiredService<GetMessageQuery>().Execute);

        services.AddSingleton<GetMessagesPageQuery>();
        services.AddSingleton<GetMessagesPage>(sp => sp.GetRequiredService<GetMessagesPageQuery>().Execute);

        services.AddSingleton<GetMessageChangesQuery>();
        services.AddSingleton<GetMessageChanges>(sp => sp.GetRequiredService<GetMessageChangesQuery>().Execute);

        services.AddSingleton<PersistMessageCommand>();
        services.AddSingleton<PersistMessage>(sp => sp.GetRequiredService<PersistMessageCommand>().Execute);

        services.AddSingleton<EditMessageCommand>();
        services.AddSingleton<EditMessage>(sp => sp.GetRequiredService<EditMessageCommand>().Execute);

        services.AddSingleton<DeleteMessageCommand>();
        services.AddSingleton<DeleteMessage>(sp => sp.GetRequiredService<DeleteMessageCommand>().Execute);
        
        return services;
    }

    public static void ConfigureMarten(StoreOptions options, string connectionString)
    {
        options.Connection(connectionString);
        options.UseSystemTextJsonForSerialization(EnumStorage.AsString);
        options.AutoCreateSchemaObjects = AutoCreate.CreateOrUpdate;
        options.Schema.Include<ChatMartenRegistry>();
    }
}
