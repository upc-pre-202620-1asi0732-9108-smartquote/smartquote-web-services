using SmartQuote.Modules.EvaluationSimulation.Application.Views;

namespace SmartQuote.Modules.EvaluationSimulation.Application.Ports;

public interface ISimulationWorkbookExporter
{
    byte[] Export(HistoricalSimulationView simulation, CancellationToken cancellationToken);
}
