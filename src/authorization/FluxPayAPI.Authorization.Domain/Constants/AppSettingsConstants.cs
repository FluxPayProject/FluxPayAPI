namespace FluxPayAPI.Authorization.Domain.Constants;

public static class AppSettingsConstants
{
    public const string AuthDatabaseConnectionString = "AUTH_DB_CONNECTION_STRING";

    public const string AzureAdSelection = "AzureAd";

    public const string ReverseProxySelection = "ReverseProxy";

    public const string EntraIdAuthSecret = "ENTRA_ID_AUTH_SECRET";

    public const string DevFrontendUrl = "DevFrontendUrl";

    public const string AllowedOrigins = "AllowedOrigins";

    public const string GrpcChannelAddresses = "GrpcChannelAddresses";

    public const string ValkeyUrl = "VALKEY_URL";

    public const string ValkeyPassword = "VALKEY_PASSWORD";
}
