using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using SmartQuote.API.SupplyRequests.Domain.Model.ValueObjects;

namespace SmartQuote.API.SupplyRequests.Interfaces.REST;

internal sealed class DraftValidationFilterAttribute : ExceptionFilterAttribute
{
    public override void OnException(ExceptionContext context)
    {
        if (context.Exception is not DraftValidationException exception) return;
        context.Result = new ObjectResult(new ValidationProblemDetails(exception.Errors)
        {
            Status = 422, Title = exception.Message, Instance = context.HttpContext.Request.Path,
            Type = "https://smartquote.app/problems/invalid_request_draft",
            Extensions = { ["code"] = "invalid_request_draft", ["traceId"] = context.HttpContext.TraceIdentifier }
        }) { StatusCode = 422, ContentTypes = { "application/problem+json" } };
        context.ExceptionHandled = true;
    }
}
