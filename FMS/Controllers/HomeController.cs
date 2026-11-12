using FMS.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace FMS.Controllers
{
    public class HomeController(DB db) : Controller
    {
        public async Task<IActionResult> Index()
        {
            var services = await db.Services
                .AsNoTracking()
                .Where(service => service.ServiceStatus == ServiceStatus.Active)
                .Include(service => service.Category)
                .Include(service => service.FreelancerProfile)
                    .ThenInclude(profile => profile.User)
                .OrderByDescending(service => service.ServiceId)
                .Take(6)
                .ToListAsync();

            return View(services);
        }
    }
}
