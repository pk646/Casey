using Casey.Scrapers.Browser;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Casey.Controllers
{
    // A blocked or unreachable site is an upstream failure, so it surfaces as 502.
    public sealed class ScrapingExceptionFilter : IExceptionFilter
    {
        private readonly ILogger<ScrapingExceptionFilter> _logger;

        public ScrapingExceptionFilter(ILogger<ScrapingExceptionFilter> logger)
        {
            _logger = logger;
        }

        public void OnException(ExceptionContext context)
        {
            if (context.Exception is not ScrapingException scrapingException)
            {
                return;
            }

            _logger.LogError(scrapingException, "Scrape failed for {Path}.", context.HttpContext.Request.Path);

            context.Result = new ObjectResult(new ProblemDetails
            {
                Status = StatusCodes.Status502BadGateway,
                Title = "The target site could not be scraped.",
                Detail = scrapingException.Message,
                Instance = context.HttpContext.Request.Path
            })
            {
                StatusCode = StatusCodes.Status502BadGateway
            };

            context.ExceptionHandled = true;
        }
    }
}
