using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SmartQuote.Modules.EvaluationSimulation.Application;
using SmartQuote.Modules.EvaluationSimulation.Application.OutboundServices;
using SmartQuote.Modules.EvaluationSimulation.Application.Ports;
using SmartQuote.Modules.EvaluationSimulation.Domain.Services;
using SmartQuote.Modules.EvaluationSimulation.Infrastructure.Persistence.EFC.Configuration;
using SmartQuote.Modules.EvaluationSimulation.Infrastructure.Persistence.EFC.Repositories;
using SmartQuote.Modules.EvaluationSimulation.Infrastructure.ReferenceReaders;
using SmartQuote.Modules.EvaluationSimulation.Infrastructure.ExchangeRates;
using SmartQuote.Modules.EvaluationSimulation.Infrastructure.Export;

namespace SmartQuote.Modules.EvaluationSimulation;

public static class EvaluationSimulationModule
{
    public static IServiceCollection AddEvaluationSimulationModule(
        this IServiceCollection services,
        IConfiguration configuration,
        string connectionString)
    {
        services.AddDbContext<EvaluationSimulationDbContext>(options =>
            options.UseNpgsql(connectionString, npgsql =>
                npgsql.MigrationsHistoryTable("__ef_migrations_history", "evaluation_simulation")));

        services.AddScoped<IEvaluationSimulationUnitOfWork, EvaluationSimulationUnitOfWork>();
        services.AddScoped<IEvaluationScenarioRepository, EvaluationScenarioRepository>();
        services.AddScoped<SimulationRunRepository>();
        services.AddScoped<ISimulationRunRepository>(provider => provider.GetRequiredService<SimulationRunRepository>());
        services.AddScoped<ISavedSimulationReferenceReader>(provider => provider.GetRequiredService<SimulationRunRepository>());
        services.AddScoped<IPurchaseRequestSnapshotReader, SupplyRequestSnapshotAdapter>();
        services.AddScoped<IVerifiedQuotationSnapshotReader, VerifiedQuotationSnapshotAdapter>();
        services.TryAddSingleton(TimeProvider.System);
        services.Configure<SunatExchangeRateOptions>(configuration.GetSection(SunatExchangeRateOptions.SectionName));
        services.AddHttpClient<IExchangeRateProvider, SunatExchangeRateProvider>((provider, client) =>
        {
            var options = configuration.GetSection(SunatExchangeRateOptions.SectionName).Get<SunatExchangeRateOptions>()
                          ?? new SunatExchangeRateOptions();
            client.Timeout = TimeSpan.FromSeconds(Math.Clamp(options.TimeoutSeconds, 5, 60));
        });
        services.AddScoped<EvaluationInputAssembler>();
        services.AddScoped<SimulationEngine>();
        services.AddScoped<SimulationValidityService>();
        services.AddScoped<ScenarioApplicationService>();
        services.AddScoped<SimulationApplicationService>();
        services.AddScoped<HistoricalSimulationReader>();
        services.AddScoped<HistoricalSimulationComparison>();
        services.AddScoped<ISimulationWorkbookExporter, OpenXmlSimulationWorkbookExporter>();
        services.AddScoped<EvaluationPreparationService>();
        services.AddScoped<SensitivityAnalysisService>();
        services.AddScoped<DistributedSimulationEngine>();
        services.AddScoped<DistributedSimulationService>();
        services.AddScoped<IDistributedDecisionReader>(sp => sp.GetRequiredService<DistributedSimulationService>());
        services.AddScoped<IAdvancedEvaluationStore, AdvancedEvaluationStore>();
        services.AddScoped<ISimulationDecisionReader>(provider =>
            provider.GetRequiredService<SimulationApplicationService>());

        return services;
    }
}
