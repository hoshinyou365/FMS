using FMS.Models;
using Microsoft.AspNetCore.Mvc;
using FMS.Services;
using Microsoft.EntityFrameworkCore;

namespace FMS.Controllers
{
    public class HomeController(DB db) : Controller
    {
        [HttpGet]
        public IActionResult About() => View();

        [HttpGet]
        public IActionResult FAQ() => View();

        [TypeFilter(typeof(ReviewErrorFilter))]
        public async Task<IActionResult> Index()
        {
            var ratings = await ReviewQueries.Public(db.Reviews).GroupBy(review => 1)
                .Select(group => new { Count = group.Count(), Average = group.Average(review => (double)review.Rating) }).SingleOrDefaultAsync();
            ViewData["PublicReviewAverage"] = ratings?.Average;
            ViewData["PublicReviewCount"] = ratings?.Count ?? 0;
            var services = await db.Services
                .AsNoTracking()
                .Where(service => service.ServiceStatus == ServiceStatus.Active)
                .Include(service => service.Category)
                .Include(service => service.Images)
                .Include(service => service.FreelancerProfile)
                    .ThenInclude(profile => profile.User)
                .OrderByDescending(service => service.ServiceId)
                .Take(6)
                .ToListAsync();

            return View(services);
        }
    }
}
