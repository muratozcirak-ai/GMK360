using System;
using System.Linq;
using System.Threading.Tasks;
using GMK360.Core.Entities.Identity;
using GMK360.Core.Entities.ProgramAgenda;
using GMK360.Data.Contexts;
using GMK360.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace GMK360.Web.Controllers
{
    [Authorize]
    public class ProgramAgendaController : Controller
    {
        private readonly ApplicationDbContext _context;
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly ProgramAgendaService _agendaService;

        public ProgramAgendaController(
            ApplicationDbContext context,
            UserManager<ApplicationUser> userManager,
            ProgramAgendaService agendaService)
        {
            _context = context;
            _userManager = userManager;
            _agendaService = agendaService;
        }

        private async Task<int> ResolveAgencyIdAsync()
        {
            var userId = _userManager.GetUserId(User);
            if (!string.IsNullOrEmpty(userId))
            {
                var consultant = await _context.AgencyConsultants
                    .AsNoTracking()
                    .FirstOrDefaultAsync(c => c.UserId == userId && !c.IsDeleted);
                if (consultant != null && consultant.AgencyId > 0)
                    return consultant.AgencyId;
            }
            var firstAgency = await _context.Agencies.AsNoTracking().OrderBy(a => a.Id).FirstOrDefaultAsync();
            return firstAgency?.Id ?? 1;
        }

        public async Task<IActionResult> Index(string? module = "all", string? tab = "agenda", int? templateId = null)
        {
            int agencyId = await ResolveAgencyIdAsync();

            var templates = await _context.ProgramAgendaTemplates
                .Include(t => t.Steps.Where(s => !s.IsDeleted))
                    .ThenInclude(s => s.Rules.Where(r => !r.IsDeleted))
                .Where(t => t.AgencyId == agencyId && !t.IsDeleted)
                .OrderByDescending(t => t.CreatedAt)
                .ToListAsync();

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

            var events = await eventsQuery
                .OrderBy(e => e.Status == "Tamamlandi" ? 1 : 0)
                .ThenBy(e => e.AnchorDate)
                .ToListAsync();

            foreach (var ev in events)
            {
                ev.Tasks = ev.Tasks.OrderBy(tk => tk.DueDate).ThenBy(tk => tk.OffsetDays).ToList();
            }

            ViewBag.Templates = templates;
            ViewBag.Events = events;
            ViewBag.ActiveModule = module ?? "all";
            ViewBag.ActiveTab = string.IsNullOrWhiteSpace(tab) ? "agenda" : tab;
            ViewBag.SelectedTemplateId = templateId ?? templates.FirstOrDefault()?.Id;

            return View();
        }

        [HttpPost]
        public async Task<IActionResult> CreateTemplate(string name, string moduleCategory, string? description)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                TempData["ErrorMessage"] = "Lütfen şablon adını giriniz.";
                return RedirectToAction(nameof(Index), new { tab = "templates" });
            }

            int agencyId = await ResolveAgencyIdAsync();
            var tpl = new ProgramAgendaTemplate
            {
                AgencyId = agencyId,
                Name = name.Trim(),
                ModuleCategory = string.IsNullOrWhiteSpace(moduleCategory) ? "Santiye" : moduleCategory.Trim(),
                Description = description?.Trim(),
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            };

            _context.ProgramAgendaTemplates.Add(tpl);
            await _context.SaveChangesAsync();

            TempData["SuccessMessage"] = $"'{tpl.Name}' prosedür şablonu oluşturuldu. Şimdi T-X / T=0 / T+Y adımlarını ekleyebilirsiniz.";
            return RedirectToAction(nameof(Index), new { tab = "templates", templateId = tpl.Id });
        }

        [HttpPost]
        public async Task<IActionResult> DeleteTemplate(int templateId)
        {
            int agencyId = await ResolveAgencyIdAsync();
            var tpl = await _context.ProgramAgendaTemplates.FirstOrDefaultAsync(t => t.Id == templateId && t.AgencyId == agencyId && !t.IsDeleted);
            if (tpl != null)
            {
                tpl.IsDeleted = true;
                tpl.UpdatedAt = DateTime.UtcNow;
                await _context.SaveChangesAsync();
                TempData["SuccessMessage"] = $"'{tpl.Name}' şablonu kaldırıldı.";
            }
            return RedirectToAction(nameof(Index), new { tab = "templates" });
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
            string? negativeRuleRoleName)
        {
            int agencyId = await ResolveAgencyIdAsync();
            var tpl = await _context.ProgramAgendaTemplates
                .Include(t => t.Steps.Where(s => !s.IsDeleted))
                .FirstOrDefaultAsync(t => t.Id == templateId && t.AgencyId == agencyId && !t.IsDeleted);

            if (tpl == null) return NotFound();
            if (string.IsNullOrWhiteSpace(title))
            {
                TempData["ErrorMessage"] = "Adım açıklaması boş bırakılamaz.";
                return RedirectToAction(nameof(Index), new { tab = "templates", templateId });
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

            TempData["SuccessMessage"] = $"'{step.Title}' ({(offsetDays < 0 ? $"T{offsetDays}" : offsetDays == 0 ? "T=0" : $"T+{offsetDays}")}) adımı şablona eklendi.";
            return RedirectToAction(nameof(Index), new { tab = "templates", templateId });
        }

        [HttpPost]
        public async Task<IActionResult> DeleteTemplateStep(int stepId, int templateId)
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
                TempData["SuccessMessage"] = "Adım şablondan çıkarıldı.";
            }
            return RedirectToAction(nameof(Index), new { tab = "templates", templateId });
        }

        [HttpPost]
        public async Task<IActionResult> SeedSamples()
        {
            int agencyId = await ResolveAgencyIdAsync();
            int added = await _agendaService.SeedSampleTemplatesForAgencyAsync(agencyId);
            TempData["SuccessMessage"] = added > 0
                ? $"{added} adet örnek prosedür şablonu (Beton Dökümü, Grobeton/Demir, Genel Kurul, Kiracı Takibi) şablon kütüphanenize eklendi."
                : "Örnek şablonlar zaten kütüphanenizde mevcut.";
            return RedirectToAction(nameof(Index), new { tab = "templates" });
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
                return RedirectToAction(nameof(Index), new { tab = "agenda" });
            }

            TempData["SuccessMessage"] = $"'{ev.EventTitle}' ({ev.AnchorDate:dd.MM.yyyy}) için {ev.Tasks.Count} otomatik ajanda görevi takvime dizildi.";
            return RedirectToAction(nameof(Index), new { tab = "agenda", module = targetModule ?? "all" });
        }

        [HttpPost]
        public async Task<IActionResult> RescheduleEvent(int eventId, DateTime newAnchorDate, string? module)
        {
            int agencyId = await ResolveAgencyIdAsync();
            var res = await _agendaService.RescheduleEventAnchorAsync(agencyId, eventId, newAnchorDate);
            TempData[res.Success ? "SuccessMessage" : "ErrorMessage"] = res.Message;
            return RedirectToAction(nameof(Index), new { tab = "agenda", module = module ?? "all" });
        }

        [HttpPost]
        public async Task<IActionResult> DeleteEvent(int eventId, string? module)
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
            return RedirectToAction(nameof(Index), new { tab = "agenda", module = module ?? "all" });
        }

        [HttpPost]
        public async Task<IActionResult> UpdateTaskStatus(int taskId, string newStatus, string? resultNote, string? module)
        {
            int agencyId = await ResolveAgencyIdAsync();
            var res = await _agendaService.UpdateTaskStatusAsync(agencyId, taskId, newStatus, resultNote);
            TempData[res.Success ? "SuccessMessage" : "ErrorMessage"] = res.Message;
            return RedirectToAction(nameof(Index), new { tab = "agenda", module = module ?? "all" });
        }
    }
}
