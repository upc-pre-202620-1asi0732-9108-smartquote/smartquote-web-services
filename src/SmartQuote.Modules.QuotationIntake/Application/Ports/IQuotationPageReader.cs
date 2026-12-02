namespace SmartQuote.Modules.QuotationIntake.Application.Ports;

public interface IQuotationPageReader
{
    IReadOnlyList<string> ReadPages(byte[] content, CancellationToken cancellationToken);
}
