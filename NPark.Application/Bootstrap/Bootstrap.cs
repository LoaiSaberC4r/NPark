using NPark.Application.Services;
using NPark.Application.Feature.Finance;
using NPark.Application.Feature.ParkingMembershipsManagement;
using BuildingBlock.Application.Behaviors;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;

namespace NPark.Application.Bootstrap
{
    public static class Bootstrap
    {
        //Mediator Injection
        private static IServiceCollection AddMediatorInjection(this IServiceCollection services)
        {
            services.AddMediatR(cfg =>
            {
                cfg.RegisterServicesFromAssembly(AssemblyReference.Assembly);
                cfg.AddOpenBehavior(typeof(LoggingBehavior<,>));
                cfg.AddOpenBehavior(typeof(TracingBehavior<,>));
                cfg.AddOpenBehavior(typeof(ExceptionMappingBehavior<,>));
                cfg.AddOpenBehavior(typeof(ValidationBehavior<,>));
                cfg.AddOpenBehavior(typeof(MembershipReadBehavior<,>));
                cfg.AddOpenBehavior(typeof(CacheBehavior<,>));
                cfg.AddOpenBehavior(typeof(ResilienceBehavior<,>));
                cfg.AddOpenBehavior(typeof(MembershipWriteBehavior<,>));
                cfg.AddBehavior<GateSettlementBehavior>();
                cfg.AddOpenBehavior(typeof(FinancialNotificationBehavior<,>));
                cfg.AddOpenBehavior(typeof(TransactionBehavior<,>));
            });
            return services;
        }

        private static IServiceCollection AddFluentValidation(this IServiceCollection services)
        {
            services.AddValidatorsFromAssembly(
                   AssemblyReference.Assembly,
                   includeInternalTypes: true);
            return services;
        }

        public static IServiceCollection AddApplicationBootstrap(this IServiceCollection services)
        {
            services.AddScoped<GateOccupancyService>();
            services.AddScoped<OperationalGateAccess>();
            services.AddScoped<FinanceAccess>();
            services.AddScoped<FinancialSources>();
            services.AddScoped<ParkingSettlementWriter>();
            services.AddScoped<GateSettlementWriter>();
            services.AddScoped<ExitPricingAccess>();
            services.AddScoped<ExitQuoteCalculator>();
            services.AddScoped<MembershipAccess>();
            services.AddScoped<MembershipWrite>();
            services.AddScoped<MembershipLifecycle>();
            services.AddScoped<ParkingBusinessClock>();
            services.AddScoped<OvernightPenaltyPolicy>();
            services.AddScoped<SanctionCatalogSelection>();
            services.AddScoped<ITicketExitEligibilityService, TicketExitEligibilityService>();
            services.AddScoped<ITicketArchiveService, TicketArchiveService>();
            services.AddSingleton<GateOperationNotifier>();
            services.AddScoped<GateOperationService>();
            services.AddScoped<AuthorizeGateOperationHandler>();
            services.AddScoped<SubscriberEligibilityService>();
            services.AddScoped<TicketIssuanceService>();
            services.AddScoped<EntryPreparationService>();
            services.AddScoped<IEntryLprMatchingService, EntryLprMatchingService>();
            services.AddScoped<ITicketQrResolver, TicketQrResolver>();
            services.AddScoped<EntryCompletionService>();
            services.AddScoped<EntryRequestReader>();
            services.AddScoped<IFinancialSettlementService, FinancialSettlementService>();
            services.AddScoped<SettlementAudit>();
            services.AddFluentValidation();
            services.AddMediatorInjection();
            return services;
        }
    }
}
