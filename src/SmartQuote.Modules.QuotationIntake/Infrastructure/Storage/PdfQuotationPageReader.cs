using Microsoft.Extensions.Configuration;
using SmartQuote.API.Shared.Domain;
using SmartQuote.Modules.QuotationIntake.Application.Ports;
using UglyToad.PdfPig;

namespace SmartQuote.Modules.QuotationIntake.Infrastructure.Storage;

internal sealed class PdfQuotationPageReader(IConfiguration configuration) : IQuotationPageReader
{
    public IReadOnlyList<string> ReadPages(byte[] content, CancellationToken cancellationToken)
    {
        try
        {
            using var document = PdfDocument.Open(content);
            var maxPages = configuration.GetValue("DocumentStorage:MaxPdfPages", 30);
            if (document.NumberOfPages > maxPages)
                throw new UnprocessableDocumentException($"The PDF exceeds the supported limit of {maxPages} pages.");
            var pages = new List<string>(document.NumberOfPages);
            foreach (var page in document.GetPages())
            {
                cancellationToken.ThrowIfCancellationRequested();
                pages.Add(string.Join(" ", page.GetWords().Select(word => word.Text)));
            }
            if (pages.All(string.IsNullOrWhiteSpace))
                throw new UnprocessableDocumentException("The PDF has no legible text to verify.");
            return pages;
        }
        catch (Exception exception) when (exception is not (UnprocessableDocumentException or OperationCanceledException))
        {
            throw new UnprocessableDocumentException("The PDF is corrupt or cannot be read.", exception);
        }
    }
}
