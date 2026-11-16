using FMS.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace FMS.Controllers;

[TypeFilter(typeof(ReviewErrorFilter))]
public sealed class FreelancersController(DB db) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Details(int id, [FromQuery] ReviewFilter filter)
    {
        var profile = await db.FreelancerProfiles.AsNoTracking().Include(item => item.User)
            .SingleOrDefaultAsync(item => item.FreelancerId == id && item.User.Role == UserRole.Freelancer && item.User.AccountStatus == AccountStatus.Active);
        if (profile is null)
        {
            Response.StatusCode = 404; ViewData["ReviewError"] = "This freelancer profile is unavailable.";
            return View("~/Views/Reviews/Error.cshtml");
        }
        return View(new FreelancerDetailsPage
        {
            Profile = profile,
            Services = await db.Services.AsNoTracking().Where(service => service.FreelancerId == id && service.ServiceStatus == ServiceStatus.Active)
                .OrderByDescending(service => service.ServiceId).ToListAsync(),
            Reviews = await ReviewQueries.PageAsync(ReviewQueries.Public(db.Reviews).Where(review => review.OrderItem.Service.FreelancerId == id), filter, $"/Freelancers/Details/{id}")
        });
    }
}
