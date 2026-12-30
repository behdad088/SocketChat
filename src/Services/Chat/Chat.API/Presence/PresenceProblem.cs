namespace Chat.Api.Presence;

public static class PresenceProblem
{
    public static IResult Unavailable() => TypedResults.Problem(
        statusCode: StatusCodes.Status503ServiceUnavailable,
        title: "Presence is unavailable.");
}
