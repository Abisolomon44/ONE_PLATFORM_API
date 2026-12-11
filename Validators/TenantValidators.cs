using FluentValidation;

namespace ONEERP.Platform.API.Validators;

public class CreateTenantRequestValidator : AbstractValidator<DTOs.CreateTenantRequest>
{
    private static readonly string[] ReservedDatabases = { "master", "model", "msdb", "tempdb", "oneerp_platform" };

    public CreateTenantRequestValidator()
    {
        RuleFor(x => x.TenantName).NotEmpty().MaximumLength(200);
        RuleFor(x => x.CompanyName).NotEmpty().MaximumLength(200);
        RuleFor(x => x.BusinessTypeName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.IndustryTypeName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.BusinessCategoryName).NotEmpty().MaximumLength(150);
        RuleFor(x => x.ContactEmail).EmailAddress().When(x => !string.IsNullOrWhiteSpace(x.ContactEmail));
        RuleFor(x => x.TenantCode).NotEmpty().MaximumLength(50)
            .Matches("^[A-Za-z0-9_-]+$").WithMessage("Tenant code may only contain letters, digits, underscores and hyphens.");
        RuleFor(x => x.DatabaseName).NotEmpty().MaximumLength(128)
            .Matches("^[A-Za-z0-9_]+$").WithMessage("Database name may only contain letters, digits and underscores.")
            .Must(name => !ReservedDatabases.Contains(name.ToLowerInvariant()))
            .WithMessage("Database name is a reserved system database.");
        RuleFor(x => x.PlanId).GreaterThan(0).WithMessage("A plan must be selected.");
        RuleFor(x => x.AdminUsername).NotEmpty().MaximumLength(100)
            .Matches("^[A-Za-z0-9_]+$").WithMessage("Admin username may only contain letters, digits and underscores.");
        RuleFor(x => x.AdminUsername).Must(name => !string.Equals(name, "oneerp", StringComparison.OrdinalIgnoreCase))
            .WithMessage("The username 'oneerp' is reserved for the default SuperAdmin.");
        RuleFor(x => x.AdminPassword).NotEmpty().MinimumLength(8).MaximumLength(128)
            .Must(password => password is not null && password.Any(char.IsUpper)).WithMessage("Admin password must contain an uppercase letter.")
            .Must(password => password is not null && password.Any(char.IsLower)).WithMessage("Admin password must contain a lowercase letter.")
            .Must(password => password is not null && password.Any(char.IsDigit)).WithMessage("Admin password must contain a number.")
            .Must(password => password is not null && password.Any(ch => !char.IsLetterOrDigit(ch) && !char.IsWhiteSpace(ch))).WithMessage("Admin password must contain a special character.")
            .Must(password => password is null || !password.Any(char.IsWhiteSpace)).WithMessage("Admin password cannot contain spaces.");
        RuleFor(x => x.SubscriptionEnd).GreaterThan(x => x.SubscriptionStart)
            .WithMessage("Subscription end date must be after the start date.");
        RuleFor(x => x.SubscriptionEnd).GreaterThan(DateTime.UtcNow)
            .WithMessage("Subscription end date must be in the future.");
        RuleFor(x => x.Status).Must(BeValidStatus).WithMessage("Status must be Active or Suspended.");
    }

    private static bool BeValidStatus(string? status)
        => string.IsNullOrWhiteSpace(status) || status is "Active" or "Suspended";
}

public class UpdateTenantRequestValidator : AbstractValidator<DTOs.UpdateTenantRequest>
{
    public UpdateTenantRequestValidator()
    {
        RuleFor(x => x.TenantName).NotEmpty().MaximumLength(200);
        RuleFor(x => x.CompanyName).NotEmpty().MaximumLength(200);
        RuleFor(x => x.ContactEmail).EmailAddress().When(x => !string.IsNullOrWhiteSpace(x.ContactEmail));
        RuleFor(x => x.Status).Must(BeValidStatus).WithMessage("Status must be Active or Suspended.");
    }

    private static bool BeValidStatus(string? status)
        => string.IsNullOrWhiteSpace(status) || status is "Active" or "Suspended";
}

public class CreateSubscriptionRequestValidator : AbstractValidator<DTOs.CreateSubscriptionRequest>
{
    public CreateSubscriptionRequestValidator()
    {
        RuleFor(x => x.TenantId).GreaterThan(0);
        RuleFor(x => x.PlanId).GreaterThan(0);
        RuleFor(x => x.EndDate).GreaterThan(x => x.StartDate).WithMessage("End date must be after the start date.");
        RuleFor(x => x.EndDate).GreaterThan(DateTime.UtcNow).WithMessage("End date must be in the future.");
        RuleFor(x => x.Amount).GreaterThanOrEqualTo(0);
        RuleFor(x => x.Status).NotEmpty().MaximumLength(20);
    }
}
