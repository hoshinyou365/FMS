using FMS.Models;
using Microsoft.AspNetCore.Mvc;
using FMS.Services;
using Microsoft.EntityFrameworkCore;

namespace FMS.Controllers
{
    public class HomeController(DB db) : Controller
    {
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
                .Include(service => service.FreelancerProfile)
                    .ThenInclude(profile => profile.User)
                .OrderByDescending(service => service.ServiceId)
                .Take(6)
                .ToListAsync();

            // Only show public, open opportunities. Customer contact details and private
            // application/project information are intentionally not loaded on the homepage.
            var openJobs = await db.JobRequests
                .AsNoTracking()
                .Where(job => job.Status == JobRequestStatus.Open && job.HiredFreelancerId == null)
                .Include(job => job.Category)
                .OrderByDescending(job => job.CreatedAtUtc)
                .Take(6)
                .ToListAsync();

            return View(new HomePageViewModel
            {
                Services = services,
                OpenJobs = openJobs
            });
        }
    }
}
