using System;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using GMK360.Data.Contexts;

namespace GMK360.Web.Controllers
{
    public class PwaController : Controller
    {
        private readonly ApplicationDbContext _context;

        public PwaController(ApplicationDbContext context)
        {
            _context = context;
        }

        [AllowAnonymous]
        [HttpGet("/Pwa/Manifest")]
        [HttpGet("/manifest.webmanifest")]
        public async Task<IActionResult> Manifest(string? sub = null)
        {
            var hostSub = HttpContext.Items["Subdomain"] as string;
            var cleanSub = !string.IsNullOrWhiteSpace(hostSub)
                ? hostSub.Trim().ToLowerInvariant()
                : (!string.IsNullOrWhiteSpace(sub) ? GMK360.Web.Helpers.PropertyPortfolioHelper.NormalizeSubdomainSlug(sub, "") : "");

            string tenantType = HttpContext.Items["TenantType"] as string ?? "";
            string tenantName = HttpContext.Items["TenantName"] as string ?? "";
            string themeColor = HttpContext.Items["TenantThemeColor"] as string ?? "#1e3a8a";

            if (!string.IsNullOrEmpty(cleanSub) && string.IsNullOrEmpty(tenantName))
            {
                var match = await GMK360.Web.Helpers.PropertyPortfolioHelper.ResolveSubdomainTenantAsync(_context, cleanSub, Request.Host.Host);
                if (match != null)
                {
                    tenantType = match.TenantType;
                    tenantName = match.TenantName;
                    themeColor = match.ThemeColor;
                }
            }

            string id = "/?app=gmk360";
            string name = "GMK360 | Yönetim & Gayrimenkul ERP";
            string shortName = "GMK360";
            string description = "Apartman & Site Yönetimi, İnşaat Şantiye ve Gayrimenkul Portalı";
            string startUrl = "/pwa-launch.html";

            if (!string.IsNullOrEmpty(cleanSub) && !string.IsNullOrWhiteSpace(tenantName))
            {
                string cleanShort = tenantName.Trim();
                if (cleanShort.Length > 18) cleanShort = cleanShort.Substring(0, 18).Trim();
                string appShort = cleanShort.Length <= 14 ? $"GMK360 {cleanShort}" : cleanShort;

                if (tenantType == "Site" || tenantType == "ManagementCompany")
                {
                    id = $"/?tenant=site-{cleanSub}";
                    name = $"GMK360 • {tenantName}";
                    shortName = appShort;
                    description = $"{tenantName} aidat, arıza, duyuru ve yönetim kurulu uygulaması";
                    startUrl = "/TenantPortal/Site";
                    themeColor = "#198754";
                }
                else if (tenantType == "Construction")
                {
                    id = $"/?tenant=firm-{cleanSub}";
                    name = $"GMK360 • {tenantName}";
                    shortName = appShort;
                    description = $"{tenantName} kurumsal şantiye, proje ve müşteri takip portalı";
                    startUrl = "/TenantPortal/Construction";
                }
                else
                {
                    id = $"/?tenant=agency-{cleanSub}";
                    name = $"GMK360 • {tenantName}";
                    shortName = appShort;
                    description = $"{tenantName} dijital gayrimenkul ve danışmanlık portalı";
                    startUrl = "/AgencyStore/Index";
                }
            }

            var manifest = new
            {
                id,
                name,
                short_name = shortName,
                description,
                start_url = startUrl,
                scope = "/",
                display = "standalone",
                orientation = "any",
                background_color = "#0f172a",
                theme_color = themeColor,
                lang = "tr",
                icons = new object[]
                {
                    new { src = "/icons/icon-192.png", sizes = "192x192", type = "image/png", purpose = "any" },
                    new { src = "/icons/icon-192.png", sizes = "192x192", type = "image/png", purpose = "maskable" },
                    new { src = "/icons/icon-512.png", sizes = "512x512", type = "image/png", purpose = "any" },
                    new { src = "/icons/icon-512.png", sizes = "512x512", type = "image/png", purpose = "maskable" }
                }
            };

            Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
            return Content(JsonSerializer.Serialize(manifest), "application/manifest+json; charset=utf-8");
        }

        // GET: /Pwa/TimesheetApprove?token=XYZ
        [HttpGet]
        public async Task<IActionResult> TimesheetApprove(string token)
        {
            if (string.IsNullOrEmpty(token)) return NotFound("Geçersiz veya eksik bağlantı.");

            var timesheet = await _context.ConstructionTimesheets
                .Include(t => t.Worker)
                .Include(t => t.ConstructionProject)
                .FirstOrDefaultAsync(t => t.PwaAccessToken == token);

            if (timesheet == null)
                return NotFound("Kayıt bulunamadı veya bağlantı süresi dolmuş.");

            return View(timesheet);
        }

        // POST: /Pwa/ConfirmTimesheet
        [HttpPost]
        public async Task<IActionResult> ConfirmTimesheet(string token, bool isApproved, string note)
        {
            var timesheet = await _context.ConstructionTimesheets
                .FirstOrDefaultAsync(t => t.PwaAccessToken == token && t.ApprovalStatus == 0);

            if (timesheet == null)
                return Json(new { success = false, message = "Kayıt bulunamadı veya zaten işleme alınmış." });

            if (isApproved)
            {
                timesheet.ApprovalStatus = 1; // Onaylandı
                timesheet.ApprovedAt = DateTime.UtcNow;
            }
            else
            {
                timesheet.ApprovalStatus = 2; // Reddedildi
                timesheet.RejectionReason = note;
            }

            // Güvenlik: Tek kullanımlık token'ı temizle (veya sakla ama ApprovalStatus ile koru)
            // timesheet.PwaAccessToken = null; 

            _context.Update(timesheet);
            await _context.SaveChangesAsync();

            return Json(new { success = true, message = isApproved ? "Puantaj başarıyla onaylandı." : "Puantaj reddedildi." });
        }
    }
}

