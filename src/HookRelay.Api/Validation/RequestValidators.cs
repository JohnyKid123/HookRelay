using System.Text.Json;
using FluentValidation;
using HookRelay.Api.Contracts;

namespace HookRelay.Api.Validation;

public sealed class CreateSubscriptionRequestValidator : AbstractValidator<CreateSubscriptionRequest>
{
    public CreateSubscriptionRequestValidator()
    {
        RuleFor(x => x.TargetUrl)
            .NotEmpty()
            .Must(BeHttpUrl)
            .WithMessage("TargetUrl must be an absolute HTTP or HTTPS URL.");

        RuleFor(x => x.EventTypes)
            .NotEmpty()
            .WithMessage("At least one event type pattern is required.");

        RuleForEach(x => x.EventTypes)
            .NotEmpty()
            .MaximumLength(256)
            .Must(BeValidPattern)
            .WithMessage("Event type patterns must be exact names, prefix wildcards like 'order.*', or '*'.");

        RuleFor(x => x.Secret)
            .MinimumLength(8)
            .When(x => !string.IsNullOrWhiteSpace(x.Secret));

        RuleFor(x => x.MaxAttempts)
            .InclusiveBetween(1, 25)
            .When(x => x.MaxAttempts.HasValue);

        RuleFor(x => x.TimeoutSeconds)
            .InclusiveBetween(1, 60)
            .When(x => x.TimeoutSeconds.HasValue);
    }

    internal static bool BeHttpUrl(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    internal static bool BeValidPattern(string? pattern)
    {
        if (string.IsNullOrWhiteSpace(pattern))
        {
            return false;
        }

        pattern = pattern.Trim();
        if (pattern == "*")
        {
            return true;
        }

        if (pattern.Contains('*', StringComparison.Ordinal))
        {
            return pattern.EndsWith(".*", StringComparison.Ordinal)
                   && pattern.Count(c => c == '*') == 1
                   && pattern.Length > 2;
        }

        return true;
    }
}

public sealed class UpdateSubscriptionRequestValidator : AbstractValidator<UpdateSubscriptionRequest>
{
    public UpdateSubscriptionRequestValidator()
    {
        RuleFor(x => x.TargetUrl)
            .Must(CreateSubscriptionRequestValidator.BeHttpUrl)
            .When(x => x.TargetUrl is not null)
            .WithMessage("TargetUrl must be an absolute HTTP or HTTPS URL.");

        RuleFor(x => x.EventTypes)
            .NotEmpty()
            .When(x => x.EventTypes is not null);

        RuleForEach(x => x.EventTypes)
            .NotEmpty()
            .MaximumLength(256)
            .Must(CreateSubscriptionRequestValidator.BeValidPattern)
            .When(x => x.EventTypes is not null);

        RuleFor(x => x.MaxAttempts)
            .InclusiveBetween(1, 25)
            .When(x => x.MaxAttempts.HasValue);

        RuleFor(x => x.TimeoutSeconds)
            .InclusiveBetween(1, 60)
            .When(x => x.TimeoutSeconds.HasValue);
    }
}

public sealed class IngestEventRequestValidator : AbstractValidator<IngestEventRequest>
{
    public IngestEventRequestValidator()
    {
        RuleFor(x => x.EventType)
            .NotEmpty()
            .MaximumLength(256)
            .Must(type => !type.Contains('*', StringComparison.Ordinal))
            .WithMessage("EventType must be a concrete name and cannot contain wildcards.");

        RuleFor(x => x.Payload)
            .Must(payload => payload.ValueKind is JsonValueKind.Object or JsonValueKind.Array)
            .WithMessage("Payload must be a JSON object or array.");
    }
}
