using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Http.Extensions;

namespace FMS.Controllers;

public sealed class ReviewErrorFilter(ILogger<ReviewErrorFilter> logger) : IExceptionFilter, IAlwaysRunResultFilter
{
    public void OnException(ExceptionContext context)
    {
        if (!EnquiryErrorFilter.IsDatabaseError(context.Exception)) return;
        logger.LogError(context.Exception, "Review database operation failed");
        context.Result = Error(context, "Reviews are temporarily unavailable. Please try again shortly.", 503);
        context.ExceptionHandled = true;
    }
    public void OnResultExecuting(ResultExecutingContext context)
    {
        if (context.Result is not AntiforgeryValidationFailedResult) return;
        context.ModelState.Clear();
        context.Result = Error(context, "This form has expired. Your action was not processed. Open a fresh form and try again.", 400);
    }
    public void OnResultExecuted(ResultExecutedContext context) { }
    private static ViewResult Error(ActionContext context, string message, int status)
    {
        var data = new ViewDataDictionary(context.HttpContext.RequestServices.GetRequiredService<IModelMetadataProvider>(), context.ModelState);
        data["ReviewError"] = message;
        var request = context.HttpContext.Request;
        if (status == 503 && HttpMethods.IsGet(request.Method))
            data["ReviewRetry"] = request.GetEncodedPathAndQuery();
        return new ViewResult { ViewName = "~/Views/Reviews/Error.cshtml", ViewData = data, StatusCode = status };
    }
}
