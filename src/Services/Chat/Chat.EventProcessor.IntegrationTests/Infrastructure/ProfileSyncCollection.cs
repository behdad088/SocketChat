namespace Chat.EventProcessor.IntegrationTests.Infrastructure;

// A round compares every profile in the database, so these tests get their own database and run alone.
[CollectionDefinition(Name, DisableParallelization = true)]
public class ProfileSyncCollection : ICollectionFixture<EventProcessorFixture>
{
    public const string Name = "ProfileSync";
}
