namespace FluxPayAPI.Consumer.Domain.Constants;

public static class AppSettingsConstants
{
    public const string AzureAd = "AzureAd";

    public const string ConsumerDatabaseConnectionString = "CONSUMER_DB_CONNECTION_STRING";

    public const string RabbitMqHost = "RabbitMqHost";
    public const string RabbitMqUsername = "RabbitMqUsername";
    public const string RabbitMqPassword = "RABBIT_MQ_PASSWORD";
    public const string ShouldCreateSeeds = "ShouldCreateSeeds";
    public const string ShouldCreateSeedsForAdmin = "ShouldCreateSeedsForAdmin";
    public const string NewUserSeedBalance = "NewUserSeedBalance";
}
