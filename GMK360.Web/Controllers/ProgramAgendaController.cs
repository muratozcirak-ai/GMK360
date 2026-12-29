using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using GMK360.Core.Entities;
using GMK360.Core.Entities.Construction;
using GMK360.Core.Entities.Identity;
using GMK360.Core.Entities.ProgramAgenda;
using GMK360.Data.Contexts;
using GMK360.Web.Helpers;
using GMK360.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace GMK360.Web.Controllers
{
    public class AgendaRosterOption
    {
        public string Value { get; set; } = "";
        public string Group { get; set; } = "";
        public string TargetType { get; set; } = "Personel";
        public int? TargetId { get; set; }
        public string DisplayName { get; set; } = "";
        public string SubLabel { get; set; } = "";
        public string? UserId { get; set; }
    }

    public class PhaseHandoffCandidate
    {
        public int SourceEventId { get; set; }
        public string SourceEventTitle { get; set; } = "";
        public int NextTemplateId { get; set; }
        public string NextTemplateName { get; set; } = "";
        public DateTime SuggestedDate { get; set; }
    }

    [Authorize]
    public class ProgramAgendaController : Controller
    {
        private readonly ApplicationDbContext _context;
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly ProgramAgendaService _agendaService;
        private readonly IWebHostEnvironment _env;

        public ProgramAgendaController(
            ApplicationDbContext context,
            UserManager<ApplicationUser> userManager,
            ProgramAgendaService agendaService,
            IWebHostEnvironment env)
        {
            _context = context;
            _userManager = userManager;
            _agendaService = agendaService;
            _env = env;
        }

        private async Task<string?> SaveAgendaPhotoAsync(IFormFile? file)
        {
            if (file == null || file.Length <= 0 || file.Length > 15 * 1024 * 1024)
                return null;

            string ext = Path.GetExtension(file.FileName)?.ToLowerInvariant() ?? "";
            string[] allowed = new[] { ".jpg", ".jpeg", ".png", ".webp", ".gif" };
            if (!allowed.Contains(ext)) return null;

            string webRoot = string.IsNullOrWhiteSpace(_env.WebRootPath)
                ? Path.Combine(Directory.GetCurrentDirectory(), "wwwroot")
                : _env.WebRootPath;

            string subDir = Path.Combine("uploads", "agenda", DateTime.UtcNow.ToString("yyyyMM"));
            string fullDir = Path.Combine(webRoot, subDir);
            Directory.CreateDirectory(fullDir);

            string fileName = $"{Guid.NewGuid():N}{ext}";
            string fullPath = Path.Combine(fullDir, fileName);
            await using (var stream = new FileStream(fullPath, FileMode.Create))
            {
                await file.CopyToAsync(stream);
            }
            return $"/{subDir.Replace('\\', '/')}/{fileName}";
        }

        private async Task<int> ResolveAgencyIdAsync()
        {
            if (HttpContext?.Items["TenantAgencyId"] is int tenantAgencyId && tenantAgencyId > 0)
                return tenantAgencyId;

            var userId = _userManager.GetUserId(User);
            if (!string.IsNullOrEmpty(userId))
            {
                var consultant = await _context.AgencyConsultants
                    .AsNoTracking()
                    .FirstOrDefaultAsync(c => c.UserId == userId && c.IsActive && !c.IsDeleted);
                if (consultant != null && consultant.AgencyId > 0)
                    return consultant.AgencyId;
            }
            var firstAgency = await _context.Agencies.AsNoTracking().Where(a => !a.IsDeleted).OrderBy(a => a.Id).FirstOrDefaultAsync();
            return firstAgency?.Id ?? 1;
        }

        private sealed class AgendaRoleContext
        {
            public string Mode { get; set; } = "chef"; // "chef", "viewer", "worker"
            public bool IsRealBoss { get; set; }
            public bool CanManageDiary => Mode == "chef";
            public bool CanUpdateProgress => Mode == "chef" || Mode == "worker";
            public string UserDisplayName { get; set; } = "";
            public string? UserId { get; set; }
            public int? WorkerId { get; set; }
            public string? WorkerName { get; set; }
            public string? WorkerSubcontractorName { get; set; }
        }

        private async Task<AgendaRoleContext> ResolveAgendaRoleAsync(int agencyId, string? asRole = null)
        {
            var user = await _userManager.GetUserAsync(User);
            string userId = user?.Id ?? "";
            string displayName = !string.IsNullOrWhiteSpace(user?.FullName) ? user!.FullName : (user?.UserName ?? "Kullanıcı");

            var consultant = !string.IsNullOrEmpty(userId)
                ? await _context.AgencyConsultants.AsNoTracking().FirstOrDefaultAsync(c => c.UserId == userId && c.IsActive && !c.IsDeleted)
                : null;

            var linkedWorker = !string.IsNullOrEmpty(userId)
                ? await _context.AgencyWorkers.AsNoTracking().FirstOrDefaultAsync(w => w.AgencyId == agencyId && w.UserId == userId && !w.IsDeleted && w.IsActive)
                : null;

            bool isRealBoss = consultant == null
                ? (linkedWorker == null && (User.IsInRole("Admin") || User.IsInRole("SuperAdmin") || User.IsInRole("InsaatFirmasi") || User.IsInRole("Corporate")))
                : (consultant.Role == AgencyRole.Owner || consultant.Role == AgencyRole.Manager || User.IsInRole("Admin") || User.IsInRole("SuperAdmin"));

            string mode = "viewer";

            if (isRealBoss)
            {
                string? preview = Request.Cookies["gmk360_role_preview"];
                if (!string.IsNullOrWhiteSpace(asRole))
                {
                    string r = asRole.Trim().ToLowerInvariant();
                    mode = (r == "viewer" || r == "worker" || r == "chef") ? r : "chef";
                }
                else if (string.Equals(preview, "engineer", StringComparison.OrdinalIgnoreCase))
                {
                    mode = "viewer";
                }
                else if (string.Equals(preview, "formen", StringComparison.OrdinalIgnoreCase))
                {
                    mode = "worker";
                }
                else
                {
                    mode = "chef";
                }
            }
            else if (linkedWorker != null)
            {
                mode = "worker";
            }
            else if (consultant != null && consultant.Role == AgencyRole.SiteManager)
            {
                mode = "chef";
            }
            else
            {
                mode = "viewer";
            }

            return new AgendaRoleContext
            {
                Mode = mode,
                IsRealBoss = isRealBoss,
                UserDisplayName = displayName,
                UserId = userId,
                WorkerId = linkedWorker?.Id,
                WorkerName = linkedWorker?.FullName,
                WorkerSubcontractorName = linkedWorker?.SubcontractorName
            };
        }

        private async Task<List<AgendaRosterOption>> BuildSiteRosterOptionsAsync(int agencyId, int? referenceId)
        {
            var options = new List<AgendaRosterOption>();

            var roleMaps = await _context.ProgramAgendaRoleAssignments
                .AsNoTracking()
                .Where(r => r.AgencyId == agencyId && !r.IsDeleted && (r.ReferenceId == referenceId || r.ReferenceId == null))
                .OrderByDescending(r => r.ReferenceId.HasValue ? 1 : 0)
                .ThenBy(r => r.RoleName)
                .ToListAsync();

            foreach (var rm in roleMaps)
            {
                options.Add(new AgendaRosterOption
                {
                    Value = $"{rm.AssigneeType}:{rm.AssigneeId ?? 0}|{rm.AssigneeName}",
                    Group = "Şantiye Makamları (Tanımlı)",
                    TargetType = rm.AssigneeType,
                    TargetId = rm.AssigneeId,
                    DisplayName = $"{rm.RoleName} → {rm.AssigneeName}",
                    SubLabel = rm.RoleName,
                    UserId = rm.AssigneeUserId
                });
            }

            var consultants = await _context.AgencyConsultants
                .AsNoTracking()
                .Include(c => c.User)
                .Where(c => c.AgencyId == agencyId && c.IsActive && !c.IsDeleted)
                .ToListAsync();

            foreach (var c in consultants)
            {
                string name = !string.IsNullOrWhiteSpace(c.User?.FullName) ? c.User!.FullName : (c.User?.Email ?? c.Role.ToString());
                options.Add(new AgendaRosterOption
                {
                    Value = $"Personel:{c.Id}|{name}",
                    Group = "Firma Personeli & Yönetim",
                    TargetType = "Personel",
                    TargetId = c.Id,
                    DisplayName = name,
                    SubLabel = c.Role.ToString(),
                    UserId = c.UserId
                });
            }

            var workers = await _context.AgencyWorkers
                .AsNoTracking()
                .Where(w => w.AgencyId == agencyId && w.IsActive && !w.IsDeleted)
                .OrderBy(w => w.FirstName)
                .ToListAsync();

            foreach (var w in workers)
            {
                string sub = string.IsNullOrWhiteSpace(w.SubcontractorName) ? w.Profession : $"{w.Profession} • {w.SubcontractorName}";
                options.Add(new AgendaRosterOption
                {
                    Value = $"Isci:{w.Id}|{w.FullName}",
                    Group = "Saha Ustaları & İşçiler",
                    TargetType = "Isci",
                    TargetId = w.Id,
                    DisplayName = w.FullName,
                    SubLabel = sub,
                    UserId = w.UserId
                });
            }

            var phonebookSubs = await _context.AgencyPhonebooks
                .AsNoTracking()
                .Where(p => p.AgencyId == agencyId && !p.IsDeleted && (p.ContactType == 1 || p.ContactType == 2))
                .OrderBy(p => p.Name)
                .ToListAsync();

            foreach (var p in phonebookSubs)
            {
                options.Add(new AgendaRosterOption
                {
                    Value = $"Taseron:{p.Id}|{p.Name}",
                    Group = "Rehber (Taşeron & Usta)",
                    TargetType = "Taseron",
                    TargetId = p.Id,
                    DisplayName = p.Name,
                    SubLabel = p.ContactType == 2 ? "Taşeron Firma" : "Rehber Ustası"
                });
            }

            return options;
        }

        private static (string? TargetType, int? TargetId, string? DisplayName) ParseAssigneeSelection(string? selection, string? fallbackText)
        {
            if (!string.IsNullOrWhiteSpace(selection) && selection.Contains('|'))
            {
                var parts = selection.Split('|', 2);
                string left = parts[0].Trim();
                string name = parts[1].Trim();
                string tType = "Personel";
                int? tId = null;
                if (left.Contains(':'))
                {
                    var lParts = left.Split(':', 2);
                    tType = lParts[0].Trim();
                    if (int.TryParse(lParts[1], out int parsedId) && parsedId > 0)
                        tId = parsedId;
                }
                return (tType, tId, string.IsNullOrWhiteSpace(name) ? fallbackText?.Trim() : name);
            }
            string? text = !string.IsNullOrWhiteSpace(fallbackText) ? fallbackText.Trim() : selection?.Trim();
            return (null, null, string.IsNullOrWhiteSpace(text) ? null : text);
        }

        private static bool MatchesWorkerTask(ProgramAgendaTask tk, string? filterName, int? workerId, string? subName)
        {
            if (workerId.HasValue && tk.AssignedTargetType == "Isci" && tk.AssignedTargetId == workerId.Value)
                return true;

            string personField = tk.AssignedPersonOrTeam ?? "";
            string roleField = tk.AssignedRoleName ?? "";

            if (!string.IsNullOrWhiteSpace(filterName))
            {
                if (personField.Contains(filterName, StringComparison.OrdinalIgnoreCase)
                    || roleField.Contains(filterName, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            if (!string.IsNullOrWhiteSpace(subName) && personField.Contains(subName, StringComparison.OrdinalIgnoreCase))
                return true;

            return false;
        }

        private static DateTime? ComputeTaskReminderTriggerTime(ProgramAgendaTask tk)
        {
            if (!tk.ReminderMinutesBefore.HasValue) return null;
            DateTime anchor = tk.DueDate.Date;
            if (!string.IsNullOrWhiteSpace(tk.ScheduledTime) && TimeSpan.TryParse(tk.ScheduledTime.Trim(), out var ts))
                anchor = anchor.Add(ts);
            else
                anchor = anchor.AddHours(8);
            return anchor.AddMinutes(-tk.ReminderMinutesBefore.Value);
        }

        public async Task<IActionResult> Index(
            string? module = "all",
            string? tab = "agenda",
            int? templateId = null,
            int? referenceId = null,
            DateTime? selectedDate = null,
            string? viewMode = "daily",
            string? asRole = null,
            string? workerPerson = null)
        {
            int agencyId = await ResolveAgencyIdAsync();
            var roleCtx = await ResolveAgendaRoleAsync(agencyId, asRole);

            // KESİN YETKİ SINIRI: Asıl Şantiye Defterini sadece Firma Sahibi / Yönetici ve Şantiye Şefi görür.
            // Diğer tüm çalışanlar, taşeronlar, İSG ve yapı denetim doğrudan kendi kişisel PWA ajandasına yönlendirilir.
            if (!roleCtx.IsRealBoss && !roleCtx.CanManageDiary)
            {
                return RedirectToAction(nameof(Worker), new { referenceId });
            }

            DateTime viewDay = (selectedDate ?? DateTime.Today).Date;
            string mode = (viewMode ?? "daily").ToLowerInvariant();
            if (mode != "weekly" && mode != "monthly") mode = "daily";

            bool isSantiyeScope = string.Equals(module, "Santiye", StringComparison.OrdinalIgnoreCase)
                || (referenceId.HasValue && referenceId.Value > 0);

            var templatesQuery = _context.ProgramAgendaTemplates
                .Include(t => t.Steps.Where(s => !s.IsDeleted))
                    .ThenInclude(s => s.Rules.Where(r => !r.IsDeleted))
                .Where(t => t.AgencyId == agencyId && !t.IsDeleted);

            if (isSantiyeScope)
            {
                templatesQuery = templatesQuery.Where(t => t.ModuleCategory == "Santiye");
            }

            var templates = await templatesQuery
                .ToListAsync();

            // Henüz 11 şantiye akış istasyonu yüklenmemişse (ilk açılışta veya eski tek boş şablon varken) otomatik yükle
            if (templates.Count <= 2 && !templates.Any(t => t.Name.Contains("Çevre Kapanması") || t.Name.Contains("Beton Dökümü") || t.Name.Contains("Yıkım Hazırlık")))
            {
                await _agendaService.SeedSampleTemplatesForAgencyAsync(agencyId, isSantiyeScope ? "Santiye" : null);
                templates = await templatesQuery.ToListAsync();
            }

            templates = templates
                .OrderBy(t => string.IsNullOrWhiteSpace(t.PhaseTag) ? "99." : t.PhaseTag)
                .ThenBy(t => t.Name)
                .ToList();

            foreach (var tpl in templates)
            {
                tpl.Steps = tpl.Steps.OrderBy(s => s.OffsetDays).ThenBy(s => s.StepOrder).ToList();
            }

            var eventsQuery = _context.ProgramAgendaEvents
                .Include(e => e.Template)
                .Include(e => e.Tasks.Where(tk => !tk.IsDeleted))
                .Where(e => e.AgencyId == agencyId && !e.IsDeleted);

            if (!string.IsNullOrWhiteSpace(module) && module != "all")
            {
                eventsQuery = eventsQuery.Where(e => e.TargetModule == module);
            }
            if (referenceId.HasValue && referenceId.Value > 0)
            {
                eventsQuery = eventsQuery.Where(e => e.ReferenceId == referenceId.Value);
            }

            var events = await eventsQuery
                .OrderBy(e => e.Status == "Tamamlandi" ? 1 : 0)
                .ThenBy(e => e.AnchorDate)
                .ToListAsync();

            var allTasks = events.SelectMany(e => e.Tasks).ToList();

            // Tarihsiz (henüz başlangıç günü belirlenmemiş) şef görevleri — gün değişse de üstte sabit kalır
            var unscheduledTasks = allTasks
                .Where(tk => tk.IsUnscheduled && tk.Status == "Bekliyor")
                .OrderByDescending(tk => tk.CreatedAt)
                .ToList();

            // Çalışan / Taşeron rolünde sadece kendisine atanan tarihli işler görünsün
            string effectiveWorkerFilter = !string.IsNullOrWhiteSpace(workerPerson)
                ? workerPerson.Trim()
                : (roleCtx.WorkerName ?? (roleCtx.IsRealBoss ? "" : roleCtx.UserDisplayName));

            if (roleCtx.Mode == "worker")
            {
                if (!string.IsNullOrWhiteSpace(effectiveWorkerFilter) || roleCtx.WorkerId.HasValue)
                {
                    allTasks = allTasks
                        .Where(tk => !tk.IsUnscheduled && MatchesWorkerTask(tk, effectiveWorkerFilter, roleCtx.WorkerId, roleCtx.WorkerSubcontractorName))
                        .ToList();
                }
            }

            var datedTasks = allTasks.Where(tk => !tk.IsUnscheduled).ToList();

            var dayTasks = datedTasks
                .Where(tk =>
                    tk.DueDate.Date == viewDay ||
                    (viewDay == DateTime.Today && tk.DueDate.Date < viewDay && (tk.Status == "Bekliyor" || tk.Status == "Ertelendi")))
                .OrderByDescending(tk => tk.DispatchStatus == "Gelemeyecek" || tk.DispatchStatus == "Uzadi")
                .ThenBy(tk => tk.DueDate.Date < viewDay ? 0 : 1)
                .ThenBy(tk => string.IsNullOrWhiteSpace(tk.ScheduledTime) ? "00:00" : tk.ScheduledTime)
                .ThenBy(tk => tk.SortOrder)
                .ThenBy(tk => tk.Id)
                .ToList();

            // Haftalık ve aylık görünümler için aralıktaki görevler
            int dayOfWeekMon = ((int)viewDay.DayOfWeek + 6) % 7; // Pzt=0..Paz=6
            DateTime weekStart = viewDay.AddDays(-dayOfWeekMon);
            DateTime weekEnd = weekStart.AddDays(6);

            DateTime monthFirst = new DateTime(viewDay.Year, viewDay.Month, 1);
            DateTime monthGridStart = monthFirst.AddDays(-(((int)monthFirst.DayOfWeek + 6) % 7));
            DateTime monthGridEnd = monthGridStart.AddDays(41);

            DateTime gridStart = mode == "monthly" ? monthGridStart : weekStart;
            DateTime gridEnd = mode == "monthly" ? monthGridEnd : weekEnd;

            var periodTasks = datedTasks
                .Where(tk => tk.DueDate.Date >= gridStart && tk.DueDate.Date <= gridEnd)
                .OrderBy(tk => tk.DueDate.Date)
                .ThenBy(tk => string.IsNullOrWhiteSpace(tk.ScheduledTime) ? "00:00" : tk.ScheduledTime)
                .ThenBy(tk => tk.SortOrder)
                .ThenBy(tk => tk.Id)
                .ToList();

            // Sağ paneldeki Mini Aylık Takvim için her görünümde tüm ayın görevleri
            var monthTasks = datedTasks
                .Where(tk => tk.DueDate.Date >= monthGridStart && tk.DueDate.Date <= monthGridEnd)
                .OrderBy(tk => tk.DueDate.Date)
                .ThenBy(tk => tk.ScheduledTime ?? "00:00")
                .ThenBy(tk => tk.SortOrder)
                .ToList();

            // Sağ panel altındaki Yaklaşan İşler & Hatırlatıcılar (bugün + sonraki 14 gün)
            DateTime upcomingLimit = DateTime.Today.AddDays(14);
            var upcomingTasks = datedTasks
                .Where(tk => tk.Status != "Tamamlandi" && tk.Status != "Olumlu" && tk.Status != "MazeretleGecildi"
                          && tk.DueDate.Date >= DateTime.Today && tk.DueDate.Date <= upcomingLimit)
                .OrderBy(tk => tk.DueDate.Date)
                .ThenBy(tk => string.IsNullOrWhiteSpace(tk.ScheduledTime) ? "00:00" : tk.ScheduledTime)
                .ThenBy(tk => tk.SortOrder)
                .Take(14)
                .ToList();

            // Otomatik Akıllı 2 Aşamalı Uyarı:
            // 1) Yarın günü gelen her iş için 1 gün önceden otomatik ön uyarı ("Yarın randevu / iş var")
            // 2) Bugün günü gelip Saat 15:00'e kadar (veya saatli işlerde 1 saat kala) hâlâ Bitti denmemiş işler
            DateTime todayDate = DateTime.Today;
            DateTime tomorrowDate = todayDate.AddDays(1);
            DateTime nowLocal = DateTime.Now;

            var tomorrowAlerts = datedTasks
                .Where(tk => (tk.Status == "Bekliyor" || tk.Status == "Ertelendi") && tk.DueDate.Date == tomorrowDate)
                .OrderBy(tk => string.IsNullOrWhiteSpace(tk.ScheduledTime) ? "00:00" : tk.ScheduledTime)
                .ThenBy(tk => tk.SortOrder)
                .ToList();

            var sameDayEscalations = datedTasks
                .Where(tk => (tk.Status == "Bekliyor" || tk.Status == "Ertelendi") && tk.DueDate.Date == todayDate && (
                    nowLocal.Hour >= 15 ||
                    (!string.IsNullOrWhiteSpace(tk.ScheduledTime) && TimeSpan.TryParse(tk.ScheduledTime.Trim(), out var st) && nowLocal >= todayDate.Add(st).AddHours(-1))
                ))
                .OrderBy(tk => string.IsNullOrWhiteSpace(tk.ScheduledTime) ? "00:00" : tk.ScheduledTime)
                .ThenBy(tk => tk.SortOrder)
                .ToList();

            var activeReminders = tomorrowAlerts;

            var futureRuleQueue = datedTasks
                .Where(tk => tk.DueDate.Date > viewDay && (tk.Status == "Bekliyor" || tk.Status == "Ertelendi"))
                .OrderBy(tk => tk.DueDate)
                .ThenBy(tk => tk.OffsetDays)
                .ToList();

            var projects = await _context.ConstructionProjects
                .AsNoTracking()
                .Where(p => p.AgencyId == agencyId && !p.IsDeleted)
                .OrderByDescending(p => p.Id)
                .ToListAsync();

            var selectedProject = referenceId.HasValue
                ? projects.FirstOrDefault(p => p.Id == referenceId.Value)
                : null;

            if (selectedProject != null)
            {
                ViewData["ProjectId"] = selectedProject.Id;
                ViewData["ProjectName"] = selectedProject.Name;
            }

            var rosterOptions = await BuildSiteRosterOptionsAsync(agencyId, referenceId);
            var roleAssignments = await _context.ProgramAgendaRoleAssignments
                .AsNoTracking()
                .Where(r => r.AgencyId == agencyId && !r.IsDeleted && (r.ReferenceId == referenceId || r.ReferenceId == null))
                .OrderBy(r => r.RoleName)
                .ToListAsync();

            var pendingObservations = await _context.ProgramAgendaSiteObservations
                .AsNoTracking()
                .Where(o => o.AgencyId == agencyId && !o.IsDeleted && o.Status == "Bekliyor"
                         && (!referenceId.HasValue || o.ReferenceId == referenceId.Value || o.ReferenceId == null))
                .OrderByDescending(o => o.Urgency == "Durdurma" ? 2 : (o.Urgency == "Acil" ? 1 : 0))
                .ThenByDescending(o => o.CreatedAt)
                .ToListAsync();

            // İlk açılışta sol menü katlı açılsın (tek tıkla açılır) -> tertemiz odak ekranı
            ViewData["CollapseSidebar"] = true;

            ViewBag.Templates = templates;
            ViewBag.Events = events;
            ViewBag.UnscheduledTasks = unscheduledTasks;
            ViewBag.DayTasks = dayTasks;
            ViewBag.PeriodTasks = periodTasks;
            ViewBag.MonthTasks = monthTasks;
            ViewBag.UpcomingTasks = upcomingTasks;
            ViewBag.ActiveReminders = activeReminders;
            ViewBag.TomorrowAlerts = tomorrowAlerts;
            ViewBag.SameDayEscalations = sameDayEscalations;
            ViewBag.WeekStart = weekStart;
            ViewBag.MonthFirst = monthFirst;
            ViewBag.GridStart = gridStart;
            ViewBag.MonthGridStart = monthGridStart;
            ViewBag.ViewMode = mode;
            ViewBag.FutureRuleQueue = futureRuleQueue;
            ViewBag.AllTasks = allTasks;
            ViewBag.SelectedDate = viewDay;
            ViewBag.Projects = projects;
            ViewBag.ActiveModule = module ?? "all";
            ViewBag.IsSantiyeScope = isSantiyeScope;
            ViewBag.ActiveTab = roleCtx.CanManageDiary ? (string.IsNullOrWhiteSpace(tab) ? "agenda" : tab) : "agenda";
            ViewBag.SelectedTemplateId = templateId ?? templates.FirstOrDefault()?.Id;
            ViewBag.SelectedReferenceId = referenceId;
            ViewBag.SelectedProjectName = selectedProject?.Name;

            // Faz 1-8 Seçmeli İş Kataloğu & DXF / Depo / Satın Alma Özeti & Şirket Garajı Araç Kataloğu
            var phaseCatalog = await _agendaService.GetPhaseCatalogAsync(agencyId, referenceId);
            var materialSnapshot = await _agendaService.GetSiteMaterialSnapshotAsync(agencyId, referenceId);
            var garageCatalog = await _agendaService.GetGarageVehicleCatalogAsync(agencyId);
            ViewBag.GarageCatalog = garageCatalog;
            var handoffCandidates = new List<PhaseHandoffCandidate>();
            foreach (var evItem in events.Where(e => e.Template != null && e.Template.NextTemplateId.HasValue && e.Tasks.Any()))
            {
                int nextId = evItem.Template!.NextTemplateId!.Value;
                var nextTpl = templates.FirstOrDefault(t => t.Id == nextId)
                    ?? await _context.ProgramAgendaTemplates.AsNoTracking().FirstOrDefaultAsync(t => t.Id == nextId && !t.IsDeleted);
                if (nextTpl == null) continue;

                bool allDone = evItem.Tasks.All(t => t.Status == "Tamamlandi" || t.Status == "Olumlu" || t.Status == "MazeretleGecildi");
                bool alreadyScheduled = events.Any(other => other.TemplateId == nextId && other.AnchorDate.Date >= evItem.AnchorDate.Date);
                if (allDone && !alreadyScheduled)
                {
                    handoffCandidates.Add(new PhaseHandoffCandidate
                    {
                        SourceEventId = evItem.Id,
                        SourceEventTitle = evItem.EventTitle,
                        NextTemplateId = nextTpl.Id,
                        NextTemplateName = nextTpl.Name,
                        SuggestedDate = DateTime.Today.AddDays(1)
                    });
                }
            }

            // Rol & Kadro ViewBag'leri
            ViewBag.PhaseCatalog = phaseCatalog;
            ViewBag.SiteMaterialSnapshot = materialSnapshot;
            ViewBag.PhaseHandoffCandidates = handoffCandidates;
            ViewBag.AgendaRoleMode = roleCtx.Mode;
            ViewBag.IsRealBoss = roleCtx.IsRealBoss;
            ViewBag.CanManageDiary = roleCtx.CanManageDiary;
            ViewBag.CanUpdateProgress = roleCtx.CanUpdateProgress;
            ViewBag.RoleUserDisplayName = roleCtx.UserDisplayName;
            ViewBag.WorkerPersonFilter = effectiveWorkerFilter;
            ViewBag.RosterOptions = rosterOptions;
            ViewBag.RoleAssignments = roleAssignments;
            ViewBag.PendingObservations = pendingObservations;

            return View();
        }

        [HttpPost]
        public async Task<IActionResult> CreateTemplate(string name, string moduleCategory, string? description, string? phaseTag, int? nextTemplateId, string? module, int? referenceId)
        {
            int agencyId = await ResolveAgencyIdAsync();
            var roleCtx = await ResolveAgendaRoleAsync(agencyId);
            if (!roleCtx.CanManageDiary)
            {
                TempData["ErrorMessage"] = "Prosedür tanımlama yetkisi sadece Şantiye Şefi / Yönetici rolüne aittir.";
                return RedirectToAction(nameof(Index), new { tab = "agenda", module = module ?? "all", referenceId });
            }

            if (string.IsNullOrWhiteSpace(name))
            {
                TempData["ErrorMessage"] = "Lütfen şablon adını giriniz.";
                return RedirectToAction(nameof(Index), new { tab = "templates", module = module ?? "all", referenceId });
            }

            bool isSantiyeScope = string.Equals(module, "Santiye", StringComparison.OrdinalIgnoreCase) || (referenceId.HasValue && referenceId.Value > 0);
            string resolvedCat = isSantiyeScope ? "Santiye" : (string.IsNullOrWhiteSpace(moduleCategory) ? "Santiye" : moduleCategory.Trim());

            var tpl = new ProgramAgendaTemplate
            {
                AgencyId = agencyId,
                Name = name.Trim(),
                ModuleCategory = resolvedCat,
                Description = description?.Trim(),
                PhaseTag = string.IsNullOrWhiteSpace(phaseTag) ? null : phaseTag.Trim(),
                NextTemplateId = (nextTemplateId.HasValue && nextTemplateId.Value > 0) ? nextTemplateId.Value : null,
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            };

            _context.ProgramAgendaTemplates.Add(tpl);
            await _context.SaveChangesAsync();

            TempData["SuccessMessage"] = $"'{tpl.Name}' kuralı oluşturuldu. Şimdi Soru-Cevap ile öncesi/sonrası davranışlarını ekleyebilirsiniz.";
            return RedirectToAction(nameof(Index), new { tab = "templates", templateId = tpl.Id, module = module ?? "all", referenceId });
        }

        [HttpPost]
        public async Task<IActionResult> UpdateTemplateLink(int templateId, string? phaseTag, int? nextTemplateId, string? module, int? referenceId)
        {
            int agencyId = await ResolveAgencyIdAsync();
            var roleCtx = await ResolveAgendaRoleAsync(agencyId);
            if (!roleCtx.CanManageDiary)
            {
                TempData["ErrorMessage"] = "Bu işlem için yetkiniz yok.";
                return RedirectToAction(nameof(Index), new { tab = "templates", templateId, module = module ?? "all", referenceId });
            }
            var res = await _agendaService.UpdateTemplatePhaseAndNextAsync(agencyId, templateId, phaseTag, nextTemplateId);
            TempData[res.Success ? "SuccessMessage" : "ErrorMessage"] = res.Message;
            return RedirectToAction(nameof(Index), new { tab = "templates", templateId, module = module ?? "all", referenceId });
        }

        [HttpPost]
        public async Task<IActionResult> UpdateTaskNote(int taskId, string? taskNote, string? module, int? referenceId, string? selectedDate, string? viewMode)
        {
            int agencyId = await ResolveAgencyIdAsync();
            var roleCtx = await ResolveAgendaRoleAsync(agencyId);
            if (!roleCtx.CanManageDiary)
            {
                TempData["ErrorMessage"] = "Not güncelleme yetkisi Şantiye Şefi / Yönetici rolüne aittir.";
                return RedirectToAction(nameof(Index), new { tab = "agenda", module = module ?? "all", referenceId, selectedDate, viewMode });
            }
            var res = await _agendaService.UpdateTaskNoteAsync(agencyId, taskId, taskNote);
            TempData[res.Success ? "SuccessMessage" : "ErrorMessage"] = res.Message;
            return RedirectToAction(nameof(Index), new { tab = "agenda", module = module ?? "all", referenceId, selectedDate, viewMode });
        }

        [HttpPost]
        public async Task<IActionResult> DeleteTemplate(int templateId, string? module, int? referenceId)
        {
            int agencyId = await ResolveAgencyIdAsync();
            var tpl = await _context.ProgramAgendaTemplates.FirstOrDefaultAsync(t => t.Id == templateId && t.AgencyId == agencyId && !t.IsDeleted);
            if (tpl != null)
            {
                tpl.IsDeleted = true;
                tpl.UpdatedAt = DateTime.UtcNow;
                await _context.SaveChangesAsync();
                TempData["SuccessMessage"] = $"'{tpl.Name}' kuralı kaldırıldı.";
            }
            return RedirectToAction(nameof(Index), new { tab = "templates", module = module ?? "all", referenceId });
        }

        [HttpPost]
        public async Task<IActionResult> AddTemplateStep(
            int templateId,
            string title,
            int offsetDays,
            string categoryName,
            string stepType,
            bool isMandatoryGate,
            string defaultRoleName,
            string? requiredEquipmentOrAsset,
            string? weatherConditionRule,
            bool requiresResult,
            int? expectedResultDays,
            string? instructions,
            string? negativeRuleTitle,
            string? negativeRuleActionType,
            int? negativeRuleOffsetDays,
            string? negativeRuleRoleName,
            string? scheduledTime,
            int? linkedSubTemplateId,
            string? module,
            int? referenceId)
        {
            int agencyId = await ResolveAgencyIdAsync();
            var tpl = await _context.ProgramAgendaTemplates
                .Include(t => t.Steps.Where(s => !s.IsDeleted))
                .FirstOrDefaultAsync(t => t.Id == templateId && t.AgencyId == agencyId && !t.IsDeleted);

            if (tpl == null) return NotFound();
            if (string.IsNullOrWhiteSpace(title))
            {
                TempData["ErrorMessage"] = "Adım açıklaması boş bırakılamaz.";
                return RedirectToAction(nameof(Index), new { tab = "templates", templateId, module = module ?? "all", referenceId });
            }

            int nextOrder = tpl.Steps.Any() ? tpl.Steps.Max(s => s.StepOrder) + 1 : 1;
            var step = new ProgramAgendaTemplateStep
            {
                TemplateId = tpl.Id,
                StepOrder = nextOrder,
                Title = title.Trim(),
                OffsetDays = offsetDays,
                CategoryName = string.IsNullOrWhiteSpace(categoryName) ? "Operasyon" : categoryName.Trim(),
                StepType = string.IsNullOrWhiteSpace(stepType) ? "Gorev" : stepType.Trim(),
                IsMandatoryGate = isMandatoryGate,
                DefaultRoleName = string.IsNullOrWhiteSpace(defaultRoleName) ? "Şantiye Şefi" : defaultRoleName.Trim(),
                RequiredEquipmentOrAsset = requiredEquipmentOrAsset?.Trim(),
                WeatherConditionRule = weatherConditionRule?.Trim(),
                RequiresResult = requiresResult,
                ExpectedResultDays = expectedResultDays,
                Instructions = instructions?.Trim(),
                ScheduledTime = string.IsNullOrWhiteSpace(scheduledTime) ? null : scheduledTime.Trim(),
                LinkedSubTemplateId = (linkedSubTemplateId.HasValue && linkedSubTemplateId.Value > 0 && linkedSubTemplateId.Value != tpl.Id) ? linkedSubTemplateId.Value : null,
                CreatedAt = DateTime.UtcNow
            };

            if (!string.IsNullOrWhiteSpace(negativeRuleTitle))
            {
                step.Rules.Add(new ProgramAgendaStepRule
                {
                    TriggerOutcome = "Olumsuz",
                    ActionType = string.IsNullOrWhiteSpace(negativeRuleActionType) ? "YeniGorevAc" : negativeRuleActionType.Trim(),
                    ActionTitle = negativeRuleTitle.Trim(),
                    ActionOffsetDays = negativeRuleOffsetDays ?? 1,
                    TargetRoleName = string.IsNullOrWhiteSpace(negativeRuleRoleName) ? "Şantiye Şefi" : negativeRuleRoleName.Trim(),
                    CreatedAt = DateTime.UtcNow
                });
            }

            _context.ProgramAgendaTemplateSteps.Add(step);
            await _context.SaveChangesAsync();

            TempData["SuccessMessage"] = $"'{step.Title}' ({(offsetDays < 0 ? $"T{offsetDays}" : offsetDays == 0 ? "T=0" : $"T+{offsetDays}")}) kurala eklendi.";
            return RedirectToAction(nameof(Index), new { tab = "templates", templateId, module = module ?? "all", referenceId });
        }

        [HttpPost]
        public async Task<IActionResult> DeleteTemplateStep(int stepId, int templateId, string? module, int? referenceId)
        {
            int agencyId = await ResolveAgencyIdAsync();
            var step = await _context.ProgramAgendaTemplateSteps
                .Include(s => s.Template)
                .FirstOrDefaultAsync(s => s.Id == stepId && !s.IsDeleted && s.Template.AgencyId == agencyId);

            if (step != null)
            {
                step.IsDeleted = true;
                step.UpdatedAt = DateTime.UtcNow;
                await _context.SaveChangesAsync();
                TempData["SuccessMessage"] = "Adım kuraldan çıkarıldı.";
            }
            return RedirectToAction(nameof(Index), new { tab = "templates", templateId, module = module ?? "all", referenceId });
        }

        [HttpPost]
        public async Task<IActionResult> SeedSamples(string? module, int? referenceId)
        {
            int agencyId = await ResolveAgencyIdAsync();
            var roleCtx = await ResolveAgendaRoleAsync(agencyId);
            if (!roleCtx.CanManageDiary)
            {
                TempData["ErrorMessage"] = "Bu işlem için Şantiye Şefi / Yönetici yetkisi gerekir.";
                return RedirectToAction(nameof(Index), new { tab = "agenda", module = module ?? "all", referenceId });
            }
            bool isSantiyeScope = string.Equals(module, "Santiye", StringComparison.OrdinalIgnoreCase) || (referenceId.HasValue && referenceId.Value > 0);
            int added = await _agendaService.SeedSampleTemplatesForAgencyAsync(agencyId, isSantiyeScope ? "Santiye" : null);
            TempData["SuccessMessage"] = added > 0
                ? $"{added} adet örnek şantiye prosedürü (Beton Dökümü, Grobeton & Demir) Kural Merkezi'ne eklendi."
                : "Örnek prosedürler zaten mevcut.";
            return RedirectToAction(nameof(Index), new { tab = "templates", module = module ?? "all", referenceId });
        }

        [HttpPost]
        public async Task<IActionResult> ScheduleEvent(
            int templateId,
            DateTime anchorDate,
            string? eventTitle,
            string? targetModule,
            int? referenceId,
            string? referenceLabel,
            string? assignedCrewSummary,
            string? weatherNote)
        {
            int agencyId = await ResolveAgencyIdAsync();
            var ev = await _agendaService.CreateEventFromTemplateAsync(
                agencyId, templateId, anchorDate, eventTitle, targetModule, referenceId, referenceLabel, assignedCrewSummary, weatherNote);

            if (ev == null)
            {
                TempData["ErrorMessage"] = "Seçilen şablon bulunamadı.";
                return RedirectToAction(nameof(Index), new { tab = "agenda", module = targetModule ?? "all", referenceId });
            }

            TempData["SuccessMessage"] = $"'{ev.EventTitle}' ({ev.AnchorDate:dd.MM.yyyy}) deftere işlendi; {ev.Tasks.Count} kural adımı günü geldiğinde ilgili günün sayfasına otomatik düşecek.";
            return RedirectToAction(nameof(Index), new { tab = "agenda", module = targetModule ?? "all", referenceId, selectedDate = ev.AnchorDate.ToString("yyyy-MM-dd") });
        }

        [HttpPost]
        public async Task<IActionResult> RescheduleEvent(int eventId, DateTime newAnchorDate, string? module, int? referenceId, string? selectedDate)
        {
            int agencyId = await ResolveAgencyIdAsync();
            var res = await _agendaService.RescheduleEventAnchorAsync(agencyId, eventId, newAnchorDate);
            TempData[res.Success ? "SuccessMessage" : "ErrorMessage"] = res.Message;
            return RedirectToAction(nameof(Index), new { tab = "agenda", module = module ?? "all", referenceId, selectedDate = newAnchorDate.ToString("yyyy-MM-dd") });
        }

        [HttpPost]
        public async Task<IActionResult> DeleteEvent(int eventId, string? module, int? referenceId, string? selectedDate)
        {
            int agencyId = await ResolveAgencyIdAsync();
            var ev = await _context.ProgramAgendaEvents.FirstOrDefaultAsync(e => e.Id == eventId && e.AgencyId == agencyId && !e.IsDeleted);
            if (ev != null)
            {
                ev.IsDeleted = true;
                ev.UpdatedAt = DateTime.UtcNow;
                await _context.SaveChangesAsync();
                TempData["SuccessMessage"] = $"'{ev.EventTitle}' olayı ajandadan kaldırıldı.";
            }
            return RedirectToAction(nameof(Index), new { tab = "agenda", module = module ?? "all", referenceId, selectedDate });
        }

        [HttpPost]
        public async Task<IActionResult> UpdateTaskStatus(int taskId, string newStatus, string? resultNote, string? module, int? referenceId, string? selectedDate, string? viewMode, string? asRole = null, string? workerPerson = null)
        {
            int agencyId = await ResolveAgencyIdAsync();
            var roleCtx = await ResolveAgendaRoleAsync(agencyId, asRole);
            if (!roleCtx.CanUpdateProgress)
            {
                TempData["ErrorMessage"] = "İzleyici (Okuma) rolü görev durumunu değiştiremez.";
                return RedirectToAction(nameof(Index), new { tab = "agenda", module = module ?? "all", referenceId, selectedDate, viewMode, asRole, workerPerson });
            }
            var res = await _agendaService.UpdateTaskStatusAsync(agencyId, taskId, newStatus, resultNote);
            TempData[res.Success ? "SuccessMessage" : "ErrorMessage"] = res.Message;
            return RedirectToAction(nameof(Index), new { tab = "agenda", module = module ?? "all", referenceId, selectedDate, viewMode, asRole, workerPerson });
        }

        [HttpPost]
        public async Task<IActionResult> CreateQuickTask(
            DateTime dueDate,
            string title,
            string? targetModule,
            int? referenceId,
            string? referenceLabel,
            string? assignedRoleName,
            string? assignedPersonOrTeam,
            string? assigneeSelection,
            string? teamType,
            string? stepType,
            string? rootCauseCategory,
            string? rootCauseNote,
            decimal? costAmount,
            string? costType,
            string? paymentRecipient,
            bool requiresResult = false,
            bool autoMatchRules = false,
            int? explicitTemplateId = null,
            string? scheduledTime = null,
            int sortOrder = 0,
            int? reminderMinutesBefore = null,
            string? taskNote = null,
            IFormFile? beforePhoto = null,
            bool saveAndCreateProcedure = false,
            bool sendToMeeting = false,
            bool isUnscheduled = false,
            int? workerCount = null,
            string? viewMode = null,
            string? asRole = null)
        {
            int agencyId = await ResolveAgencyIdAsync();
            var roleCtx = await ResolveAgendaRoleAsync(agencyId, asRole);
            if (!roleCtx.CanManageDiary)
            {
                TempData["ErrorMessage"] = "Sadece Şantiye Şefi / Yönetici deftere yeni görev ekleyebilir. Çalışanlar ve izleyiciler yeni görev ekleyemez.";
                return RedirectToAction(nameof(Index), new { tab = "agenda", module = targetModule ?? "all", referenceId, selectedDate = dueDate.ToString("yyyy-MM-dd"), viewMode, asRole });
            }

            if (string.IsNullOrWhiteSpace(title))
            {
                TempData["ErrorMessage"] = "Lütfen ajandaya yazılacak iş / not başlığını girin.";
                return RedirectToAction(nameof(Index), new { tab = "agenda", module = targetModule ?? "all", referenceId, selectedDate = dueDate.ToString("yyyy-MM-dd"), viewMode });
            }

            if (referenceId.HasValue && string.IsNullOrWhiteSpace(referenceLabel))
            {
                referenceLabel = await _context.ConstructionProjects
                    .AsNoTracking()
                    .Where(p => p.Id == referenceId.Value && p.AgencyId == agencyId)
                    .Select(p => p.Name)
                    .FirstOrDefaultAsync();
            }

            var parsedAssignee = ParseAssigneeSelection(assigneeSelection, assignedPersonOrTeam);
            string resolvedTeamType = !string.IsNullOrWhiteSpace(teamType)
                ? teamType
                : (parsedAssignee.TargetType == "Taseron" ? "Taseron" : "KendiEkibimiz");

            string? beforePhotoUrl = await SaveAgendaPhotoAsync(beforePhoto);

            var res = await _agendaService.CreateCleanDiaryEntryAsync(
                agencyId, dueDate, title, targetModule ?? "Santiye", referenceId, referenceLabel,
                assignedRoleName, parsedAssignee.DisplayName, resolvedTeamType, stepType,
                rootCauseCategory, rootCauseNote, costAmount, costType, paymentRecipient, requiresResult,
                autoMatchRules, explicitTemplateId, scheduledTime, sortOrder,
                reminderMinutesBefore, parsedAssignee.TargetType, parsedAssignee.TargetId, taskNote, beforePhotoUrl, isUnscheduled, workerCount);

            if (sendToMeeting)
            {
                await _agendaService.EscalateTaskToMeetingAsync(agencyId, res.MainTask.Id, rootCauseNote);
            }

            if (saveAndCreateProcedure)
            {
                var newTpl = new ProgramAgendaTemplate
                {
                    AgencyId = agencyId,
                    Name = title.Trim(),
                    ModuleCategory = "Santiye",
                    Description = "Ajanda satırından hızlı prosedür olarak açıldı.",
                    IsActive = true,
                    CreatedAt = DateTime.UtcNow
                };
                _context.ProgramAgendaTemplates.Add(newTpl);
                await _context.SaveChangesAsync();

                TempData["SuccessMessage"] = $"'{res.MainTask.Title}' ajandaya eklendi ve prosedür şablonu oluşturuldu — şimdi aşağıdaki karttan öncesi/sonrası adımlarını yazabilirsiniz.";
                return RedirectToAction(nameof(Index), new { tab = "templates", templateId = newTpl.Id, module = targetModule ?? "all", referenceId });
            }

            TempData["SuccessMessage"] = isUnscheduled
                ? $"📌 '{res.MainTask.Title}' tarihsiz bekleyen işler alanına eklendi — tarih belirlenene kadar her gün elinizin altında kalacaktır."
                : (res.MatchedRule
                    ? $"'{res.MainTask.Title}' ({dueDate:dd.MM.yyyy}{(string.IsNullOrWhiteSpace(res.MainTask.ScheduledTime) ? "" : " " + res.MainTask.ScheduledTime)}) deftere yazıldı. '{res.MatchedTemplateName}' prosedürü eşleşti — {res.BackgroundQueuedCount} ileri/geri adım haftalık & aylık takvime işlendi."
                    : (sendToMeeting
                        ? $"'{res.MainTask.Title}' ajandaya yazıldı ve Toplantı & Karar Masası'na acil konu olarak gönderildi."
                        : $"'{res.MainTask.Title}' ({res.MainTask.DueDate:dd.MM.yyyy}{(string.IsNullOrWhiteSpace(res.MainTask.ScheduledTime) ? "" : " " + res.MainTask.ScheduledTime)} • #{res.MainTask.SortOrder}) ajandaya eklendi."));

            return RedirectToAction(nameof(Index), new { tab = "agenda", module = targetModule ?? "all", referenceId, selectedDate = dueDate.ToString("yyyy-MM-dd"), viewMode });
        }

        [HttpPost]
        public async Task<IActionResult> ScheduleUnscheduledTask(int taskId, DateTime startDate, string? module, int? referenceId, string? viewMode)
        {
            int agencyId = await ResolveAgencyIdAsync();
            var roleCtx = await ResolveAgendaRoleAsync(agencyId);
            if (!roleCtx.CanManageDiary)
            {
                TempData["ErrorMessage"] = "Tarihlendirme yetkisi sadece Şantiye Şefi / Yönetici rolüne aittir.";
                return RedirectToAction(nameof(Index), new { tab = "agenda", module = module ?? "all", referenceId, viewMode });
            }

            var res = await _agendaService.ScheduleUnscheduledTaskAsync(agencyId, taskId, startDate);
            TempData[res.Success ? "SuccessMessage" : "ErrorMessage"] = res.Message;
            return RedirectToAction(nameof(Index), new { tab = "agenda", module = module ?? "all", referenceId, selectedDate = res.TargetDate.ToString("yyyy-MM-dd"), viewMode });
        }

        [HttpPost]
        public async Task<IActionResult> AssignTaskRoster(int taskId, string assigneeSelection, string? module, int? referenceId, string? selectedDate, string? viewMode)
        {
            int agencyId = await ResolveAgencyIdAsync();
            var roleCtx = await ResolveAgendaRoleAsync(agencyId);
            if (!roleCtx.CanManageDiary)
                return RedirectToAction(nameof(Worker), new { referenceId });

            var parsed = ParseAssigneeSelection(assigneeSelection, null);
            var res = await _agendaService.AssignTaskRosterAsync(agencyId, taskId, parsed.DisplayName, parsed.TargetType, parsed.TargetId);
            TempData[res.Success ? "SuccessMessage" : "ErrorMessage"] = res.Message;
            return RedirectToAction(nameof(Index), new { tab = "agenda", module = module ?? "all", referenceId, selectedDate, viewMode });
        }

        [HttpPost]
        public async Task<IActionResult> AttachProcedureToTask(int taskId, int? templateId, string? module, int? referenceId, string? selectedDate, string? viewMode)
        {
            int agencyId = await ResolveAgencyIdAsync();
            var roleCtx = await ResolveAgendaRoleAsync(agencyId);
            if (!roleCtx.CanManageDiary)
                return RedirectToAction(nameof(Worker), new { referenceId });

            var res = await _agendaService.AttachProcedureToTaskAsync(agencyId, taskId, templateId);
            TempData[res.Success ? "SuccessMessage" : "ErrorMessage"] = res.Message;
            return RedirectToAction(nameof(Index), new { tab = "agenda", module = module ?? "all", referenceId, selectedDate, viewMode });
        }

        [HttpPost]
        public async Task<IActionResult> SaveRoleAssignment(
            string roleName,
            string assigneeSelection,
            bool isAgencyWide = false,
            string? module = null,
            int? referenceId = null,
            string? selectedDate = null,
            string? viewMode = null)
        {
            int agencyId = await ResolveAgencyIdAsync();
            var roleCtx = await ResolveAgendaRoleAsync(agencyId);
            if (!roleCtx.CanManageDiary)
            {
                TempData["ErrorMessage"] = "Makam ataması için Şantiye Şefi / Yönetici yetkisi gerekir.";
                return RedirectToAction(nameof(Index), new { tab = "agenda", module = module ?? "all", referenceId, selectedDate, viewMode });
            }

            if (string.IsNullOrWhiteSpace(roleName) || string.IsNullOrWhiteSpace(assigneeSelection))
            {
                TempData["ErrorMessage"] = "Lütfen Makam ve Personel/Taşeron seçiniz.";
                return RedirectToAction(nameof(Index), new { tab = "agenda", module = module ?? "all", referenceId, selectedDate, viewMode });
            }

            var parsed = ParseAssigneeSelection(assigneeSelection, null);
            int? targetRef = isAgencyWide ? null : referenceId;
            string cleanRole = roleName.Trim();

            var existing = await _context.ProgramAgendaRoleAssignments
                .FirstOrDefaultAsync(r => r.AgencyId == agencyId && r.ReferenceId == targetRef && r.RoleName == cleanRole && !r.IsDeleted);

            if (existing == null)
            {
                existing = new ProgramAgendaRoleAssignment
                {
                    AgencyId = agencyId,
                    ReferenceId = targetRef,
                    RoleName = cleanRole,
                    CreatedAt = DateTime.UtcNow
                };
                _context.ProgramAgendaRoleAssignments.Add(existing);
            }

            existing.AssigneeType = parsed.TargetType ?? "Personel";
            existing.AssigneeId = parsed.TargetId;
            existing.AssigneeName = parsed.DisplayName ?? cleanRole;
            existing.UpdatedAt = DateTime.UtcNow;

            await _context.SaveChangesAsync();
            TempData["SuccessMessage"] = $"'{cleanRole}' makamına '{existing.AssigneeName}' atandı.";
            return RedirectToAction(nameof(Index), new { tab = "agenda", module = module ?? "all", referenceId, selectedDate, viewMode });
        }

        [HttpPost]
        public async Task<IActionResult> DeleteRoleAssignment(int assignmentId, string? module = null, int? referenceId = null, string? selectedDate = null, string? viewMode = null)
        {
            int agencyId = await ResolveAgencyIdAsync();
            var roleCtx = await ResolveAgendaRoleAsync(agencyId);
            if (!roleCtx.CanManageDiary)
                return RedirectToAction(nameof(Index), new { tab = "agenda", module = module ?? "all", referenceId, selectedDate, viewMode });

            var item = await _context.ProgramAgendaRoleAssignments.FirstOrDefaultAsync(r => r.Id == assignmentId && r.AgencyId == agencyId && !r.IsDeleted);
            if (item != null)
            {
                item.IsDeleted = true;
                item.UpdatedAt = DateTime.UtcNow;
                await _context.SaveChangesAsync();
                TempData["SuccessMessage"] = $"'{item.RoleName}' makam eşleştirmesi kaldırıldı.";
            }
            return RedirectToAction(nameof(Index), new { tab = "agenda", module = module ?? "all", referenceId, selectedDate, viewMode });
        }

        [HttpPost]
        public async Task<IActionResult> DispatchAction(
            int taskId,
            string dispatchAction,
            string? note,
            string? reassignPerson,
            DateTime? rolloverDate,
            IFormFile? beforePhoto,
            string? module,
            int? referenceId,
            string? selectedDate,
            string? viewMode,
            string? returnTo,
            string? personFilter,
            string? asRole = null)
        {
            int agencyId = await ResolveAgencyIdAsync();
            var roleCtx = await ResolveAgendaRoleAsync(agencyId, asRole);
            if (!roleCtx.CanUpdateProgress || (string.Equals(dispatchAction, "YenidenAta", StringComparison.OrdinalIgnoreCase) && !roleCtx.CanManageDiary))
            {
                TempData["ErrorMessage"] = "Bu işlem için yetkiniz bulunmuyor.";
                return RedirectToAction(nameof(Index), new { tab = "agenda", module = module ?? "all", referenceId, selectedDate, viewMode, asRole, workerPerson = personFilter });
            }
            string? photoUrl = await SaveAgendaPhotoAsync(beforePhoto);
            var res = await _agendaService.UpdateTaskDispatchAsync(agencyId, taskId, dispatchAction, note, reassignPerson, rolloverDate, photoUrl);
            TempData[res.Success ? "SuccessMessage" : "ErrorMessage"] = res.Message;

            if (string.Equals(returnTo, "worker", StringComparison.OrdinalIgnoreCase))
                return RedirectToAction(nameof(Worker), new { person = personFilter, referenceId });

            return RedirectToAction(nameof(Index), new { tab = "agenda", module = module ?? "all", referenceId, selectedDate, viewMode, asRole, workerPerson = personFilter });
        }

        [HttpPost]
        public async Task<IActionResult> CompleteWithEvidence(
            int taskId,
            string? newStatus,
            string? resultNote,
            IFormFile? afterPhoto,
            decimal? costAmount,
            string? costType,
            string? paymentRecipient,
            decimal? rentalDurationValue,
            decimal? rentalUnitRate,
            int? workerCount,
            string? module,
            int? referenceId,
            string? selectedDate,
            string? viewMode,
            string? returnTo,
            string? personFilter,
            string? asRole = null)
        {
            int agencyId = await ResolveAgencyIdAsync();
            var roleCtx = await ResolveAgendaRoleAsync(agencyId, asRole);
            if (!roleCtx.CanUpdateProgress)
            {
                TempData["ErrorMessage"] = "İzleyici (Okuma) rolü görev kapatamaz.";
                return RedirectToAction(nameof(Index), new { tab = "agenda", module = module ?? "all", referenceId, selectedDate, viewMode, asRole, workerPerson = personFilter });
            }
            string? afterUrl = await SaveAgendaPhotoAsync(afterPhoto);
            var res = await _agendaService.CompleteTaskWithEvidenceAsync(
                agencyId, taskId, string.IsNullOrWhiteSpace(newStatus) ? "Tamamlandi" : newStatus,
                resultNote, null, afterUrl, costAmount, costType, paymentRecipient, rentalDurationValue, rentalUnitRate, workerCount);

            TempData[res.Success ? "SuccessMessage" : "ErrorMessage"] = res.Message;

            if (string.Equals(returnTo, "worker", StringComparison.OrdinalIgnoreCase))
                return RedirectToAction(nameof(Worker), new { person = personFilter, referenceId });

            return RedirectToAction(nameof(Index), new { tab = "agenda", module = module ?? "all", referenceId, selectedDate, viewMode, asRole, workerPerson = personFilter });
        }

        [HttpPost]
        public async Task<IActionResult> UpdatePaymentStatus(int taskId, string paymentStatus, string? costType, string? module, int? referenceId, string? selectedDate, string? viewMode)
        {
            int agencyId = await ResolveAgencyIdAsync();
            var roleCtx = await ResolveAgendaRoleAsync(agencyId);
            if (!roleCtx.CanManageDiary)
            {
                TempData["ErrorMessage"] = "Ödeme onayı için Yönetici / Şef yetkisi gerekir.";
                return RedirectToAction(nameof(Index), new { tab = "agenda", module = module ?? "all", referenceId, selectedDate, viewMode });
            }
            var res = await _agendaService.UpdatePaymentStatusAsync(agencyId, taskId, paymentStatus, costType);
            TempData[res.Success ? "SuccessMessage" : "ErrorMessage"] = res.Message;
            return RedirectToAction(nameof(Index), new { tab = "agenda", module = module ?? "all", referenceId, selectedDate, viewMode });
        }

        [HttpPost]
        public async Task<IActionResult> ScheduleVehicleOperation(
            DateTime workDate,
            string? scheduledTime,
            int? referenceId,
            string? targetModule,
            string vehicleMode,
            int? ownVehicleId,
            string? machineCategory,
            string? supplierName,
            string? plateNumber,
            string? supplierPhone,
            string? durationUnit,
            decimal durationValue,
            decimal unitRate,
            string? costType,
            string? workDescription,
            bool isUnscheduled = false,
            string? viewMode = null)
        {
            int agencyId = await ResolveAgencyIdAsync();
            var roleCtx = await ResolveAgendaRoleAsync(agencyId);
            if (!roleCtx.CanManageDiary)
            {
                TempData["ErrorMessage"] = "Araç / Makine çağırma yetkisi sadece Şantiye Şefi / Yöneticiye aittir.";
                return RedirectToAction(nameof(Index), new { tab = "agenda", module = targetModule ?? "all", referenceId, selectedDate = workDate.ToString("yyyy-MM-dd"), viewMode });
            }

            string? refLabel = referenceId.HasValue
                ? await _context.ConstructionProjects.AsNoTracking().Where(p => p.Id == referenceId.Value && p.AgencyId == agencyId).Select(p => p.Name).FirstOrDefaultAsync()
                : null;

            var res = await _agendaService.ScheduleVehicleOperationAsync(
                agencyId, workDate, scheduledTime, referenceId, refLabel, targetModule,
                vehicleMode, ownVehicleId, machineCategory, supplierName, plateNumber, supplierPhone,
                durationUnit, durationValue, unitRate, costType, workDescription, isUnscheduled);

            TempData[res.Success ? "SuccessMessage" : "ErrorMessage"] = res.Message;
            return RedirectToAction(nameof(Index), new { tab = "agenda", module = targetModule ?? "all", referenceId, selectedDate = workDate.ToString("yyyy-MM-dd"), viewMode });
        }

        [HttpPost]
        public async Task<IActionResult> BindRentalToTask(
            int taskId,
            string? machineCategory,
            string supplierName,
            string? plateNumber,
            string? supplierPhone,
            string? durationUnit,
            decimal durationValue,
            decimal unitRate,
            string? costType,
            string? module,
            int? referenceId,
            string? selectedDate,
            string? viewMode)
        {
            int agencyId = await ResolveAgencyIdAsync();
            var roleCtx = await ResolveAgendaRoleAsync(agencyId);
            if (!roleCtx.CanManageDiary)
            {
                TempData["ErrorMessage"] = "Araç bağlama yetkisi Şef / Yönetici rolüne aittir.";
                return RedirectToAction(nameof(Index), new { tab = "agenda", module = module ?? "all", referenceId, selectedDate, viewMode });
            }

            var res = await _agendaService.BindRentalToTaskAsync(
                agencyId, taskId, machineCategory, supplierName, plateNumber, supplierPhone,
                durationUnit, durationValue, unitRate, costType);

            TempData[res.Success ? "SuccessMessage" : "ErrorMessage"] = res.Message;
            return RedirectToAction(nameof(Index), new { tab = "agenda", module = module ?? "all", referenceId, selectedDate, viewMode });
        }

        [HttpPost]
        public async Task<IActionResult> ScheduleEmergencyLabor(
            DateTime workDate,
            string? scheduledTime,
            int? referenceId,
            string? targetModule,
            string workTitle,
            string workerFullName,
            string? profession,
            string? phone,
            decimal dailyWage,
            decimal paidToday,
            string? costType,
            string? taskNote,
            bool isUnscheduled = false,
            string? viewMode = null)
        {
            int agencyId = await ResolveAgencyIdAsync();
            var roleCtx = await ResolveAgendaRoleAsync(agencyId);
            if (!roleCtx.CanManageDiary)
            {
                TempData["ErrorMessage"] = "Yevmiyeci ekleme yetkisi Şef / Yönetici rolüne aittir.";
                return RedirectToAction(nameof(Index), new { tab = "agenda", module = targetModule ?? "all", referenceId, selectedDate = workDate.ToString("yyyy-MM-dd"), viewMode });
            }

            string? refLabel = referenceId.HasValue
                ? await _context.ConstructionProjects.AsNoTracking().Where(p => p.Id == referenceId.Value && p.AgencyId == agencyId).Select(p => p.Name).FirstOrDefaultAsync()
                : null;

            var res = await _agendaService.ScheduleEmergencyLaborAsync(
                agencyId, workDate, scheduledTime, referenceId, refLabel, targetModule,
                workTitle, workerFullName, profession, phone, dailyWage, paidToday, costType, taskNote, isUnscheduled);

            TempData[res.Success ? "SuccessMessage" : "ErrorMessage"] = res.Message;
            return RedirectToAction(nameof(Index), new { tab = "agenda", module = targetModule ?? "all", referenceId, selectedDate = workDate.ToString("yyyy-MM-dd"), viewMode });
        }

        [HttpPost]
        public async Task<IActionResult> RecordUrgentPurchaseOrSalvage(
            DateTime workDate,
            string? scheduledTime,
            int? referenceId,
            string? targetModule,
            string entryType,
            string? purchaseCategory,
            string itemName,
            decimal quantity,
            string? unit,
            string? itemClass,
            string? supplierName,
            string? receiptNo,
            decimal amount,
            string? costType,
            string? taskNote,
            IFormFile? receiptPhoto,
            bool isUnscheduled = false,
            string? viewMode = null)
        {
            int agencyId = await ResolveAgencyIdAsync();
            var roleCtx = await ResolveAgendaRoleAsync(agencyId);
            if (!roleCtx.CanManageDiary)
            {
                TempData["ErrorMessage"] = "Acil alım / hurda fişi işleme yetkisi Şef / Yönetici rolüne aittir.";
                return RedirectToAction(nameof(Index), new { tab = "agenda", module = targetModule ?? "all", referenceId, selectedDate = workDate.ToString("yyyy-MM-dd"), viewMode });
            }

            string? refLabel = referenceId.HasValue
                ? await _context.ConstructionProjects.AsNoTracking().Where(p => p.Id == referenceId.Value && p.AgencyId == agencyId).Select(p => p.Name).FirstOrDefaultAsync()
                : null;
            string? photoUrl = await SaveAgendaPhotoAsync(receiptPhoto);
            string? userId = _userManager.GetUserId(User);

            var res = await _agendaService.RecordUrgentPurchaseOrSalvageAsync(
                agencyId, workDate, scheduledTime, referenceId, refLabel, targetModule,
                entryType, purchaseCategory, itemName, quantity, unit, itemClass,
                supplierName, receiptNo, amount, costType, taskNote, photoUrl, userId, isUnscheduled);

            TempData[res.Success ? "SuccessMessage" : "ErrorMessage"] = res.Message;
            return RedirectToAction(nameof(Index), new { tab = "agenda", module = targetModule ?? "all", referenceId, selectedDate = workDate.ToString("yyyy-MM-dd"), viewMode });
        }

        [HttpPost]
        public async Task<IActionResult> RecordMaterialReceipt(
            int? taskId,
            DateTime workDate,
            string itemName,
            decimal quantity,
            string? unit,
            string? supplierName,
            string? documentNumber,
            decimal? unitPrice,
            string? notes,
            IFormFile? irsaliyePhoto,
            string? module,
            int? referenceId,
            string? selectedDate,
            string? viewMode)
        {
            int agencyId = await ResolveAgencyIdAsync();
            var roleCtx = await ResolveAgendaRoleAsync(agencyId);
            if (!roleCtx.CanUpdateProgress)
            {
                TempData["ErrorMessage"] = "Mal kabul işlemi için yetkiniz bulunmuyor.";
                return RedirectToAction(nameof(Index), new { tab = "agenda", module = module ?? "all", referenceId, selectedDate, viewMode });
            }

            string? refLabel = referenceId.HasValue
                ? await _context.ConstructionProjects.AsNoTracking().Where(p => p.Id == referenceId.Value && p.AgencyId == agencyId).Select(p => p.Name).FirstOrDefaultAsync()
                : null;
            string? photoUrl = await SaveAgendaPhotoAsync(irsaliyePhoto);
            string? userId = _userManager.GetUserId(User);

            var res = await _agendaService.RecordMaterialReceiptAsync(
                agencyId, taskId, workDate, referenceId, refLabel,
                itemName, quantity, unit, supplierName ?? "Tedarikçi", documentNumber ?? "",
                unitPrice, notes, photoUrl, userId);

            TempData[res.Success ? "SuccessMessage" : "ErrorMessage"] = res.Message;
            return RedirectToAction(nameof(Index), new { tab = "agenda", module = module ?? "all", referenceId, selectedDate = selectedDate ?? workDate.ToString("yyyy-MM-dd"), viewMode });
        }

        [HttpPost]
        public async Task<IActionResult> MoveTaskOrder(int taskId, int direction, string? module, int? referenceId, string? selectedDate, string? viewMode)
        {
            int agencyId = await ResolveAgencyIdAsync();
            var roleCtx = await ResolveAgendaRoleAsync(agencyId);
            if (!roleCtx.CanManageDiary)
            {
                TempData["ErrorMessage"] = "Sıra değişikliği için Şantiye Şefi yetkisi gerekir.";
                return RedirectToAction(nameof(Index), new { tab = "agenda", module = module ?? "all", referenceId, selectedDate, viewMode });
            }
            var res = await _agendaService.MoveTaskOrderAsync(agencyId, taskId, direction);
            TempData[res.Success ? "SuccessMessage" : "ErrorMessage"] = res.Message;
            return RedirectToAction(nameof(Index), new { tab = "agenda", module = module ?? "all", referenceId, selectedDate, viewMode });
        }

        [HttpPost]
        public async Task<IActionResult> SubmitFieldQuestion(
            int taskId,
            string questionNote,
            IFormFile? issuePhoto,
            string? module,
            int? referenceId,
            string? selectedDate,
            string? viewMode,
            string? returnTo,
            string? personFilter,
            string? asRole = null)
        {
            int agencyId = await ResolveAgencyIdAsync();
            string? photoUrl = await SaveAgendaPhotoAsync(issuePhoto);
            var res = await _agendaService.SubmitFieldQuestionAsync(agencyId, taskId, questionNote, photoUrl);
            TempData[res.Success ? "SuccessMessage" : "ErrorMessage"] = res.Message;

            if (string.Equals(returnTo, "worker", StringComparison.OrdinalIgnoreCase))
                return RedirectToAction(nameof(Worker), new { person = personFilter, referenceId });

            return RedirectToAction(nameof(Index), new { tab = "agenda", module = module ?? "all", referenceId, selectedDate, viewMode, asRole, workerPerson = personFilter });
        }

        [HttpPost]
        public async Task<IActionResult> SubmitChefReply(
            int taskId,
            string replyNote,
            string? module,
            int? referenceId,
            string? selectedDate,
            string? viewMode)
        {
            int agencyId = await ResolveAgencyIdAsync();
            var roleCtx = await ResolveAgendaRoleAsync(agencyId);
            if (!roleCtx.CanManageDiary)
            {
                TempData["ErrorMessage"] = "Cevap yazma yetkisi Şantiye Şefi / Yönetici rolüne aittir.";
                return RedirectToAction(nameof(Index), new { tab = "agenda", module = module ?? "all", referenceId, selectedDate, viewMode });
            }
            var res = await _agendaService.SubmitChefReplyAsync(agencyId, taskId, replyNote);
            TempData[res.Success ? "SuccessMessage" : "ErrorMessage"] = res.Message;
            return RedirectToAction(nameof(Index), new { tab = "agenda", module = module ?? "all", referenceId, selectedDate, viewMode });
        }

        [HttpPost]
        public async Task<IActionResult> MarkTaskReviewed(int taskId, string? module, int? referenceId, string? selectedDate, string? viewMode)
        {
            int agencyId = await ResolveAgencyIdAsync();
            var roleCtx = await ResolveAgendaRoleAsync(agencyId);
            if (!roleCtx.CanManageDiary)
                return RedirectToAction(nameof(Index), new { tab = "agenda", module = module ?? "all", referenceId, selectedDate, viewMode });

            var res = await _agendaService.MarkTaskReviewedAsync(agencyId, taskId);
            TempData[res.Success ? "SuccessMessage" : "ErrorMessage"] = res.Message;
            return RedirectToAction(nameof(Index), new { tab = "agenda", module = module ?? "all", referenceId, selectedDate, viewMode });
        }

        [HttpPost]
        public async Task<IActionResult> EscalateTaskToMeeting(int taskId, string? extraNote, string? module, int? referenceId, string? selectedDate, string? viewMode)
        {
            int agencyId = await ResolveAgencyIdAsync();
            var roleCtx = await ResolveAgendaRoleAsync(agencyId);
            if (!roleCtx.CanManageDiary)
            {
                TempData["ErrorMessage"] = "Bu işlem için Şantiye Şefi / Yönetici yetkisi gerekir.";
                return RedirectToAction(nameof(Index), new { tab = "agenda", module = module ?? "all", referenceId, selectedDate, viewMode });
            }
            var res = await _agendaService.EscalateTaskToMeetingAsync(agencyId, taskId, extraNote);
            TempData[res.Success ? "SuccessMessage" : "ErrorMessage"] = res.Message;
            return RedirectToAction(nameof(Index), new { tab = "agenda", module = module ?? "all", referenceId, selectedDate, viewMode });
        }

        [HttpPost]
        public async Task<IActionResult> SubmitSiteObservation(
            int? referenceId,
            string reporterRole,
            string category,
            string? locationNote,
            string description,
            string urgency,
            IFormFile? observationPhoto,
            bool sendToMeetingNow = false,
            string? personFilter = null,
            string? returnTo = "worker")
        {
            if (string.IsNullOrWhiteSpace(description))
            {
                TempData["ErrorMessage"] = "Lütfen tespit veya öneri açıklamasını yazın.";
                return RedirectToAction(nameof(Worker), new { person = personFilter, referenceId });
            }

            int agencyId = await ResolveAgencyIdAsync();
            var roleCtx = await ResolveAgendaRoleAsync(agencyId);
            string reporterName = !string.IsNullOrWhiteSpace(personFilter) ? personFilter.Trim() : roleCtx.UserDisplayName;
            string? photoUrl = await SaveAgendaPhotoAsync(observationPhoto);

            var obs = await _agendaService.CreateSiteObservationAsync(
                agencyId, referenceId, reporterName, reporterRole, category, locationNote, description, photoUrl, urgency);

            if (sendToMeetingNow)
            {
                await _agendaService.EscalateObservationToMeetingAsync(agencyId, obs.Id, "Sahadan doğrudan acil karar talebi olarak açıldı.");
                TempData["SuccessMessage"] = "Tespitiniz hem Şantiye Şefine hem de Toplantı & Karar Masası'na acil karar konusu olarak gönderildi.";
            }
            else
            {
                TempData["SuccessMessage"] = "Saha tespiti / fotoğrafı Şantiye Şefinin onay kutusuna iletildi.";
            }

            if (string.Equals(returnTo, "index", StringComparison.OrdinalIgnoreCase) && roleCtx.CanManageDiary)
                return RedirectToAction(nameof(Index), new { tab = "agenda", module = "Santiye", referenceId });

            return RedirectToAction(nameof(Worker), new { person = personFilter, referenceId });
        }

        [HttpPost]
        public async Task<IActionResult> ConvertObservationToTask(
            int observationId,
            DateTime dueDate,
            string? scheduledTime,
            string? assigneeSelection,
            string? module,
            int? referenceId,
            string? selectedDate,
            string? viewMode)
        {
            int agencyId = await ResolveAgencyIdAsync();
            var roleCtx = await ResolveAgendaRoleAsync(agencyId);
            if (!roleCtx.CanManageDiary)
                return RedirectToAction(nameof(Worker), new { referenceId });

            var parsed = ParseAssigneeSelection(assigneeSelection, null);
            var res = await _agendaService.ConvertObservationToTaskAsync(
                agencyId, observationId, dueDate, scheduledTime, parsed.DisplayName, parsed.TargetType, parsed.TargetId);
            TempData[res.Success ? "SuccessMessage" : "ErrorMessage"] = res.Message;
            return RedirectToAction(nameof(Index), new { tab = "agenda", module = module ?? "all", referenceId, selectedDate = dueDate.ToString("yyyy-MM-dd"), viewMode });
        }

        [HttpPost]
        public async Task<IActionResult> EscalateObservationToMeeting(int observationId, string? extraNote, string? module, int? referenceId, string? selectedDate, string? viewMode)
        {
            int agencyId = await ResolveAgencyIdAsync();
            var roleCtx = await ResolveAgendaRoleAsync(agencyId);
            if (!roleCtx.CanManageDiary)
                return RedirectToAction(nameof(Worker), new { referenceId });

            var res = await _agendaService.EscalateObservationToMeetingAsync(agencyId, observationId, extraNote);
            TempData[res.Success ? "SuccessMessage" : "ErrorMessage"] = res.Message;
            return RedirectToAction(nameof(Index), new { tab = "agenda", module = module ?? "all", referenceId, selectedDate, viewMode });
        }

        [HttpPost]
        public async Task<IActionResult> DismissObservation(int observationId, string? module, int? referenceId, string? selectedDate, string? viewMode)
        {
            int agencyId = await ResolveAgencyIdAsync();
            var roleCtx = await ResolveAgendaRoleAsync(agencyId);
            if (!roleCtx.CanManageDiary)
                return RedirectToAction(nameof(Worker), new { referenceId });

            var obs = await _context.ProgramAgendaSiteObservations.FirstOrDefaultAsync(o => o.Id == observationId && o.AgencyId == agencyId && !o.IsDeleted);
            if (obs != null)
            {
                obs.Status = "Reddedildi";
                obs.UpdatedAt = DateTime.UtcNow;
                await _context.SaveChangesAsync();
                TempData["SuccessMessage"] = "Saha bildirimi kapatıldı.";
            }
            return RedirectToAction(nameof(Index), new { tab = "agenda", module = module ?? "all", referenceId, selectedDate, viewMode });
        }

        public async Task<IActionResult> Worker(string? person = null, int? referenceId = null, string? viewDay = "upcoming")
        {
            int agencyId = await ResolveAgencyIdAsync();
            var roleCtx = await ResolveAgendaRoleAsync(agencyId);
            bool isLockedPersonal = !roleCtx.IsRealBoss && !roleCtx.CanManageDiary;

            string effectivePerson = isLockedPersonal
                ? (roleCtx.WorkerName ?? roleCtx.UserDisplayName)
                : (person?.Trim() ?? "");

            var tasksQuery = _context.ProgramAgendaTasks
                .Include(t => t.Event)
                .Where(t => !t.IsDeleted && !t.IsUnscheduled && t.Event.AgencyId == agencyId && !t.Event.IsDeleted);

            if (referenceId.HasValue && referenceId.Value > 0)
            {
                tasksQuery = tasksQuery.Where(t => t.Event.ReferenceId == referenceId.Value);
            }

            if (!string.IsNullOrWhiteSpace(effectivePerson))
            {
                string p = effectivePerson;
                string? subName = roleCtx.WorkerSubcontractorName;
                int? wId = roleCtx.WorkerId;
                tasksQuery = tasksQuery.Where(t =>
                    (wId.HasValue && t.AssignedTargetType == "Isci" && t.AssignedTargetId == wId.Value) ||
                    (t.AssignedPersonOrTeam != null && t.AssignedPersonOrTeam.Contains(p)) ||
                    t.AssignedRoleName.Contains(p) ||
                    (!string.IsNullOrWhiteSpace(subName) && t.AssignedPersonOrTeam != null && t.AssignedPersonOrTeam.Contains(subName)));
            }

            DateTime today = DateTime.Today;
            DateTime tomorrow = today.AddDays(1);

            if (viewDay == "today")
            {
                tasksQuery = tasksQuery.Where(t => t.DueDate <= today && t.Status == "Bekliyor");
            }
            else if (viewDay == "tomorrow")
            {
                tasksQuery = tasksQuery.Where(t => t.DueDate == tomorrow);
            }
            else
            {
                DateTime horizon = today.AddDays(7);
                tasksQuery = tasksQuery.Where(t => t.DueDate <= horizon);
            }

            var tasks = await tasksQuery
                .OrderBy(t => t.Status == "Bekliyor" ? 0 : 1)
                .ThenBy(t => t.DueDate)
                .ThenBy(t => t.ScheduledTime ?? "00:00")
                .ToListAsync();

            var projects = await _context.ConstructionProjects
                .AsNoTracking()
                .Where(p => p.AgencyId == agencyId && !p.IsDeleted)
                .OrderByDescending(p => p.Id)
                .ToListAsync();

            var myObservations = await _context.ProgramAgendaSiteObservations
                .AsNoTracking()
                .Where(o => o.AgencyId == agencyId && !o.IsDeleted
                         && (!referenceId.HasValue || o.ReferenceId == referenceId.Value)
                         && (!isLockedPersonal || o.ReportedByName == roleCtx.UserDisplayName || o.ReportedByName == effectivePerson))
                .OrderByDescending(o => o.CreatedAt)
                .Take(10)
                .ToListAsync();

            ViewBag.Tasks = tasks;
            ViewBag.Projects = projects;
            ViewBag.MyObservations = myObservations;
            ViewBag.PersonFilter = effectivePerson;
            ViewBag.ReferenceId = referenceId;
            ViewBag.ViewDay = viewDay ?? "upcoming";
            ViewBag.WorkerDisplayName = isLockedPersonal ? effectivePerson : roleCtx.UserDisplayName;
            ViewBag.IsLockedPersonalPwa = isLockedPersonal;
            ViewBag.CanReturnToChiefDesk = roleCtx.IsRealBoss || roleCtx.CanManageDiary;

            return View();
        }
    }
}
