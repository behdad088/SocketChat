namespace Chat.API.IntegrationTests.Infrastructure;

// A throwaway VAPID pair: the recording sender never uses it to reach a push service.
public static class TestWebPush
{
    public const string PublicKey =
        "BBxNNCn0GIVASYhS2vtsO4Gg_0AJK6ldyVCWhoMP2s0kFDjGofwlOTGj7DJK3KN7JVtt_tVkBhUtHT4IVw1N81o";

    public const string PrivateKey = "p8AGALbnpj_RoWU5W-tvRO5rVuc6tVkJlXJB80yEO_0";

    public const string Subject = "mailto:test@test.com";
}
