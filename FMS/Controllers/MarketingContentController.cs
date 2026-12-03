using System.Security.Claims;
using FMS.Models;
using FMS.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace FMS.Controllers;

[Authorize(Roles = nameof(UserRole.Freelancer))]
public sealed class MarketingContentController(GeminiMarketingContentService generator) : Controller
{
    [HttpGet]
    public IActionResult Index() => View(new MarketingContentForm());

    [HttpPost]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting("ai-content")]
    public async Task<IActionResult> Generate(MarketingContentForm form, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
            return View("Index", form);

        try
        {
            form.GeneratedContent = await generator.GenerateAsync(form.Topic, form.Description,
                form.Platform, form.Tone, form.Goal, form.CallToAction, cancellationToken);
        }
        catch (InvalidOperationException ex)
        {
            ModelState.AddModelError(string.Empty, ex.Message);
        }
        catch (HttpRequestException)
        {
            ModelState.AddModelError(string.Empty, "The AI service is temporarily unavailable. Please try again later.");
        }
        catch (ArgumentException ex)
        {
            ModelState.AddModelError(string.Empty, ex.Message);
        }
        return View("Index", form);
    }
}
