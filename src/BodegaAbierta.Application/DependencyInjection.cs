using System.Text.Json;
using BodegaAbierta.Application.Auditing;
using BodegaAbierta.Application.Auth;
using BodegaAbierta.Application.Beneficiaries;
using BodegaAbierta.Application.Distributions;
using BodegaAbierta.Application.DonorPortal;
using BodegaAbierta.Application.Donors;
using BodegaAbierta.Application.FoodBanks;
using BodegaAbierta.Application.Rules;
using BodegaAbierta.Application.Rules.Evaluators;
using BodegaAbierta.Application.Intakes;
using BodegaAbierta.Application.Inventory;
using BodegaAbierta.Application.Policies;
using BodegaAbierta.Application.Privacy;
using BodegaAbierta.Application.Products;
using BodegaAbierta.Application.Reports;
using BodegaAbierta.Application.StorageLocations;
using BodegaAbierta.Application.Sync;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;

namespace BodegaAbierta.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        // Error keys match the JSON the client sent: "lines[0].quantity", not "Lines[0].Quantity".
        ValidatorOptions.Global.PropertyNameResolver = (_, member, _) =>
            member is null ? null : JsonNamingPolicy.CamelCase.ConvertName(member.Name);

        services.AddValidatorsFromAssembly(typeof(DependencyInjection).Assembly, includeInternalTypes: true);

        services.AddScoped<DonorService>();
        services.AddScoped<ProductService>();
        services.AddScoped<StorageLocationService>();
        services.AddScoped<DonationIntakeService>();
        services.AddScoped<InventoryLotService>();
        services.AddScoped<PolicySetService>();
        services.AddScoped<AuditEntryService>();
        services.AddScoped<ImpactReportService>();
        services.AddScoped<AuthService>();
        services.AddScoped<UserService>();
        services.AddOptions<AuthOptions>()
            .Validate(o => o.RefreshTokenDays is > 0 and <= 90, "Auth:RefreshTokenDays must be between 1 and 90.");
        services.AddOptions<ImpactReportOptions>()
            .Validate(o => o.KilogramsPerRation > 0, "ImpactReport:KilogramsPerRation must be greater than zero.")
            .Validate(o => o.Co2eKgPerKgFood >= 0, "ImpactReport:Co2eKgPerKgFood cannot be negative.")
            .Validate(o => o.MaxRangeDays > 0, "ImpactReport:MaxRangeDays must be greater than zero.");

        // Rules engine (Phase 4): one strategy per rule type; the engine receives them all as IEnumerable.
        services.AddScoped<IPolicyRuleEvaluator, FefoAllocationEvaluator>();
        services.AddScoped<IPolicyRuleEvaluator, ExpiryAlertEvaluator>();
        services.AddScoped<IPolicyRuleEvaluator, PickupWindowEvaluator>();
        services.AddScoped<IPolicyRuleEvaluator, BeneficiaryLimitEvaluator>();
        services.AddScoped<IPolicyRuleEvaluator, DonorDropOffHoursEvaluator>();
        services.AddScoped<IDistributionHistory, DistributionHistory>();
        services.AddScoped<PolicyEngine>();
        services.AddScoped<PolicyGate>();
        services.AddScoped<PolicyEvaluationService>();

        services.AddScoped<BeneficiaryService>();
        services.AddScoped<PersonalDataService>();
        services.AddScoped<SyncService>();
        services.AddScoped<FoodBankService>();
        services.AddScoped<DonorPortalService>();
        services.AddScoped<PickupSlotService>();
        services.AddScoped<DistributionPlanner>();
        services.AddScoped<DistributionService>();

        return services;
    }
}
