namespace SmartQuote.Modules.EvaluationSimulation.Application.OutboundServices;

public sealed record SavedSimulationReference(string RequestId, string Mode);

public interface ISavedSimulationReferenceReader
{
    Task<SavedSimulationReference?> FindAsync(Guid runId, CancellationToken ct);
}
