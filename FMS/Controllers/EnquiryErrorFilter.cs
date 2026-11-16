using System.Data.Common;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.EntityFrameworkCore;

namespace FMS.Controllers;

// Keep database failures and expired anti-forgery forms inside the enquiry workspace.
public sealed class EnquiryErrorFilter(ILogger<EnquiryErrorFilter> logger) : IExceptionFilter, IAlwaysRunResultFilter
{
    public void OnException(ExceptionContext context)
    {
        if (!IsDatabaseError(context.Exception)) return;
        logger.LogError(context.Exception, "Customer enquiry database operation failed");
        var metadata = context.HttpContext.RequestServices.GetRequiredService<IModelMetadataProvider>();
        context.Result = ErrorView(new ViewDataDictionary(metadata, context.ModelState), "Enquiries are temporarily unavailable",
            "We could not connect to the enquiry service. Please try again in a moment.", StatusCodes.Status503ServiceUnavailable);
        context.ExceptionHandled = true;
    }

    public void OnResultExecuting(ResultExecutingContext context)
    {
        if (context.Result is AntiforgeryValidationFailedResult)
        {
            context.ModelState.Clear();
            var metadata = context.HttpContext.RequestServices.GetRequiredService<IModelMetadataProvider>();
            context.Result = ErrorView(new ViewDataDictionary(metadata, context.ModelState), "This form has expired",
                "Your request was not processed. Return to your enquiries, open a fresh form, and try again.", StatusCodes.Status400BadRequest);
        }
    }

    public void OnResultExecuted(ResultExecutedContext context) { }

    // SQL Server's execution strategy can wrap transient database failures.
    internal static bool IsDatabaseError(Exception exception) => exception is DbUpdateException or DbException or TimeoutException
        || (exception is InvalidOperationException { InnerException: not null } && IsDatabaseError(exception.InnerException));

    private static ViewResult ErrorView(ViewDataDictionary viewData, string title, string message, int statusCode)
    {
        viewData["EnquiryErrorTitle"] = title;
        viewData["EnquiryError"] = message;
        return new ViewResult { ViewName = "Error", ViewData = viewData, StatusCode = statusCode };
    }
}
