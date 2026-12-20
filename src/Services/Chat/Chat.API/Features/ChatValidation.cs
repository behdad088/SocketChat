using FluentValidation;

namespace Chat.Api.Features;

public static class ChatValidation
{
    public static IRuleBuilderOptions<T, string?> MustBeUppercaseUlid<T>(this IRuleBuilder<T, string?> rule) =>
        rule.Must(ChannelStates.IsUppercaseUlid)
            .WithMessage((_, value) => $"{value} is not an uppercase ULID.");
}
