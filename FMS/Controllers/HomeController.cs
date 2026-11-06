using FMS.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace FMS.Controllers
{
    public class HomeController(DB db) : Controller
    {
        public async Task<IActionResult> Index()
        {
            var jobs = await db.JobRequests
                .AsNoTracking()
                .Where(job => job.Status == JobRequestStatus.Open)
                .Include(job => job.CustomerProfile)
                    .ThenInclude(profile => profile.User)
                .OrderByDescending(job => job.CreatedAtUtc)
                .Take(6)
                .ToListAsync();

            return View(jobs);
        }
    }
}
