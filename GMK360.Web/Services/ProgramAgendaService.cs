using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using GMK360.Core.Entities.Construction;
using GMK360.Core.Entities.Logistics;
using GMK360.Core.Entities.ProgramAgenda;
using GMK360.Data.Contexts;
using GMK360.Web.Controllers;
using Microsoft.EntityFrameworkCore;

namespace GMK360.Web.Services
{
    public class ProgramAgendaService
    {
        private readonly ApplicationDbContext _context;

        public ProgramAgendaService(ApplicationDbContext context)
        {
            _context = context;
        }

        private async Task<Dictionary<string, ProgramAgendaRoleAssignment>> LoadProjectRoleMapAsync(int agencyId, int? referenceId)
        {
            var list = await _context.ProgramAgendaRoleAssignments
                .AsNoTracking()
                .Where(r => r.AgencyId == agencyId && !r.IsDeleted && (r.ReferenceId == referenceId || r.ReferenceId == null))
                .OrderByDescending(r => r.ReferenceId.HasValue ? 1 : 0)
                .ThenByDescending(r => r.Id)
                .ToListAsync();

            var map = new Dictionary<string, ProgramAgendaRoleAssignment>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in list)
            {
                if (!string.IsNullOrWhiteSpace(r.RoleName) && !map.ContainsKey(r.RoleName.Trim()))
                    map[r.RoleName.Trim()] = r;
            }
            return map;
        }

        public async Task<ProgramAgendaEvent?> CreateEventFromTemplateAsync(
            int agencyId,
            int templateId,
            DateTime anchorDate,
            string? eventTitle,
            string? targetModule,
            int? referenceId,
            string? referenceLabel,
            string? assignedCrewSummary,
            string? weatherNote)
        {
            var template = await _context.ProgramAgendaTemplates
                .Include(t => t.Steps.Where(s => !s.IsDeleted))
                .FirstOrDefaultAsync(t => t.Id == templateId && t.AgencyId == agencyId && !t.IsDeleted);

            if (template == null) return null;

            var roleMap = await LoadProjectRoleMapAsync(agencyId, referenceId);

            var anchorDay = anchorDate.Date;
            var ev = new ProgramAgendaEvent
            {
                AgencyId = agencyId,
                TemplateId = template.Id,
                EventTitle = string.IsNullOrWhiteSpace(eventTitle) ? template.Name : eventTitle.Trim(),
                TargetModule = string.IsNullOrWhiteSpace(targetModule) ? template.ModuleCategory : targetModule.Trim(),
                ReferenceId = referenceId,
                ReferenceLabel = referenceLabel?.Trim(),
                AnchorDate = anchorDay,
                AssignedCrewSummary = assignedCrewSummary?.Trim(),
                WeatherNote = weatherNote?.Trim(),
                Status = "Aktif",
                CreatedAt = DateTime.UtcNow
            };

            var visited = new HashSet<int>();
            await AppendTemplateStepsRecursiveAsync(
                agencyId, ev, template, anchorDay, assignedCrewSummary, roleMap, visited, depth: 0);

            _context.ProgramAgendaEvents.Add(ev);
            await _context.SaveChangesAsync();
            return ev;
        }

        private async Task AppendTemplateStepsRecursiveAsync(
            int agencyId,
            ProgramAgendaEvent ev,
            ProgramAgendaTemplate template,
            DateTime baseDate,
            string? assignedCrewSummary,
            Dictionary<string, ProgramAgendaRoleAssignment> roleMap,
            HashSet<int> visitedTemplateIds,
            int depth)
        {
            if (depth > 2 || !visitedTemplateIds.Add(template.Id))
                return;

            foreach (var step in template.Steps.OrderBy(s => s.OffsetDays).ThenBy(s => s.StepOrder))
            {
                roleMap.TryGetValue((step.DefaultRoleName ?? "").Trim(), out var mappedRole);
                string? resolvedPerson = mappedRole != null ? mappedRole.AssigneeName : assignedCrewSummary?.Trim();
                DateTime stepDueDate = baseDate.AddDays(step.OffsetDays);

                ev.Tasks.Add(new ProgramAgendaTask
                {
                    TemplateStepId = step.Id,
                    Title = depth == 0 ? step.Title : $"↳ {step.Title}",
                    OffsetDays = (int)(stepDueDate.Date - ev.AnchorDate.Date).TotalDays,
                    DueDate = stepDueDate,
                    CategoryName = step.CategoryName,
                    StepType = step.StepType,
                    IsMandatoryGate = step.IsMandatoryGate,
                    AssignedRoleName = step.DefaultRoleName,
                    AssignedPersonOrTeam = resolvedPerson,
                    AssignedTargetType = mappedRole?.AssigneeType,
                    AssignedTargetId = mappedRole?.AssigneeId,
                    RequiredEquipmentOrAsset = step.RequiredEquipmentOrAsset,
                    WeatherConditionRule = step.WeatherConditionRule,
                    RequiresResult = step.RequiresResult,
                    ExpectedResultDays = step.ExpectedResultDays,
                    ScheduledTime = step.ScheduledTime,
                    SortOrder = step.StepOrder,
                    IsOvertime = ComputeIsOvertime(step.ScheduledTime),
                    ReminderMinutesBefore = (step.IsMandatoryGate || step.RequiresResult) ? 1440 : null,
                    TaskNote = string.IsNullOrWhiteSpace(step.Instructions) ? null : step.Instructions.Trim(),
                    Status = "Bekliyor",
                    IsAutoTriggeredByRule = depth > 0,
                    CreatedAt = DateTime.UtcNow
                });

                if (step.LinkedSubTemplateId.HasValue && step.LinkedSubTemplateId.Value > 0 && !visitedTemplateIds.Contains(step.LinkedSubTemplateId.Value))
                {
                    var subTpl = await _context.ProgramAgendaTemplates
                        .Include(t => t.Steps.Where(s => !s.IsDeleted))
                        .FirstOrDefaultAsync(t => t.Id == step.LinkedSubTemplateId.Value && t.AgencyId == agencyId && !t.IsDeleted);
                    if (subTpl != null)
                    {
                        await AppendTemplateStepsRecursiveAsync(
                            agencyId, ev, subTpl, stepDueDate, assignedCrewSummary, roleMap, visitedTemplateIds, depth + 1);
                    }
                }
            }
        }

        private static string? NormalizeTime(string? scheduledTime)
        {
            if (string.IsNullOrWhiteSpace(scheduledTime)) return null;
            string s = scheduledTime.Trim();
            if (TimeSpan.TryParse(s, out var ts))
                return $"{ts.Hours:00}:{ts.Minutes:00}";
            return s.Length <= 10 ? s : s.Substring(0, 10);
        }

        private static bool ComputeIsOvertime(string? scheduledTime)
        {
            if (string.IsNullOrWhiteSpace(scheduledTime)) return false;
            if (TimeSpan.TryParse(scheduledTime.Trim(), out var ts))
            {
                return ts.Hours >= 19 || ts.Hours < 7;
            }
            return false;
        }

        public async Task<(bool Success, string Message)> RescheduleEventAnchorAsync(int agencyId, int eventId, DateTime newAnchorDate)
        {
            var ev = await _context.ProgramAgendaEvents
                .Include(e => e.Tasks.Where(t => !t.IsDeleted))
                .FirstOrDefaultAsync(e => e.Id == eventId && e.AgencyId == agencyId && !e.IsDeleted);

            if (ev == null) return (false, "Olay bulunamadı.");

            var oldDate = ev.AnchorDate.Date;
            var targetDate = newAnchorDate.Date;
            int deltaDays = (int)(targetDate - oldDate).TotalDays;
            if (deltaDays == 0) return (true, "Tarih değişmedi.");

            ev.AnchorDate = targetDate;
            ev.UpdatedAt = DateTime.UtcNow;

            int shiftedCount = 0;
            int completedWarnCount = 0;

            foreach (var task in ev.Tasks)
            {
                if (task.Status == "Bekliyor" || task.Status == "Ertelendi")
                {
                    task.DueDate = task.IsAutoTriggeredByRule
                        ? task.DueDate.AddDays(deltaDays)
                        : targetDate.AddDays(task.OffsetDays);
                    task.UpdatedAt = DateTime.UtcNow;
                    shiftedCount++;
                }
                else
                {
                    string warn = $"[Ana tarih {oldDate:dd.MM} -> {targetDate:dd.MM} değişti; yeniden teyit edin]";
                    if (string.IsNullOrWhiteSpace(task.ResultNote))
                        task.ResultNote = warn;
                    else if (!task.ResultNote.Contains("Ana tarih"))
                        task.ResultNote = $"{warn} {task.ResultNote}";
                    task.UpdatedAt = DateTime.UtcNow;
                    completedWarnCount++;
                }
            }

            await _context.SaveChangesAsync();
            return (true, $"T-0 tarihi {targetDate:dd.MM.yyyy} olarak güncellendi ({shiftedCount} bekleyen görev kaydırıldı, {completedWarnCount} tamamlanmış adıma yeniden teyit uyarısı eklendi).");
        }

        public async Task<(bool Success, string Message, List<ProgramAgendaTask> TriggeredTasks)> UpdateTaskStatusAsync(
            int agencyId,
            int taskId,
            string newStatus,
            string? resultNote)
        {
            return await CompleteTaskWithEvidenceAsync(
                agencyId, taskId, newStatus, resultNote,
                beforePhotoPath: null, afterPhotoPath: null,
                costAmount: null, costType: null, paymentRecipient: null);
        }

        public async Task<(bool Success, string Message, List<ProgramAgendaTask> TriggeredTasks)> CompleteTaskWithEvidenceAsync(
            int agencyId,
            int taskId,
            string newStatus,
            string? resultNote,
            string? beforePhotoPath,
            string? afterPhotoPath,
            decimal? costAmount,
            string? costType,
            string? paymentRecipient,
            decimal? rentalDurationValue = null,
            decimal? rentalUnitRate = null,
            int? workerCount = null)
        {
            var triggered = new List<ProgramAgendaTask>();

            var task = await _context.ProgramAgendaTasks
                .Include(t => t.Event)
                .FirstOrDefaultAsync(t => t.Id == taskId && !t.IsDeleted && t.Event.AgencyId == agencyId && !t.Event.IsDeleted);

            if (task == null) return (false, "Görev bulunamadı.", triggered);

            task.Status = newStatus;
            if (resultNote != null) task.ResultNote = resultNote.Trim();
            if (!string.IsNullOrWhiteSpace(beforePhotoPath)) task.BeforePhotoPath = beforePhotoPath;
            if (!string.IsNullOrWhiteSpace(afterPhotoPath)) task.AfterPhotoPath = afterPhotoPath;
            if (workerCount.HasValue && workerCount.Value > 0) task.WorkerCount = workerCount.Value;

            if (rentalDurationValue.HasValue && rentalDurationValue.Value > 0)
                task.RentalDurationValue = rentalDurationValue.Value;
            if (rentalUnitRate.HasValue && rentalUnitRate.Value > 0)
                task.RentalUnitRate = rentalUnitRate.Value;

            if ((!costAmount.HasValue || costAmount.Value <= 0) && task.RentalDurationValue.HasValue && task.RentalUnitRate.HasValue && task.RentalUnitRate.Value > 0)
            {
                costAmount = Math.Round(task.RentalDurationValue.Value * task.RentalUnitRate.Value, 2);
            }

            if (costAmount.HasValue && costAmount.Value > 0)
            {
                task.CostAmount = costAmount.Value;
                task.CostType = string.IsNullOrWhiteSpace(costType) ? (task.CostType ?? "ProjeKasasi") : costType.Trim();
                if (!string.IsNullOrWhiteSpace(paymentRecipient)) task.PaymentRecipient = paymentRecipient.Trim();
                else if (string.IsNullOrWhiteSpace(task.PaymentRecipient) && !string.IsNullOrWhiteSpace(task.SupplierCompanyName))
                    task.PaymentRecipient = task.SupplierCompanyName;

                bool isOrderOnly = task.CostType == "OdemeTalimati";
                task.PaymentStatus = isOrderOnly ? "OnayBekliyor" : "Odendi";

                if (!isOrderOnly && !task.LinkedExpenseId.HasValue)
                {
                    await SyncTaskCostToFinanceAndGarageAsync(agencyId, task, task.Event.ReferenceId, task.Event.ReferenceLabel, afterPhotoPath);
                }
            }

            bool isClosed = newStatus == "Tamamlandi" || newStatus == "Olumlu" || newStatus == "Olumsuz" || newStatus == "MazeretleGecildi";
            if (isClosed)
            {
                var now = DateTime.UtcNow;
                task.CompletedAt = now;
                if (task.StartedAt.HasValue && !task.DurationMinutes.HasValue)
                {
                    task.DurationMinutes = Math.Max(1, (int)Math.Round((now - task.StartedAt.Value).TotalMinutes));
                }
                if (task.DispatchStatus == "Uzadi" || task.DispatchStatus == "Gelemeyecek" || task.DispatchStatus == "Atandi")
                {
                    task.DispatchStatus = "KabulEdildi";
                }
            }
            else
            {
                task.CompletedAt = null;
            }
            task.UpdatedAt = DateTime.UtcNow;

            // Karar & Dallanma Motoru: Olumlu / Olumsuz / Gecikti kurallarını çalıştır
            if (task.TemplateStepId.HasValue && (newStatus == "Olumsuz" || newStatus == "Olumlu" || newStatus == "Ertelendi"))
            {
                string outcomeKey = newStatus == "Ertelendi" ? "Gecikti" : newStatus;
                var rules = await _context.ProgramAgendaStepRules
                    .Where(r => r.TemplateStepId == task.TemplateStepId.Value && !r.IsDeleted && r.TriggerOutcome == outcomeKey)
                    .ToListAsync();

                foreach (var rule in rules)
                {
                    var due = DateTime.Today.AddDays(rule.ActionOffsetDays);
                    string prefix = rule.ActionType == "SonrakiAdimiDurdur"
                        ? "⛔ [DURDURMA / KİLİT] "
                        : (rule.ActionType == "KritikUyari" ? "🚨 [KRİTİK UYARI] " : "⚡ [OTOMATİK TAKİP] ");

                    var autoTask = new ProgramAgendaTask
                    {
                        EventId = task.EventId,
                        TemplateStepId = null,
                        Title = $"{prefix}{rule.ActionTitle}",
                        OffsetDays = (int)(due - task.Event.AnchorDate.Date).TotalDays,
                        DueDate = due,
                        CategoryName = rule.ActionType == "SonrakiAdimiDurdur" ? "ISG" : task.CategoryName,
                        StepType = rule.ActionType == "SonrakiAdimiDurdur" ? "Kontrol" : "Gorev",
                        IsMandatoryGate = rule.ActionType == "SonrakiAdimiDurdur",
                        AssignedRoleName = rule.TargetRoleName,
                        AssignedPersonOrTeam = task.Event.AssignedCrewSummary,
                        ResultNote = $"Tetikleyen: '{task.Title}' -> {newStatus}. {rule.ActionNotes}",
                        Status = "Bekliyor",
                        DispatchStatus = "Atandi",
                        RootCauseCategory = task.RootCauseCategory ?? "ProsedurKurali",
                        IsAutoTriggeredByRule = true,
                        CreatedAt = DateTime.UtcNow
                    };
                    _context.ProgramAgendaTasks.Add(autoTask);
                    triggered.Add(autoTask);
                }
            }

            await _context.SaveChangesAsync();

            var siblingStatuses = await _context.ProgramAgendaTasks
                .Where(t => t.EventId == task.EventId && !t.IsDeleted)
                .Select(t => t.Status)
                .ToListAsync();

            if (siblingStatuses.Any() && siblingStatuses.All(s => s == "Tamamlandi" || s == "Olumlu" || s == "MazeretleGecildi"))
            {
                task.Event.Status = "Tamamlandi";
                task.Event.UpdatedAt = DateTime.UtcNow;
                await _context.SaveChangesAsync();

                // Önceki aşama tamamen bittiyse (ör. Yıkım Hazırlık -> Çevre Kapanması), Şefin Ajandasına Tarihsiz Başlatma Görevi bırak
                if (task.Event.TemplateId.HasValue)
                {
                    var curTpl = await _context.ProgramAgendaTemplates
                        .AsNoTracking()
                        .FirstOrDefaultAsync(t => t.Id == task.Event.TemplateId.Value && !t.IsDeleted);
                    if (curTpl?.NextTemplateId != null)
                    {
                        var nextTpl = await _context.ProgramAgendaTemplates
                            .AsNoTracking()
                            .FirstOrDefaultAsync(t => t.Id == curTpl.NextTemplateId.Value && !t.IsDeleted);
                        if (nextTpl != null)
                        {
                            string cleanNext = nextTpl.Name.Split('(')[0].Trim();
                            await CreateUnscheduledHandoffTaskAsync(
                                agencyId,
                                $"Hazır: {cleanNext} (Tarih belirle ve başlat)",
                                task.Event.ReferenceId,
                                task.Event.ReferenceLabel,
                                "Şantiye Şefi",
                                $"\"{task.Event.EventTitle}\" tamamlandı. Müsait günü seçip \"{cleanNext}\" sürecini başlatabilirsiniz.",
                                $"Önceki Aşama: {task.Event.EventTitle}",
                                nextTpl.Name,
                                nextTpl.Id);
                        }
                    }
                }
            }
            else if (task.Event.Status == "Tamamlandi")
            {
                task.Event.Status = "Aktif";
                task.Event.UpdatedAt = DateTime.UtcNow;
                await _context.SaveChangesAsync();
            }

            // Tekil (şablonsuz) bir görev tamamlandıysa ve başlığı bir akış istasyonuysa sıradaki işi Tarihsiz kutusuna düşür
            if (isClosed && !task.Event.TemplateId.HasValue)
            {
                string lowTitle = (task.Title ?? "").ToLowerInvariant();
                string? nextStationKeyword = null;
                if (lowTitle.Contains("yıkım hazırlık") || lowTitle.Contains("yikim hazirlik"))
                    nextStationKeyword = "Çevre Kapanması";
                else if (lowTitle.Contains("çevre kapan") || lowTitle.Contains("cevre kapan"))
                    nextStationKeyword = "Yıkıma Başlanacak";
                else if (lowTitle.Contains("yıkıma başlanacak") || lowTitle.Contains("yikima baslanacak"))
                    nextStationKeyword = "Hafriyat, İksa & Zemin";
                else if (lowTitle.Contains("hafriyat") || lowTitle.Contains("iksa"))
                    nextStationKeyword = "Temel, Topraklama & Subasman";
                else if (lowTitle.Contains("kalıp") || lowTitle.Contains("kalip"))
                    nextStationKeyword = "Demir İşçiliği";
                else if (lowTitle.Contains("demir"))
                    nextStationKeyword = "Beton Dökümü";

                if (!string.IsNullOrWhiteSpace(nextStationKeyword))
                {
                    await CreateUnscheduledHandoffTaskAsync(
                        agencyId,
                        $"Hazır: {nextStationKeyword}'na Başlayabilirsin",
                        task.Event.ReferenceId,
                        task.Event.ReferenceLabel,
                        "Şantiye Şefi",
                        $"\"{task.Title}\" tamamlandı olarak işaretlendi. Müsait tarihi seçip sıradaki aşamayı başlatabilirsiniz.",
                        $"Tamamlanan: {task.Title}",
                        nextStationKeyword);
                }
            }

            string durText = task.DurationMinutes.HasValue ? $" (Süre: {task.DurationMinutes.Value} dk)" : "";
            string msg = triggered.Count > 0
                ? $"Durum '{newStatus}' olarak güncellendi{durText} ve kural gereği {triggered.Count} otomatik takip görevi takvime eklendi."
                : $"Görev durumu '{newStatus}' olarak kaydedildi{durText}.";

            return (true, msg, triggered);
        }

        private static List<string> ExtractStemTokens(string text, System.Globalization.CultureInfo tr)
        {
            var stopWords = new HashSet<string> { "ve", "ile", "için", "yapılacak", "yapilacak", "başlanacak", "baslanacak", "edilecek", "kontrol", "prosedürü", "proseduru", "kapsamlı", "kapsamli" };
            return (text ?? "")
                .ToLower(tr)
                .Split(new[] { ' ', '-', '/', ',', '.', '(', ')', '&', '+' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(w => w.Trim())
                .Where(w => w.Length >= 3 && !stopWords.Contains(w))
                .Select(w => w.Length > 5 ? w.Substring(0, 5) : (w.Length >= 4 ? w.Substring(0, 4) : w))
                .Distinct()
                .ToList();
        }

        private async Task<ProgramAgendaTemplate?> FindMatchingTemplateAsync(int agencyId, string title, string module)
        {
            if (string.IsNullOrWhiteSpace(title)) return null;
            var tr = System.Globalization.CultureInfo.GetCultureInfo("tr-TR");
            string cleanTitle = title.Trim().ToLower(tr);
            if (cleanTitle.Length < 4) return null;

            var templates = await _context.ProgramAgendaTemplates
                .Include(t => t.Steps.Where(s => !s.IsDeleted))
                .Where(t => t.AgencyId == agencyId && !t.IsDeleted && t.IsActive)
                .ToListAsync();

            var withSteps = templates.Where(t => t.Steps.Any()).ToList();
            if (!withSteps.Any()) return null;

            var titleStems = ExtractStemTokens(cleanTitle, tr);

            return withSteps
                .Select(t =>
                {
                    string coreName = (t.Name ?? "").Split('(')[0].Trim().ToLower(tr);
                    bool exactMatch = cleanTitle == coreName;
                    bool titleContainsRule = coreName.Length >= 4 && cleanTitle.Contains(coreName);
                    bool ruleContainsTitle = coreName.Length >= 4 && cleanTitle.Length >= 5 && coreName.Contains(cleanTitle);
                    bool moduleMatch = string.Equals(t.ModuleCategory, module, StringComparison.OrdinalIgnoreCase);

                    int score = exactMatch ? 100 : (titleContainsRule ? 70 : (ruleContainsTitle ? 45 : 0));

                    if (score == 0 && titleStems.Any())
                    {
                        var ruleStems = ExtractStemTokens(coreName, tr);
                        int commonStems = titleStems.Count(ts => ruleStems.Any(rs => rs == ts || (rs.Length >= 4 && ts.Length >= 4 && (rs.StartsWith(ts) || ts.StartsWith(rs)))));
                        if (commonStems >= 2)
                            score = 55;
                        else if (commonStems == 1 && titleStems.Any(ts => ts.Length >= 5 && ruleStems.Contains(ts)))
                            score = 35;
                    }

                    if (score > 0 && moduleMatch) score += 20;
                    return new { Template = t, Score = score };
                })
                .Where(x => x.Score > 0)
                .OrderByDescending(x => x.Score)
                .Select(x => x.Template)
                .FirstOrDefault();
        }

        public async Task<(bool MatchedRule, string? MatchedTemplateName, int BackgroundQueuedCount, ProgramAgendaTask MainTask)> CreateCleanDiaryEntryAsync(
            int agencyId,
            DateTime dueDate,
            string title,
            string targetModule,
            int? referenceId,
            string? referenceLabel,
            string? assignedRoleName,
            string? assignedPersonOrTeam,
            string? teamType,
            string? stepType,
            string? rootCauseCategory,
            string? rootCauseNote,
            decimal? costAmount,
            string? costType,
            string? paymentRecipient,
            bool requiresResult,
            bool autoMatchRules,
            int? explicitTemplateId,
            string? scheduledTime = null,
            int sortOrder = 0,
            int? reminderMinutesBefore = null,
            string? assignedTargetType = null,
            int? assignedTargetId = null,
            string? taskNote = null,
            string? beforePhotoPath = null,
            bool isUnscheduled = false,
            int? workerCount = null)
        {
            string mod = string.IsNullOrWhiteSpace(targetModule) ? "Santiye" : targetModule.Trim();
            string? cleanTime = isUnscheduled ? null : NormalizeTime(scheduledTime);
            ProgramAgendaTemplate? matchedTpl = null;

            if (explicitTemplateId.HasValue && explicitTemplateId.Value > 0)
            {
                matchedTpl = await _context.ProgramAgendaTemplates
                    .Include(t => t.Steps.Where(s => !s.IsDeleted))
                    .FirstOrDefaultAsync(t => t.Id == explicitTemplateId.Value && t.AgencyId == agencyId && !t.IsDeleted);
            }
            else if (autoMatchRules)
            {
                matchedTpl = await FindMatchingTemplateAsync(agencyId, title, mod);
            }

            if (!isUnscheduled && matchedTpl != null && matchedTpl.Steps.Any())
            {
                var ev = await CreateEventFromTemplateAsync(
                    agencyId,
                    matchedTpl.Id,
                    dueDate.Date,
                    title.Trim(),
                    mod,
                    referenceId,
                    referenceLabel,
                    assignedPersonOrTeam,
                    null);

                if (ev != null)
                {
                    string normalizedCostType = string.IsNullOrWhiteSpace(costType) ? "Yok" : costType.Trim();
                    decimal? cleanCost = (costAmount.HasValue && costAmount.Value > 0) ? costAmount.Value : null;
                    bool isPaidDirect = normalizedCostType == "SahaKasasi" || normalizedCostType == "ProjeKasasi" || normalizedCostType == "SirketKasasi" || normalizedCostType == "Banka";
                    string? paymentStatus = cleanCost.HasValue
                        ? (normalizedCostType == "OdemeTalimati" ? "OnayBekliyor" : (isPaidDirect ? "Odendi" : "Bekliyor"))
                        : null;

                    var mainTask = ev.Tasks.FirstOrDefault(t => t.OffsetDays == 0);
                    if (mainTask == null)
                    {
                        mainTask = new ProgramAgendaTask
                        {
                            EventId = ev.Id,
                            Title = title.Trim(),
                            OffsetDays = 0,
                            DueDate = dueDate.Date,
                            CategoryName = "Operasyon",
                            StepType = string.IsNullOrWhiteSpace(stepType) ? "Gorev" : stepType.Trim(),
                            AssignedRoleName = string.IsNullOrWhiteSpace(assignedRoleName) ? "Şantiye Şefi" : assignedRoleName.Trim(),
                            AssignedPersonOrTeam = assignedPersonOrTeam?.Trim(),
                            TeamType = string.IsNullOrWhiteSpace(teamType) ? "KendiEkibimiz" : teamType.Trim(),
                            DispatchStatus = string.IsNullOrWhiteSpace(assignedPersonOrTeam) ? "Atanmadi" : "Atandi",
                            ScheduledTime = cleanTime,
                            SortOrder = sortOrder > 0 ? sortOrder : 1,
                            IsOvertime = ComputeIsOvertime(cleanTime),
                            Status = "Bekliyor",
                            CreatedAt = DateTime.UtcNow
                        };
                        _context.ProgramAgendaTasks.Add(mainTask);
                    }

                    if (!string.IsNullOrWhiteSpace(cleanTime))
                    {
                        mainTask.ScheduledTime = cleanTime;
                        mainTask.IsOvertime = ComputeIsOvertime(cleanTime);
                    }
                    if (sortOrder > 0) mainTask.SortOrder = sortOrder;
                    if (!string.IsNullOrWhiteSpace(assignedPersonOrTeam))
                    {
                        mainTask.AssignedPersonOrTeam = assignedPersonOrTeam.Trim();
                        mainTask.DispatchStatus = "Atandi";
                    }
                    if (!string.IsNullOrWhiteSpace(assignedTargetType)) mainTask.AssignedTargetType = assignedTargetType.Trim();
                    if (assignedTargetId.HasValue) mainTask.AssignedTargetId = assignedTargetId.Value;
                    if (reminderMinutesBefore.HasValue) mainTask.ReminderMinutesBefore = reminderMinutesBefore.Value;
                    if (!string.IsNullOrWhiteSpace(taskNote))
                    {
                        mainTask.TaskNote = string.IsNullOrWhiteSpace(mainTask.TaskNote)
                            ? taskNote.Trim()
                            : $"{mainTask.TaskNote}\n{taskNote.Trim()}";
                    }
                    if (!string.IsNullOrWhiteSpace(beforePhotoPath)) mainTask.BeforePhotoPath = beforePhotoPath;
                    if (!string.IsNullOrWhiteSpace(teamType)) mainTask.TeamType = teamType.Trim();
                    if (!string.IsNullOrWhiteSpace(rootCauseCategory) && rootCauseCategory != "NormalPlan")
                        mainTask.RootCauseCategory = rootCauseCategory.Trim();
                    if (!string.IsNullOrWhiteSpace(rootCauseNote)) mainTask.RootCauseNote = rootCauseNote.Trim();
                    if (cleanCost.HasValue)
                    {
                        mainTask.CostAmount = cleanCost;
                        mainTask.CostType = normalizedCostType;
                        mainTask.PaymentRecipient = paymentRecipient?.Trim();
                        mainTask.PaymentStatus = paymentStatus;
                    }
                    if (workerCount.HasValue && workerCount.Value > 0) mainTask.WorkerCount = workerCount.Value;

                    await _context.SaveChangesAsync();
                    int backgroundCount = ev.Tasks.Count(t => t.Id != mainTask.Id);
                    return (true, matchedTpl.Name, backgroundCount, mainTask);
                }
            }

            var adhocTask = await CreateAdHocTaskAsync(
                agencyId, dueDate, title, mod, referenceId, referenceLabel,
                assignedRoleName, assignedPersonOrTeam, teamType, stepType,
                rootCauseCategory, rootCauseNote, costAmount, costType, paymentRecipient, requiresResult,
                cleanTime, sortOrder, reminderMinutesBefore, assignedTargetType, assignedTargetId, taskNote, beforePhotoPath,
                isUnscheduled, isUnscheduled ? matchedTpl?.Id : null, null, workerCount);

            return (false, null, 0, adhocTask);
        }

        public async Task<ProgramAgendaTask> CreateAdHocTaskAsync(
            int agencyId,
            DateTime dueDate,
            string title,
            string targetModule,
            int? referenceId,
            string? referenceLabel,
            string? assignedRoleName,
            string? assignedPersonOrTeam,
            string? teamType,
            string? stepType,
            string? rootCauseCategory,
            string? rootCauseNote,
            decimal? costAmount,
            string? costType,
            string? paymentRecipient,
            bool requiresResult,
            string? scheduledTime,
            int sortOrder,
            int? reminderMinutesBefore,
            string? assignedTargetType,
            int? assignedTargetId,
            string? taskNote = null,
            string? beforePhotoPath = null,
            bool isUnscheduled = false,
            int? pendingTemplateId = null,
            string? handoffSource = null,
            int? workerCount = null)
        {
            string mod = string.IsNullOrWhiteSpace(targetModule) ? "Santiye" : targetModule.Trim();
            var targetDay = dueDate.Date;
            string? cleanTime = NormalizeTime(scheduledTime);

            // Aynı gün & saatte birden çok kişiye iş atanırsa sıra otomatik artar (#1, #2, #3...)
            int nextOrder = sortOrder;
            if (nextOrder <= 0)
            {
                int maxExisting = await _context.ProgramAgendaTasks
                    .Where(t => !t.IsDeleted && t.Event.AgencyId == agencyId && t.DueDate.Date == targetDay)
                    .Select(t => (int?)t.SortOrder)
                    .MaxAsync() ?? 0;
                nextOrder = maxExisting + 1;
            }

            // Aynı modül ve proje (ReferenceId) için açık bir şablonsuz defter konteyneri bul veya oluştur
            var container = await _context.ProgramAgendaEvents
                .FirstOrDefaultAsync(e =>
                    e.AgencyId == agencyId &&
                    !e.IsDeleted &&
                    e.IsAdHoc &&
                    e.TargetModule == mod &&
                    e.ReferenceId == referenceId);

            if (container == null)
            {
                container = new ProgramAgendaEvent
                {
                    AgencyId = agencyId,
                    TemplateId = null,
                    IsAdHoc = true,
                    EventTitle = string.IsNullOrWhiteSpace(referenceLabel)
                        ? "Günlük Hızlı İşler, Arıza & Masraf Defteri"
                        : $"{referenceLabel.Trim()} — Günlük Saha & Masraf Defteri",
                    TargetModule = mod,
                    ReferenceId = referenceId,
                    ReferenceLabel = referenceLabel?.Trim(),
                    AnchorDate = targetDay,
                    Status = "Aktif",
                    CreatedAt = DateTime.UtcNow
                };
                _context.ProgramAgendaEvents.Add(container);
                await _context.SaveChangesAsync();
            }
            else if (container.Status == "Tamamlandi")
            {
                container.Status = "Aktif";
                container.UpdatedAt = DateTime.UtcNow;
            }

            string normalizedCostType = string.IsNullOrWhiteSpace(costType) ? "Yok" : costType.Trim();
            decimal? cleanCost = (costAmount.HasValue && costAmount.Value > 0) ? costAmount.Value : null;
            bool isPaidDirect = normalizedCostType == "SahaKasasi" || normalizedCostType == "ProjeKasasi" || normalizedCostType == "SirketKasasi" || normalizedCostType == "Banka";
            string? paymentStatus = cleanCost.HasValue
                ? (normalizedCostType == "OdemeTalimati" ? "OnayBekliyor" : (isPaidDirect ? "Odendi" : "Bekliyor"))
                : null;

            var tk = new ProgramAgendaTask
            {
                EventId = container.Id,
                TemplateStepId = null,
                Title = title.Trim(),
                OffsetDays = 0,
                DueDate = targetDay,
                CategoryName = (!string.IsNullOrWhiteSpace(rootCauseCategory) && rootCauseCategory != "NormalPlan") ? "AraIsAriza" : "Operasyon",
                StepType = string.IsNullOrWhiteSpace(stepType) ? "Gorev" : stepType.Trim(),
                IsMandatoryGate = false,
                AssignedRoleName = string.IsNullOrWhiteSpace(assignedRoleName) ? "Saha Personeli" : assignedRoleName.Trim(),
                AssignedPersonOrTeam = assignedPersonOrTeam?.Trim(),
                TeamType = string.IsNullOrWhiteSpace(teamType) ? "KendiEkibimiz" : teamType.Trim(),
                DispatchStatus = string.IsNullOrWhiteSpace(assignedPersonOrTeam) && string.IsNullOrWhiteSpace(assignedRoleName) ? "Atanmadi" : "Atandi",
                RootCauseCategory = string.IsNullOrWhiteSpace(rootCauseCategory) ? "NormalPlan" : rootCauseCategory.Trim(),
                RootCauseNote = rootCauseNote?.Trim(),
                BeforePhotoPath = beforePhotoPath,
                CostAmount = cleanCost,
                CostType = cleanCost.HasValue ? normalizedCostType : null,
                PaymentRecipient = cleanCost.HasValue ? paymentRecipient?.Trim() : null,
                PaymentStatus = paymentStatus,
                RequiresResult = requiresResult,
                ScheduledTime = cleanTime,
                SortOrder = nextOrder,
                IsOvertime = ComputeIsOvertime(cleanTime),
                ReminderMinutesBefore = reminderMinutesBefore,
                AssignedTargetType = assignedTargetType?.Trim(),
                AssignedTargetId = assignedTargetId,
                TaskNote = taskNote?.Trim(),
                IsUnscheduled = isUnscheduled,
                PendingTemplateId = pendingTemplateId,
                HandoffSource = string.IsNullOrWhiteSpace(handoffSource) ? null : handoffSource.Trim(),
                WorkerCount = (workerCount.HasValue && workerCount.Value > 0) ? workerCount.Value : null,
                Status = "Bekliyor",
                IsAutoTriggeredByRule = false,
                CreatedAt = DateTime.UtcNow
            };

            _context.ProgramAgendaTasks.Add(tk);
            await _context.SaveChangesAsync();
            return tk;
        }

        public async Task<(bool Success, string Message)> UpdateTaskDispatchAsync(
            int agencyId,
            int taskId,
            string dispatchAction,
            string? note,
            string? reassignPerson,
            DateTime? rolloverDate,
            string? beforePhotoPath)
        {
            var task = await _context.ProgramAgendaTasks
                .Include(t => t.Event)
                .FirstOrDefaultAsync(t => t.Id == taskId && !t.IsDeleted && t.Event.AgencyId == agencyId && !t.Event.IsDeleted);

            if (task == null) return (false, "Görev bulunamadı.");

            string act = (dispatchAction ?? "").Trim();
            string cleanNote = note?.Trim() ?? "";

            if (act == "Kabul")
            {
                task.DispatchStatus = "KabulEdildi";
                if (!string.IsNullOrWhiteSpace(cleanNote)) task.DispatchNote = cleanNote;
                task.UpdatedAt = DateTime.UtcNow;
                await _context.SaveChangesAsync();
                return (true, $"'{task.Title}' görevini gördüğünüz ve başlayacağınız kaydedildi.");
            }
            if (act == "Gelemeyecek")
            {
                task.DispatchStatus = "Gelemeyecek";
                task.DispatchNote = string.IsNullOrWhiteSpace(cleanNote) ? "Personel mazeret bildirdi" : cleanNote;
                task.UpdatedAt = DateTime.UtcNow;
                await _context.SaveChangesAsync();
                return (true, $"Erken uyarı kaydedildi: Şantiye şefinin ekranına kırmızı 'Gelemeyecek' uyarısı düştü.");
            }
            if (act == "Basla")
            {
                task.StartedAt ??= DateTime.UtcNow;
                task.DispatchStatus = "KabulEdildi";
                if (!string.IsNullOrWhiteSpace(beforePhotoPath)) task.BeforePhotoPath = beforePhotoPath;
                if (!string.IsNullOrWhiteSpace(cleanNote)) task.DispatchNote = cleanNote;
                task.UpdatedAt = DateTime.UtcNow;
                await _context.SaveChangesAsync();
                return (true, $"'{task.Title}' başlatıldı (Başlangıç saati kaydedildi).");
            }
            if (act == "Uzadi")
            {
                task.DispatchStatus = "Uzadi";
                task.IsOvertime = true;
                task.DispatchNote = string.IsNullOrWhiteSpace(cleanNote) ? "Mesai saatinde tamamlanamadı / mesaiye uzadı" : cleanNote;
                task.UpdatedAt = DateTime.UtcNow;
                await _context.SaveChangesAsync();
                return (true, $"İş 'Mesaiye Uzadı' olarak işaretlendi. Mesai dilimine alındı veya yarına devredebilirsiniz.");
            }
            if (act == "YenidenAta")
            {
                if (string.IsNullOrWhiteSpace(reassignPerson))
                    return (false, "Lütfen yeni atanacak kişi/ekip adını yazın.");
                task.AssignedPersonOrTeam = reassignPerson.Trim();
                task.DispatchStatus = "Atandi";
                task.DispatchNote = $"[Yeni atama -> {task.AssignedPersonOrTeam}] {cleanNote}".Trim();
                task.UpdatedAt = DateTime.UtcNow;
                await _context.SaveChangesAsync();
                return (true, $"Görev '{task.AssignedPersonOrTeam}' kişisine/ekibine devredildi.");
            }
            if (act == "ErtesiGuneDevret")
            {
                var nextDay = (rolloverDate ?? task.DueDate.AddDays(1)).Date;
                if (nextDay <= task.DueDate.Date) nextDay = task.DueDate.Date.AddDays(1);
                task.DueDate = nextDay;
                task.CarryOverCount += 1;
                task.DispatchStatus = "Atandi";
                task.Status = "Bekliyor";
                task.DispatchNote = $"[Dünden Devreden ({task.CarryOverCount}. gün)] {cleanNote}".Trim();
                task.UpdatedAt = DateTime.UtcNow;
                await _context.SaveChangesAsync();
                return (true, $"Görev {nextDay:dd.MM.yyyy} tarihine 'Dünden Devreden ({task.CarryOverCount}. gün)' olarak aktarıldı.");
            }

            return (false, "Geçersiz işlem.");
        }

        public async Task<(bool Success, string Message)> UpdatePaymentStatusAsync(int agencyId, int taskId, string paymentStatus, string? costType = null)
        {
            var task = await _context.ProgramAgendaTasks
                .Include(t => t.Event)
                .FirstOrDefaultAsync(t => t.Id == taskId && !t.IsDeleted && t.Event.AgencyId == agencyId && !t.Event.IsDeleted);

            if (task == null) return (false, "Görev bulunamadı.");
            if (!string.IsNullOrWhiteSpace(costType)) task.CostType = costType.Trim();
            task.PaymentStatus = string.IsNullOrWhiteSpace(paymentStatus) ? "Odendi" : paymentStatus.Trim();
            task.UpdatedAt = DateTime.UtcNow;

            if (task.PaymentStatus == "Odendi" && task.CostAmount.HasValue && task.CostAmount.Value > 0 && !task.LinkedExpenseId.HasValue)
            {
                await SyncTaskCostToFinanceAndGarageAsync(agencyId, task, task.Event.ReferenceId, task.Event.ReferenceLabel, null);
            }

            await _context.SaveChangesAsync();
            return (true, $"Ödeme durumu güncellendi ({ResolveKasaDisplay(task.CostType)}).");
        }

        private static string ResolveKasaDisplay(string? costType) => (costType ?? "").Trim() switch
        {
            "ProjeKasasi" => "Proje Kasası",
            "SirketKasasi" => "Şirket Kasası",
            "Banka" => "Banka",
            "SahaKasasi" => "Proje Kasası",
            "OdemeTalimati" => "Ödeme Talimatı",
            _ => "Proje Kasası"
        };

        private static string GetRentalJsonPath(int agencyId)
        {
            var dir = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot", "uploads", "garage");
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            return Path.Combine(dir, $"rental_machinery_{agencyId}.json");
        }

        private static async Task<List<RentalMachineryLogItem>> LoadRentalJsonAsync(int agencyId)
        {
            var path = GetRentalJsonPath(agencyId);
            if (!File.Exists(path)) return new List<RentalMachineryLogItem>();
            try
            {
                var json = await File.ReadAllTextAsync(path);
                return JsonSerializer.Deserialize<List<RentalMachineryLogItem>>(json) ?? new List<RentalMachineryLogItem>();
            }
            catch
            {
                return new List<RentalMachineryLogItem>();
            }
        }

        private static async Task SaveRentalJsonAsync(int agencyId, List<RentalMachineryLogItem> list)
        {
            var path = GetRentalJsonPath(agencyId);
            var json = JsonSerializer.Serialize(list, new JsonSerializerOptions { WriteIndented = true });
            await File.WriteAllTextAsync(path, json);
        }

        private async Task SyncTaskCostToFinanceAndGarageAsync(int agencyId, ProgramAgendaTask task, int? referenceId, string? referenceLabel, string? photoPath)
        {
            if (!task.CostAmount.HasValue || task.CostAmount.Value <= 0) return;

            string kasaLabel = ResolveKasaDisplay(task.CostType);
            string recipient = !string.IsNullOrWhiteSpace(task.PaymentRecipient)
                ? task.PaymentRecipient!
                : (!string.IsNullOrWhiteSpace(task.SupplierCompanyName) ? task.SupplierCompanyName! : (task.AssignedPersonOrTeam ?? "Saha Ödemesi"));

            if (!task.LinkedExpenseId.HasValue)
            {
                var exp = new ConstructionProjectExpense
                {
                    AgencyId = agencyId,
                    ProjectId = referenceId,
                    PhotoPath = photoPath ?? task.AfterPhotoPath,
                    ExpenseType = task.OperationMode == "AracKiralama"
                        ? ConstructionExpenseType.SantiyeKurulum
                        : (task.Title.ToLowerInvariant().Contains("temiz") ? ConstructionExpenseType.Temizlik : ConstructionExpenseType.Diger),
                    Title = task.Title,
                    Description = $"{(!string.IsNullOrWhiteSpace(task.VehiclePlate) ? $"[Plaka: {task.VehiclePlate}] " : "")}Şantiye Ajandasından işlendi ({task.DueDate:dd.MM.yyyy}). {task.ResultNote}",
                    Amount = task.CostAmount.Value,
                    AmountExcludingVat = task.CostAmount.Value,
                    VatRate = 0,
                    VatAmount = 0,
                    ExpenseDate = task.DueDate,
                    IsPaid = true,
                    PaymentSource = kasaLabel,
                    PayeeOrSupplier = recipient,
                    SiteDiaryNote = task.TaskNote,
                    CreatedAt = DateTime.UtcNow
                };
                _context.ConstructionProjectExpenses.Add(exp);
                await _context.SaveChangesAsync();
                task.LinkedExpenseId = exp.Id;
            }

            if (!string.IsNullOrWhiteSpace(task.LinkedRentalLogId))
            {
                var logs = await LoadRentalJsonAsync(agencyId);
                var rItem = logs.FirstOrDefault(x => x.Id == task.LinkedRentalLogId);
                if (rItem != null)
                {
                    if (task.RentalDurationValue.HasValue && task.RentalDurationValue.Value > 0)
                        rItem.DurationValue = task.RentalDurationValue.Value;
                    if (task.RentalUnitRate.HasValue && task.RentalUnitRate.Value > 0)
                        rItem.UnitRate = task.RentalUnitRate.Value;
                    rItem.TotalAmount = task.CostAmount.Value;
                    rItem.PaymentSource = kasaLabel;
                    if (!string.IsNullOrWhiteSpace(photoPath)) rItem.ReceiptPhotoPath = photoPath;
                    await SaveRentalJsonAsync(agencyId, logs);
                }
            }

            if (task.LinkedTimesheetId.HasValue)
            {
                var ts = await _context.DailyTimesheets.FirstOrDefaultAsync(x => x.Id == task.LinkedTimesheetId.Value && !x.IsDeleted);
                if (ts != null)
                {
                    ts.AdvancePayment = task.CostAmount.Value;
                    ts.AttendanceStatus = "Tam Gün";
                    ts.UpdatedAt = DateTime.UtcNow;
                }
            }
        }

        public async Task<AgendaGarageCatalogDto> GetGarageVehicleCatalogAsync(int agencyId)
        {
            var dto = new AgendaGarageCatalogDto();

            var own = await _context.CompanyVehicles
                .AsNoTracking()
                .Where(v => v.AgencyId == agencyId && !v.IsDeleted && v.Status != "Pasif")
                .OrderBy(v => v.VehicleType)
                .ThenBy(v => v.PlateNumber)
                .ToListAsync();

            foreach (var v in own)
            {
                dto.OwnVehicles.Add(new OwnVehicleOptionDto
                {
                    VehicleId = v.Id,
                    PlateNumber = v.PlateNumber ?? "",
                    VehicleType = v.VehicleType ?? "İş Makinesi",
                    BrandModel = v.BrandModel,
                    CurrentHours = v.CurrentWorkingHours
                });
            }

            var rentals = await LoadRentalJsonAsync(agencyId);
            var distinctRentals = rentals
                .OrderByDescending(r => r.RentalDate)
                .ThenByDescending(r => r.CreatedAt)
                .GroupBy(r => $"{(r.PlateNumber ?? "").Trim().ToUpperInvariant()}|{(r.SupplierOrOperator ?? "").Trim().ToLowerInvariant()}|{(r.MachineCategory ?? "").Trim().ToLowerInvariant()}")
                .Select(g => g.First())
                .Take(25)
                .ToList();

            foreach (var r in distinctRentals)
            {
                dto.PastRentals.Add(new PastRentalOptionDto
                {
                    LogId = r.Id,
                    MachineCategory = r.MachineCategory,
                    SupplierOrOperator = r.SupplierOrOperator,
                    PlateNumber = r.PlateNumber,
                    SupplierPhone = r.SupplierPhone,
                    DurationType = string.IsNullOrWhiteSpace(r.DurationType) ? "Saat" : r.DurationType,
                    UnitRate = r.UnitRate,
                    LastRentalDate = r.RentalDate
                });
            }

            return dto;
        }

        public async Task<(bool Success, string Message, ProgramAgendaTask? MainTask)> ScheduleVehicleOperationAsync(
            int agencyId,
            DateTime workDate,
            string? scheduledTime,
            int? referenceId,
            string? referenceLabel,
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
            bool isUnscheduled = false)
        {
            string mod = string.IsNullOrWhiteSpace(targetModule) ? "Santiye" : targetModule.Trim();
            string cleanMachine = string.IsNullOrWhiteSpace(machineCategory) ? "Beko Loder / Kepçe" : machineCategory.Trim();
            string cleanPlate = (plateNumber ?? "").Trim().ToUpperInvariant();
            string cleanSupplier = (supplierName ?? "").Trim();
            string cleanUnit = string.IsNullOrWhiteSpace(durationUnit) ? "Saat" : durationUnit.Trim();
            decimal estDur = durationValue > 0 ? durationValue : 1m;
            decimal estTotal = unitRate > 0 ? Math.Round(estDur * unitRate, 2) : 0m;
            string cleanKasa = string.IsNullOrWhiteSpace(costType) ? "ProjeKasasi" : costType.Trim();

            // SENARYO 3: Kayıtlı Firma / Araç Yok -> Kiralanacak Yer Bul
            if (string.Equals(vehicleMode, "find_rental", StringComparison.OrdinalIgnoreCase))
            {
                DateTime searchDay = workDate.Date > DateTime.Today
                    ? DateTime.Today
                    : workDate.Date;

                var searchTask = await CreateAdHocTaskAsync(
                    agencyId,
                    searchDay,
                    $"🔍 Kiralık {cleanMachine} Bul & Fiyat Al",
                    mod,
                    referenceId,
                    referenceLabel,
                    "Satın Alma / Şef",
                    null,
                    "KendiEkibimiz",
                    "Gorev",
                    "NormalPlan",
                    null,
                    null,
                    null,
                    null,
                    false,
                    isUnscheduled ? null : NormalizeTime(scheduledTime),
                    0,
                    1440,
                    null,
                    null,
                    $"Hedef çalışma günü: {(isUnscheduled ? "Tarihsiz" : workDate.ToString("dd.MM.yyyy"))}. {(string.IsNullOrWhiteSpace(workDescription) ? "" : "İş: " + workDescription.Trim())} — Firma bulununca aşağıdan Plaka & Fiyat bağlayın.",
                    null,
                    isUnscheduled);

                searchTask.OperationMode = "AracBulunacak";
                searchTask.MachineType = cleanMachine;
                searchTask.RentalDurationUnit = cleanUnit;
                searchTask.RentalDurationValue = estDur;
                await _context.SaveChangesAsync();

                return (true, $"🔍 '{cleanMachine}' için kiralanacak firma bulma & fiyat alma görevi ajandaya açıldı.", searchTask);
            }

            // SENARYO 1: Şirket Garajından Özmal Araç
            if (string.Equals(vehicleMode, "ozmal", StringComparison.OrdinalIgnoreCase) && ownVehicleId.HasValue)
            {
                var veh = await _context.CompanyVehicles.FirstOrDefaultAsync(v => v.Id == ownVehicleId.Value && v.AgencyId == agencyId && !v.IsDeleted);
                if (veh == null) return (false, "Seçilen özmal araç garajda bulunamadı.", null);

                cleanMachine = veh.VehicleType ?? cleanMachine;
                cleanPlate = veh.PlateNumber ?? cleanPlate;
                string title = $"🚜 Özmal {cleanMachine} [{cleanPlate}] — {(string.IsNullOrWhiteSpace(workDescription) ? "Saha Çalışması" : workDescription.Trim())}";

                var tk = await CreateAdHocTaskAsync(
                    agencyId, workDate, title, mod, referenceId, referenceLabel,
                    "Makine Operatörü", cleanSupplier, "KendiEkibimiz", "Gorev", "NormalPlan", null,
                    null, null, null, false, isUnscheduled ? null : NormalizeTime(scheduledTime), 0, 1440,
                    null, null, workDescription, null, isUnscheduled);

                tk.OperationMode = "AracKiralama";
                tk.LinkedVehicleId = veh.Id;
                tk.VehiclePlate = cleanPlate;
                tk.MachineType = cleanMachine;

                // Şirket Garajı -> VehicleTask kaydı aç
                _context.VehicleTasks.Add(new VehicleTask
                {
                    AgencyId = agencyId,
                    VehicleId = veh.Id,
                    DestinationProjectId = referenceId,
                    DriverName = string.IsNullOrWhiteSpace(cleanSupplier) ? "Şantiye Operatörü" : cleanSupplier,
                    TaskDescription = $"[Ajanda] {title}",
                    TaskDate = workDate.Date,
                    StartTime = NormalizeTime(scheduledTime),
                    TaskCategory = "Makine Puantajı",
                    WorkingHours = estDur,
                    Status = "Bekliyor",
                    CreatedAt = DateTime.UtcNow
                });
                await _context.SaveChangesAsync();

                if (!isUnscheduled && workDate.Date > DateTime.Today)
                {
                    await CreateAdvanceVehicleCallTaskAsync(agencyId, workDate, cleanMachine, cleanPlate, string.IsNullOrWhiteSpace(cleanSupplier) ? "Garaj Sorumlusu" : cleanSupplier, supplierPhone, mod, referenceId, referenceLabel);
                }

                return (true, $"🚜 Özmal '{cleanPlate}' ({cleanMachine}) için ajanda görevi ve Şirket Garajı sefer kaydı oluşturuldu.", tk);
            }

            // SENARYO 2: Kayıtlı Eski Kiralık VEYA İlk Defa Gelen Kiralık Araç (Garaja hesap/kayıt açar!)
            if (string.IsNullOrWhiteSpace(cleanSupplier) && string.IsNullOrWhiteSpace(cleanPlate))
                return (false, "İlk defa gelen kiralık araç için en az Firma/Operatör adı veya Plaka yazın.", null);

            string titleRental = $"🚜 Kiralık {cleanMachine}{(string.IsNullOrWhiteSpace(cleanPlate) ? "" : $" [{cleanPlate}]")} — {(string.IsNullOrWhiteSpace(cleanSupplier) ? "" : cleanSupplier)}";
            var rentalTask = await CreateAdHocTaskAsync(
                agencyId, workDate, titleRental, mod, referenceId, referenceLabel,
                "Makine / Kiralama", string.IsNullOrWhiteSpace(cleanSupplier) ? cleanPlate : cleanSupplier,
                "Taseron", "Gorev", "NormalPlan", null,
                estTotal > 0 ? estTotal : null, cleanKasa, cleanSupplier,
                false, isUnscheduled ? null : NormalizeTime(scheduledTime), 0, 1440,
                null, null,
                $"{(string.IsNullOrWhiteSpace(workDescription) ? "" : workDescription.Trim() + " | ")}{(string.IsNullOrWhiteSpace(supplierPhone) ? "" : "📞 " + supplierPhone)}",
                null, isUnscheduled);

            string logId = Guid.NewGuid().ToString("N");
            var rentalLogs = await LoadRentalJsonAsync(agencyId);
            rentalLogs.Add(new RentalMachineryLogItem
            {
                Id = logId,
                AgencyId = agencyId,
                ProjectId = referenceId,
                ProjectName = string.IsNullOrWhiteSpace(referenceLabel) ? "Şantiye / Genel" : referenceLabel,
                MachineCategory = cleanMachine,
                SupplierOrOperator = string.IsNullOrWhiteSpace(cleanSupplier) ? "-" : cleanSupplier,
                PlateNumber = string.IsNullOrWhiteSpace(cleanPlate) ? null : cleanPlate,
                SupplierPhone = string.IsNullOrWhiteSpace(supplierPhone) ? null : supplierPhone.Trim(),
                PaymentSource = ResolveKasaDisplay(cleanKasa),
                LinkedAgendaTaskId = rentalTask.Id,
                RentalDate = workDate.Date,
                DurationType = cleanUnit,
                DurationValue = estDur,
                UnitRate = unitRate,
                TotalAmount = estTotal,
                WorkDescription = workDescription?.Trim() ?? "Ajandadan kiralık araç talebi",
                CreatedAt = DateTime.UtcNow
            });
            await SaveRentalJsonAsync(agencyId, rentalLogs);

            rentalTask.OperationMode = "AracKiralama";
            rentalTask.LinkedRentalLogId = logId;
            rentalTask.VehiclePlate = string.IsNullOrWhiteSpace(cleanPlate) ? null : cleanPlate;
            rentalTask.MachineType = cleanMachine;
            rentalTask.SupplierCompanyName = cleanSupplier;
            rentalTask.SupplierPhone = supplierPhone?.Trim();
            rentalTask.RentalDurationUnit = cleanUnit;
            rentalTask.RentalDurationValue = estDur;
            rentalTask.RentalUnitRate = unitRate > 0 ? unitRate : null;
            rentalTask.CostAmount = estTotal > 0 ? estTotal : null;
            rentalTask.CostType = cleanKasa;
            rentalTask.PaymentStatus = cleanKasa == "OdemeTalimati" ? "OnayBekliyor" : "Bekliyor";
            await _context.SaveChangesAsync();

            if (!isUnscheduled && workDate.Date > DateTime.Today)
            {
                await CreateAdvanceVehicleCallTaskAsync(agencyId, workDate, cleanMachine, cleanPlate, cleanSupplier, supplierPhone, mod, referenceId, referenceLabel);
            }

            return (true, $"🚜 Kiralık {cleanMachine} ({(string.IsNullOrWhiteSpace(cleanPlate) ? cleanSupplier : cleanPlate)}) ajandaya işlendi ve Şirket Garajına hesabı/kaydı açıldı.", rentalTask);
        }

        private async Task CreateAdvanceVehicleCallTaskAsync(
            int agencyId, DateTime workDate, string machine, string plate, string supplier, string? phone,
            string mod, int? referenceId, string? referenceLabel)
        {
            int daysDiff = (int)(workDate.Date - DateTime.Today).TotalDays;
            DateTime callDate = daysDiff >= 2 ? workDate.Date.AddDays(-2) : DateTime.Today;
            await CreateAdHocTaskAsync(
                agencyId,
                callDate,
                $"📞 Araç Randevu Teyidi: {machine}{(string.IsNullOrWhiteSpace(plate) ? "" : $" [{plate}]")}",
                mod, referenceId, referenceLabel, "Şantiye Şefi", null, "KendiEkibimiz", "Gorev", "NormalPlan", null,
                null, null, null, false, null, 0, 1440, null, null,
                $"Firma/Operatör: {supplier}{(string.IsNullOrWhiteSpace(phone) ? "" : $" • Tel: {phone}")} — {workDate:dd.MM.yyyy} çalışması için randevuyu teyit edin.",
                null, false);
        }

        public async Task<(bool Success, string Message)> BindRentalToTaskAsync(
            int agencyId,
            int taskId,
            string? machineCategory,
            string supplierName,
            string? plateNumber,
            string? supplierPhone,
            string? durationUnit,
            decimal durationValue,
            decimal unitRate,
            string? costType)
        {
            var task = await _context.ProgramAgendaTasks
                .Include(t => t.Event)
                .FirstOrDefaultAsync(t => t.Id == taskId && !t.IsDeleted && t.Event.AgencyId == agencyId && !t.Event.IsDeleted);
            if (task == null) return (false, "Görev bulunamadı.");

            string cleanSupplier = (supplierName ?? "").Trim();
            string cleanPlate = (plateNumber ?? "").Trim().ToUpperInvariant();
            string cleanMachine = string.IsNullOrWhiteSpace(machineCategory) ? (task.MachineType ?? "İş Makinesi") : machineCategory.Trim();
            string cleanUnit = string.IsNullOrWhiteSpace(durationUnit) ? "Saat" : durationUnit.Trim();
            decimal durVal = durationValue > 0 ? durationValue : 1m;
            decimal total = unitRate > 0 ? Math.Round(durVal * unitRate, 2) : 0m;
            string cleanKasa = string.IsNullOrWhiteSpace(costType) ? "ProjeKasasi" : costType.Trim();

            var logs = await LoadRentalJsonAsync(agencyId);
            var existingLog = !string.IsNullOrWhiteSpace(task.LinkedRentalLogId) ? logs.FirstOrDefault(x => x.Id == task.LinkedRentalLogId) : null;
            if (existingLog == null)
            {
                existingLog = new RentalMachineryLogItem
                {
                    Id = Guid.NewGuid().ToString("N"),
                    AgencyId = agencyId,
                    ProjectId = task.Event.ReferenceId,
                    ProjectName = task.Event.ReferenceLabel ?? "Şantiye",
                    LinkedAgendaTaskId = task.Id,
                    RentalDate = task.DueDate.Date,
                    CreatedAt = DateTime.UtcNow
                };
                logs.Add(existingLog);
            }

            existingLog.MachineCategory = cleanMachine;
            existingLog.SupplierOrOperator = string.IsNullOrWhiteSpace(cleanSupplier) ? "-" : cleanSupplier;
            existingLog.PlateNumber = string.IsNullOrWhiteSpace(cleanPlate) ? null : cleanPlate;
            existingLog.SupplierPhone = supplierPhone?.Trim();
            existingLog.DurationType = cleanUnit;
            existingLog.DurationValue = durVal;
            existingLog.UnitRate = unitRate;
            existingLog.TotalAmount = total;
            existingLog.PaymentSource = ResolveKasaDisplay(cleanKasa);
            existingLog.WorkDescription = task.Title;
            await SaveRentalJsonAsync(agencyId, logs);

            task.OperationMode = "AracKiralama";
            task.LinkedRentalLogId = existingLog.Id;
            task.MachineType = cleanMachine;
            task.VehiclePlate = string.IsNullOrWhiteSpace(cleanPlate) ? null : cleanPlate;
            task.SupplierCompanyName = cleanSupplier;
            task.SupplierPhone = supplierPhone?.Trim();
            task.RentalDurationUnit = cleanUnit;
            task.RentalDurationValue = durVal;
            task.RentalUnitRate = unitRate > 0 ? unitRate : null;
            if (total > 0)
            {
                task.CostAmount = total;
                task.CostType = cleanKasa;
                task.PaymentRecipient = cleanSupplier;
            }
            if (task.Title.StartsWith("🔍"))
            {
                task.Title = $"🚜 Kiralık {cleanMachine}{(string.IsNullOrWhiteSpace(cleanPlate) ? "" : $" [{cleanPlate}]")} — {cleanSupplier}";
            }
            task.UpdatedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync();

            return (true, $"🚜 Araç/Firma bağlandı ({cleanPlate} • {cleanSupplier}) ve Şirket Garajına işlendi.");
        }

        public async Task<(bool Success, string Message, ProgramAgendaTask? MainTask)> ScheduleEmergencyLaborAsync(
            int agencyId,
            DateTime workDate,
            string? scheduledTime,
            int? referenceId,
            string? referenceLabel,
            string? targetModule,
            string workTitle,
            string workerFullName,
            string? profession,
            string? phone,
            decimal dailyWage,
            decimal paidToday,
            string? costType,
            string? taskNote,
            bool isUnscheduled = false)
        {
            if (string.IsNullOrWhiteSpace(workerFullName) || string.IsNullOrWhiteSpace(workTitle))
                return (false, "Lütfen yapılacak işi ve günlük elemanın adını girin.", null);

            string cleanName = workerFullName.Trim();
            string first = cleanName;
            string last = "-";
            int spIdx = cleanName.LastIndexOf(' ');
            if (spIdx > 0)
            {
                first = cleanName.Substring(0, spIdx).Trim();
                last = cleanName.Substring(spIdx + 1).Trim();
            }

            var worker = await _context.AgencyWorkers
                .FirstOrDefaultAsync(w => w.AgencyId == agencyId && !w.IsDeleted
                    && ((w.FirstName + " " + w.LastName).Trim().ToLower() == cleanName.ToLower()
                        || (!string.IsNullOrWhiteSpace(phone) && w.PhoneNumber == phone.Trim())));

            if (worker == null)
            {
                worker = new AgencyWorker
                {
                    AgencyId = agencyId,
                    FirstName = first,
                    LastName = last,
                    IdentityNumber = "",
                    PhoneNumber = phone?.Trim() ?? "",
                    Profession = string.IsNullOrWhiteSpace(profession) ? "Günlük Yevmiyeci" : profession.Trim(),
                    WorkerType = "Yevmiyeci",
                    DefaultDailyWage = dailyWage > 0 ? dailyWage : paidToday,
                    NetDailyWage = dailyWage > 0 ? dailyWage : paidToday,
                    DailySgkCost = 0m,
                    IsActive = true,
                    CreatedAt = DateTime.UtcNow
                };
                _context.AgencyWorkers.Add(worker);
                await _context.SaveChangesAsync();
            }

            var ts = new DailyTimesheet
            {
                AgencyId = agencyId,
                AgencyWorkerId = worker.Id,
                ConstructionProjectId = referenceId,
                WorkDate = workDate.Date,
                IsMorningPresent = true,
                IsAfternoonPresent = true,
                AttendanceStatus = "Tam Gün",
                EarnedWage = dailyWage > 0 ? dailyWage : paidToday,
                AdvancePayment = paidToday > 0 ? paidToday : 0m,
                Notes = $"[Ajanda Acil Yevmiye] {workTitle.Trim()}",
                CreatedAt = DateTime.UtcNow
            };
            _context.DailyTimesheets.Add(ts);
            await _context.SaveChangesAsync();

            string mod = string.IsNullOrWhiteSpace(targetModule) ? "Santiye" : targetModule.Trim();
            string cleanKasa = string.IsNullOrWhiteSpace(costType) ? "ProjeKasasi" : costType.Trim();
            decimal? effectiveCost = paidToday > 0 ? paidToday : (dailyWage > 0 ? dailyWage : null);

            var tk = await CreateAdHocTaskAsync(
                agencyId, workDate, workTitle.Trim(), mod, referenceId, referenceLabel,
                worker.Profession, worker.FullName, "KendiEkibimiz", "Gorev", "NormalPlan", null,
                effectiveCost, cleanKasa, worker.FullName,
                false, isUnscheduled ? null : NormalizeTime(scheduledTime), 0, null,
                "Isci", worker.Id, taskNote, null, isUnscheduled);

            tk.OperationMode = "AcilYevmiye";
            tk.LinkedTimesheetId = ts.Id;
            tk.SupplierPhone = phone?.Trim();
            tk.PaymentStatus = paidToday > 0 ? (cleanKasa == "OdemeTalimati" ? "OnayBekliyor" : "Odendi") : "Bekliyor";

            if (paidToday > 0 && cleanKasa != "OdemeTalimati")
            {
                await SyncTaskCostToFinanceAndGarageAsync(agencyId, tk, referenceId, referenceLabel, null);
            }

            await _context.SaveChangesAsync();
            return (true, $"👷 '{worker.FullName}' yevmiye/puantaja eklendi, görev ajandaya yazıldı{(paidToday > 0 ? $" ve {paidToday:N2} ₺ ({ResolveKasaDisplay(cleanKasa)}) gideri işlendi" : "")}.", tk);
        }

        private async Task<(Warehouse Warehouse, MaterialCatalog Catalog)> EnsureWarehouseAndCatalogAsync(
            int agencyId,
            int? projectId,
            string? projectName,
            string itemName,
            InventoryItemType itemType,
            string unit)
        {
            var warehouse = projectId.HasValue && projectId.Value > 0
                ? await _context.Warehouses.FirstOrDefaultAsync(w => !w.IsDeleted && w.AgencyId == agencyId && w.ConstructionProjectId == projectId.Value)
                : null;

            if (warehouse == null)
            {
                warehouse = await _context.Warehouses
                    .FirstOrDefaultAsync(w => !w.IsDeleted && w.AgencyId == agencyId && w.Type == WarehouseType.Merkez);
            }

            if (warehouse == null)
            {
                warehouse = new Warehouse
                {
                    AgencyId = agencyId,
                    ConstructionProjectId = (projectId.HasValue && projectId.Value > 0) ? projectId.Value : null,
                    Name = !string.IsNullOrWhiteSpace(projectName) ? $"{projectName.Trim()} Şantiye Deposu" : "Merkez Şantiye Deposu",
                    Type = (projectId.HasValue && projectId.Value > 0) ? WarehouseType.Santiye : WarehouseType.Merkez,
                    Address = "Şantiye Sahası",
                    Description = "Ajanda mal kabul ve acil demirbaş işlemleri tarafından otomatik açıldı.",
                    CreatedAt = DateTime.UtcNow
                };
                _context.Warehouses.Add(warehouse);
                await _context.SaveChangesAsync();
            }

            string cleanName = itemName.Trim();
            var catalog = await _context.MaterialCatalogs
                .FirstOrDefaultAsync(c => !c.IsDeleted && c.AgencyId == agencyId && c.Name.ToLower() == cleanName.ToLower());

            if (catalog == null)
            {
                catalog = new MaterialCatalog
                {
                    AgencyId = agencyId,
                    Name = cleanName,
                    Type = itemType,
                    DefaultUnit = string.IsNullOrWhiteSpace(unit) ? "Adet" : unit.Trim(),
                    DefaultBrand = "",
                    CreatedAt = DateTime.UtcNow
                };
                _context.MaterialCatalogs.Add(catalog);
                await _context.SaveChangesAsync();
            }

            return (warehouse, catalog);
        }

        public async Task<(bool Success, string Message, ProgramAgendaTask? Task)> RecordUrgentPurchaseOrSalvageAsync(
            int agencyId,
            DateTime workDate,
            string? scheduledTime,
            int? referenceId,
            string? referenceLabel,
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
            string? receiptPhotoPath,
            string? userId,
            bool isUnscheduled = false)
        {
            if (string.IsNullOrWhiteSpace(itemName) || amount <= 0)
                return (false, "Lütfen kalem adını ve geçerli bir tutar (₺) girin.", null);

            string mod = string.IsNullOrWhiteSpace(targetModule) ? "Santiye" : targetModule.Trim();
            string cleanUnit = string.IsNullOrWhiteSpace(unit) ? "Adet" : unit.Trim();
            decimal cleanQty = quantity > 0 ? quantity : 1m;
            string cleanSupplier = string.IsNullOrWhiteSpace(supplierName) ? (entryType == "HurdaGeliri" ? "Hurdacı / Alıcı" : "Yakın Nalbur / Tedarikçi") : supplierName.Trim();
            string cleanCat = string.IsNullOrWhiteSpace(purchaseCategory) ? (entryType == "HurdaGeliri" ? "Yapısal Hurda" : "Acil Sarf / Naylon") : purchaseCategory.Trim();
            string cleanKasa = string.IsNullOrWhiteSpace(costType) ? "ProjeKasasi" : costType.Trim();

            if (entryType == "HurdaGeliri")
            {
                string title = $"♻️ Hurda / Söküm Satışı: {itemName.Trim()} ({cleanQty:N1} {cleanUnit})";
                var tk = await CreateAdHocTaskAsync(
                    agencyId, workDate, title, mod, referenceId, referenceLabel,
                    "Şantiye Şefi", cleanSupplier, "KendiEkibimiz", "Gorev", "NormalPlan", taskNote,
                    null, cleanKasa, cleanSupplier,
                    false, isUnscheduled ? null : NormalizeTime(scheduledTime), 0, null,
                    null, null, taskNote, receiptPhotoPath, isUnscheduled);

                tk.OperationMode = "HurdaGeliri";
                tk.PurchaseCategory = cleanCat;
                tk.SupplierCompanyName = cleanSupplier;
                tk.DocumentNumber = receiptNo?.Trim();
                tk.RentalDurationValue = cleanQty;
                tk.RentalDurationUnit = cleanUnit;
                tk.IncomeAmount = amount;
                tk.PaymentRecipient = cleanSupplier;
                tk.PaymentStatus = "Odendi";
                tk.Status = "Tamamlandi";
                tk.CompletedAt = DateTime.UtcNow;
                tk.ResultNote = $"♻️ +{amount:N2} ₺ {ResolveKasaDisplay(cleanKasa)} gelir olarak işlendi.";

                if (referenceId.HasValue && referenceId.Value > 0)
                {
                    _context.DemolitionSalvageItems.Add(new DemolitionSalvageItem
                    {
                        ConstructionProjectId = referenceId.Value,
                        ItemCategory = cleanCat,
                        ItemName = itemName.Trim(),
                        EstimatedQuantity = cleanQty,
                        ActualQuantity = cleanQty,
                        Unit = cleanUnit,
                        Status = "Satıldı",
                        SoldTotalPrice = amount,
                        BuyerName = cleanSupplier,
                        SoldDate = workDate.Date,
                        Notes = $"[Ajanda Gelir Fişi{(string.IsNullOrWhiteSpace(receiptNo) ? "" : $" #{receiptNo}")}] {taskNote}",
                        CreatedAt = DateTime.UtcNow
                    });
                }

                await _context.SaveChangesAsync();
                return (true, $"♻️ '{itemName.Trim()}' satışı (+{amount:N2} ₺ → {ResolveKasaDisplay(cleanKasa)}) ajandaya ve hurda gelirlerine eklendi.", tk);
            }
            else
            {
                bool isVeresiye = cleanKasa == "Veresiye" || cleanKasa == "OdemeTalimati";
                bool isDemirbas = string.Equals(itemClass, "Demirbas", StringComparison.OrdinalIgnoreCase);
                string title = $"🛒 Acil Alım: {itemName.Trim()} ({cleanQty:N1} {cleanUnit})";

                var tk = await CreateAdHocTaskAsync(
                    agencyId, workDate, title, mod, referenceId, referenceLabel,
                    "Şantiye Şefi", cleanSupplier, "KendiEkibimiz", "Gorev", "NormalPlan", taskNote,
                    amount, isVeresiye ? "OdemeTalimati" : cleanKasa, cleanSupplier,
                    false, isUnscheduled ? null : NormalizeTime(scheduledTime), 0, null,
                    null, null, taskNote, receiptPhotoPath, isUnscheduled);

                tk.OperationMode = "AcilAlim";
                tk.PurchaseCategory = cleanCat;
                tk.SupplierCompanyName = cleanSupplier;
                tk.DocumentNumber = receiptNo?.Trim();
                tk.RentalDurationValue = cleanQty;
                tk.RentalDurationUnit = cleanUnit;
                tk.RentalUnitRate = cleanQty > 0 ? Math.Round(amount / cleanQty, 2) : amount;
                tk.PaymentStatus = isVeresiye ? "OnayBekliyor" : "Odendi";
                tk.Status = "Tamamlandi";
                tk.CompletedAt = DateTime.UtcNow;
                tk.AfterPhotoPath = receiptPhotoPath;
                tk.ResultNote = $"{cleanQty:N1} {cleanUnit} ({cleanCat}) — {(isVeresiye ? "Veresiye / Ödeme Bekliyor" : ResolveKasaDisplay(cleanKasa) + " ödendi")}";

                string lowCat = cleanCat.ToLowerInvariant();
                var expType = isDemirbas
                    ? ConstructionExpenseType.Demirbas
                    : (lowCat.Contains("yemek") || lowCat.Contains("su") || lowCat.Contains("kumanya")
                        ? ConstructionExpenseType.SantiyeIasesi
                        : (lowCat.Contains("temiz") ? ConstructionExpenseType.Temizlik : ConstructionExpenseType.SarfMalzeme));

                var exp = new ConstructionProjectExpense
                {
                    AgencyId = agencyId,
                    ProjectId = referenceId,
                    PhotoPath = receiptPhotoPath,
                    ExpenseType = expType,
                    Title = $"{itemName.Trim()} ({cleanQty:N1} {cleanUnit})",
                    Description = $"[Ajanda Acil Alım • {cleanCat}] {taskNote}",
                    Amount = amount,
                    AmountExcludingVat = amount,
                    VatRate = 0,
                    VatAmount = 0,
                    ExpenseDate = workDate.Date,
                    IsPaid = !isVeresiye,
                    DocumentNo = receiptNo?.Trim(),
                    PaymentSource = isVeresiye ? "Veresiye / Cari Borç" : ResolveKasaDisplay(cleanKasa),
                    PayeeOrSupplier = cleanSupplier,
                    SiteDiaryNote = taskNote,
                    CreatedAt = DateTime.UtcNow
                };
                _context.ConstructionProjectExpenses.Add(exp);
                await _context.SaveChangesAsync();
                tk.LinkedExpenseId = exp.Id;

                if (isDemirbas)
                {
                    var (wh, cat) = await EnsureWarehouseAndCatalogAsync(agencyId, referenceId, referenceLabel, itemName, InventoryItemType.Demirbas, cleanUnit);
                    var invItem = new InventoryItem
                    {
                        WarehouseId = wh.Id,
                        MaterialCatalogId = cat.Id,
                        Name = itemName.Trim(),
                        ItemType = InventoryItemType.Demirbas,
                        EntryMethod = InventoryEntryMethod.SatinAlma,
                        SupplierName = cleanSupplier,
                        Quantity = cleanQty,
                        Unit = cleanUnit,
                        CurrentStatus = "Şantiyede",
                        CreatedAt = DateTime.UtcNow
                    };
                    _context.InventoryItems.Add(invItem);
                    await _context.SaveChangesAsync();

                    _context.InventoryTransactions.Add(new InventoryTransaction
                    {
                        InventoryItemId = invItem.Id,
                        Type = TransactionType.Giris,
                        Quantity = cleanQty,
                        TransactionDate = workDate.Date,
                        Description = $"Ajandadan acil demirbaş alımı ({cleanSupplier})",
                        HandledByUserId = userId ?? "Agenda",
                        CreatedAt = DateTime.UtcNow
                    });
                }

                await _context.SaveChangesAsync();
                return (true, $"🛒 '{itemName.Trim()}' ({amount:N2} ₺) giderlere ve {(isDemirbas ? "şantiye demirbaş envanterine" : "ajandaya")} işlendi.", tk);
            }
        }

        public async Task<(bool Success, string Message)> RecordMaterialReceiptAsync(
            int agencyId,
            int? taskId,
            DateTime workDate,
            int? referenceId,
            string? referenceLabel,
            string itemName,
            decimal quantity,
            string? unit,
            string supplierName,
            string documentNumber,
            decimal? unitPrice,
            string? notes,
            string? irsaliyePhotoPath,
            string? userId)
        {
            if (string.IsNullOrWhiteSpace(itemName) || quantity <= 0)
                return (false, "Lütfen gelen malzeme adını ve miktarını (> 0) girin.");

            string cleanUnit = string.IsNullOrWhiteSpace(unit) ? "Adet" : unit.Trim();
            string cleanSup = string.IsNullOrWhiteSpace(supplierName) ? "Tedarikçi" : supplierName.Trim();
            string cleanDoc = string.IsNullOrWhiteSpace(documentNumber) ? $"IRS-{workDate:yyyyMMdd}" : documentNumber.Trim();

            var (wh, cat) = await EnsureWarehouseAndCatalogAsync(agencyId, referenceId, referenceLabel, itemName, InventoryItemType.SarfMalzeme, cleanUnit);

            var receipt = new InventoryReceipt
            {
                AgencyId = agencyId,
                WarehouseId = wh.Id,
                SupplierName = cleanSup,
                DocumentNumber = cleanDoc,
                ReceiptDate = workDate.Date,
                Notes = notes?.Trim() ?? "",
                Status = "Approved",
                AssignedUserId = userId,
                CreatedAt = DateTime.UtcNow
            };
            _context.InventoryReceipts.Add(receipt);
            await _context.SaveChangesAsync();

            _context.InventoryReceiptItems.Add(new InventoryReceiptItem
            {
                InventoryReceiptId = receipt.Id,
                MaterialCatalogId = cat.Id,
                Quantity = quantity,
                UnitPrice = unitPrice,
                CreatedAt = DateTime.UtcNow
            });

            var invItem = await _context.InventoryItems.FirstOrDefaultAsync(i =>
                !i.IsDeleted && i.WarehouseId == wh.Id && i.Name.ToLower() == itemName.Trim().ToLower());
            if (invItem == null)
            {
                invItem = new InventoryItem
                {
                    WarehouseId = wh.Id,
                    MaterialCatalogId = cat.Id,
                    Name = itemName.Trim(),
                    ItemType = InventoryItemType.SarfMalzeme,
                    EntryMethod = InventoryEntryMethod.SatinAlma,
                    SupplierName = cleanSup,
                    Quantity = quantity,
                    Unit = cleanUnit,
                    CurrentStatus = "Şantiyede",
                    CreatedAt = DateTime.UtcNow
                };
                _context.InventoryItems.Add(invItem);
                await _context.SaveChangesAsync();
            }
            else
            {
                invItem.Quantity += quantity;
                invItem.UpdatedAt = DateTime.UtcNow;
            }

            _context.InventoryTransactions.Add(new InventoryTransaction
            {
                InventoryItemId = invItem.Id,
                Type = TransactionType.Giris,
                Quantity = quantity,
                TransactionDate = workDate.Date,
                Description = $"İrsaliye #{cleanDoc} mal kabul ({cleanSup})",
                HandledByUserId = userId ?? "Agenda",
                CreatedAt = DateTime.UtcNow
            });

            if (taskId.HasValue && taskId.Value > 0)
            {
                var task = await _context.ProgramAgendaTasks
                    .Include(t => t.Event)
                    .FirstOrDefaultAsync(t => t.Id == taskId.Value && !t.IsDeleted && t.Event.AgencyId == agencyId && !t.Event.IsDeleted);
                if (task != null)
                {
                    task.LinkedReceiptId = receipt.Id;
                    task.PurchaseCategory = "MalKabul";
                    task.DocumentNumber = cleanDoc;
                    task.SupplierCompanyName = cleanSup;
                    task.RentalDurationValue = quantity;
                    task.RentalDurationUnit = cleanUnit;
                    if (unitPrice.HasValue && unitPrice.Value > 0)
                    {
                        task.RentalUnitRate = unitPrice.Value;
                        task.CostAmount ??= Math.Round(quantity * unitPrice.Value, 2);
                    }
                    if (!string.IsNullOrWhiteSpace(irsaliyePhotoPath)) task.AfterPhotoPath = irsaliyePhotoPath;
                    task.Status = "Tamamlandi";
                    task.CompletedAt ??= DateTime.UtcNow;
                    task.ResultNote = $"🚚 İrsaliye #{cleanDoc}: {quantity:N1} {cleanUnit} {itemName.Trim()} ({cleanSup}) mal kabulü yapıldı.";
                }
            }

            await _context.SaveChangesAsync();
            return (true, $"🚚 İrsaliye #{cleanDoc} ({quantity:N1} {cleanUnit} {itemName.Trim()}) şantiye deposuna ('{wh.Name}') mal kabul olarak işlendi.");
        }

        public async Task<(bool Success, string Message)> SubmitFieldQuestionAsync(int agencyId, int taskId, string questionNote, string? photoPath)
        {
            if (string.IsNullOrWhiteSpace(questionNote))
                return (false, "Lütfen malzeme eksiği, hata veya sorunuzu yazın.");

            var task = await _context.ProgramAgendaTasks
                .Include(t => t.Event)
                .FirstOrDefaultAsync(t => t.Id == taskId && !t.IsDeleted && t.Event.AgencyId == agencyId && !t.Event.IsDeleted);
            if (task == null) return (false, "Görev bulunamadı.");

            task.FieldIssueStatus = "CevapBekliyor";
            task.FieldQuestionNote = questionNote.Trim();
            if (!string.IsNullOrWhiteSpace(photoPath))
                task.FieldQuestionPhotoPath = photoPath;
            task.UpdatedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync();
            return (true, $"Bildirim Şantiye Şefine iletildi ('Cevap Bekliyor').");
        }

        public async Task<(bool Success, string Message)> SubmitChefReplyAsync(int agencyId, int taskId, string replyNote)
        {
            if (string.IsNullOrWhiteSpace(replyNote))
                return (false, "Lütfen cevap mesajını yazın.");

            var task = await _context.ProgramAgendaTasks
                .Include(t => t.Event)
                .FirstOrDefaultAsync(t => t.Id == taskId && !t.IsDeleted && t.Event.AgencyId == agencyId && !t.Event.IsDeleted);
            if (task == null) return (false, "Görev bulunamadı.");

            task.FieldIssueStatus = "Cevaplandi";
            task.ChefReplyNote = replyNote.Trim();
            task.ChefRepliedAt = DateTime.UtcNow;
            task.UpdatedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync();
            return (true, "Şef cevabı sahaya/PWA'ya gönderildi.");
        }

        public async Task<(bool Success, string Message)> MarkTaskReviewedAsync(int agencyId, int taskId)
        {
            var task = await _context.ProgramAgendaTasks
                .Include(t => t.Event)
                .FirstOrDefaultAsync(t => t.Id == taskId && !t.IsDeleted && t.Event.AgencyId == agencyId && !t.Event.IsDeleted);
            if (task == null) return (false, "Görev bulunamadı.");

            task.ChefReviewed = true;
            task.ChefReviewedAt = DateTime.UtcNow;
            task.UpdatedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync();
            return (true, "Fotoğraf ve bitiş bilgisi şef tarafından görüldü/onaylandı.");
        }

        public async Task<(bool Success, string Message, int? MeetingId)> EscalateTaskToMeetingAsync(int agencyId, int taskId, string? extraNote)
        {
            var task = await _context.ProgramAgendaTasks
                .Include(t => t.Event)
                .FirstOrDefaultAsync(t => t.Id == taskId && !t.IsDeleted && t.Event.AgencyId == agencyId && !t.Event.IsDeleted);
            if (task == null) return (false, "Görev bulunamadı.", null);

            string title = $"[Ajanda Karar Talebi] {task.Title}";
            string desc = $"Şantiye / Olay: {task.Event?.ReferenceLabel ?? task.Event?.EventTitle}\nTarih: {task.DueDate:dd.MM.yyyy} {task.ScheduledTime}\nSorumlu: {task.AssignedPersonOrTeam ?? task.AssignedRoleName}\n"
                + (!string.IsNullOrWhiteSpace(task.FieldQuestionNote) ? $"Saha Notu / Sorun: {task.FieldQuestionNote}\n" : "")
                + (!string.IsNullOrWhiteSpace(task.ResultNote) ? $"Sonuç / Öneri: {task.ResultNote}\n" : "")
                + (!string.IsNullOrWhiteSpace(extraNote) ? $"Acil Karar Konusu: {extraNote.Trim()}" : "");

            string? photo = !string.IsNullOrWhiteSpace(task.AfterPhotoPath) ? task.AfterPhotoPath
                : (!string.IsNullOrWhiteSpace(task.FieldQuestionPhotoPath) ? task.FieldQuestionPhotoPath : task.BeforePhotoPath);

            var rec = new AgendaRecord
            {
                AgencyId = agencyId,
                ProjectId = task.Event?.ReferenceId,
                Title = title.Length > 190 ? title.Substring(0, 190) : title,
                Notes = desc,
                EventDate = DateTime.Today,
                ImageUrl = photo ?? "",
                RecordTypeId = AgendaConstants.TypeSantiyeDenetimi,
                StatusId = AgendaConstants.StatusPlanlandi,
                CreatedAt = DateTime.UtcNow
            };
            _context.AgendaRecords.Add(rec);
            await _context.SaveChangesAsync();

            _context.AgendaItems.Add(new AgendaItem
            {
                AgendaRecordId = rec.Id,
                OrderNo = 1,
                TopicTitle = task.Title,
                PresentationText = desc,
                ImageUrl = photo ?? "",
                LiveMeetingNotes = ""
            });

            task.LinkedMeetingRecordId = rec.Id;
            task.UpdatedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync();

            return (true, $"'{task.Title}' Toplantı & Karar Masası'na acil konu olarak taşındı.", rec.Id);
        }

        public async Task<ProgramAgendaSiteObservation> CreateSiteObservationAsync(
            int agencyId,
            int? referenceId,
            string reportedByName,
            string reporterRole,
            string category,
            string? locationNote,
            string description,
            string? photoPath,
            string urgency)
        {
            var obs = new ProgramAgendaSiteObservation
            {
                AgencyId = agencyId,
                ReferenceId = referenceId,
                ReportedByName = string.IsNullOrWhiteSpace(reportedByName) ? "Saha Sorumlusu" : reportedByName.Trim(),
                ReporterRole = string.IsNullOrWhiteSpace(reporterRole) ? "ISG" : reporterRole.Trim(),
                Category = string.IsNullOrWhiteSpace(category) ? "ISGRiski" : category.Trim(),
                LocationNote = locationNote?.Trim(),
                Description = description.Trim(),
                PhotoPath = photoPath,
                Urgency = string.IsNullOrWhiteSpace(urgency) ? "Normal" : urgency.Trim(),
                Status = "Bekliyor",
                CreatedAt = DateTime.UtcNow
            };
            _context.ProgramAgendaSiteObservations.Add(obs);
            await _context.SaveChangesAsync();
            return obs;
        }

        public async Task<(bool Success, string Message)> ConvertObservationToTaskAsync(
            int agencyId,
            int observationId,
            DateTime dueDate,
            string? scheduledTime,
            string? assignedPersonOrTeam,
            string? assignedTargetType,
            int? assignedTargetId)
        {
            var obs = await _context.ProgramAgendaSiteObservations
                .FirstOrDefaultAsync(o => o.Id == observationId && o.AgencyId == agencyId && !o.IsDeleted);
            if (obs == null) return (false, "Saha tespiti bulunamadı.");

            string? refLabel = null;
            if (obs.ReferenceId.HasValue)
            {
                refLabel = await _context.ConstructionProjects.AsNoTracking()
                    .Where(p => p.Id == obs.ReferenceId.Value && p.AgencyId == agencyId)
                    .Select(p => p.Name)
                    .FirstOrDefaultAsync();
            }

            string title = $"[{obs.ReporterRole}] {obs.Description}";
            if (title.Length > 215) title = title.Substring(0, 215);

            string rootCat = obs.Category == "ISGRiski" ? "ISGEksik"
                : (obs.Category == "KaliteHata" ? "TaseronHatasi" : "Diger");

            var tk = await CreateAdHocTaskAsync(
                agencyId,
                dueDate,
                title,
                "Santiye",
                obs.ReferenceId,
                refLabel,
                obs.ReporterRole,
                assignedPersonOrTeam,
                assignedTargetType == "Taseron" ? "Taseron" : "KendiEkibimiz",
                "Gorev",
                rootCat,
                $"{obs.ReportedByName} ({obs.LocationNote ?? "Saha"}) tespiti",
                null,
                null,
                null,
                requiresResult: true,
                scheduledTime: scheduledTime,
                sortOrder: 0,
                reminderMinutesBefore: obs.Urgency == "Durdurma" || obs.Urgency == "Acil" ? 0 : null,
                assignedTargetType: assignedTargetType,
                assignedTargetId: assignedTargetId);

            if (!string.IsNullOrWhiteSpace(obs.PhotoPath))
            {
                tk.BeforePhotoPath = obs.PhotoPath;
                await _context.SaveChangesAsync();
            }

            obs.Status = "DeftereAlindi";
            obs.ConvertedTaskId = tk.Id;
            obs.UpdatedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync();

            return (true, $"Saha tespiti deftere iş olarak alındı ve '{tk.AssignedPersonOrTeam ?? "ekip"}' ajandasına yönlendirildi.");
        }

        public async Task<(bool Success, string Message, int? MeetingId)> EscalateObservationToMeetingAsync(int agencyId, int observationId, string? extraNote)
        {
            var obs = await _context.ProgramAgendaSiteObservations
                .FirstOrDefaultAsync(o => o.Id == observationId && o.AgencyId == agencyId && !o.IsDeleted);
            if (obs == null) return (false, "Saha tespiti bulunamadı.", null);

            string title = $"[{obs.ReporterRole} Acil Karar] {obs.Description}";
            string notes = $"Bildiren: {obs.ReportedByName} ({obs.ReporterRole})\nKonum: {obs.LocationNote ?? "-"}\nAciliyet: {obs.Urgency}\nAçıklama: {obs.Description}\n"
                + (!string.IsNullOrWhiteSpace(extraNote) ? $"Not: {extraNote.Trim()}" : "");

            var rec = new AgendaRecord
            {
                AgencyId = agencyId,
                ProjectId = obs.ReferenceId,
                Title = title.Length > 190 ? title.Substring(0, 190) : title,
                Notes = notes,
                EventDate = DateTime.Today,
                ImageUrl = obs.PhotoPath ?? "",
                RecordTypeId = AgendaConstants.TypeSantiyeDenetimi,
                StatusId = AgendaConstants.StatusPlanlandi,
                CreatedAt = DateTime.UtcNow
            };
            _context.AgendaRecords.Add(rec);
            await _context.SaveChangesAsync();

            _context.AgendaItems.Add(new AgendaItem
            {
                AgendaRecordId = rec.Id,
                OrderNo = 1,
                TopicTitle = title.Length > 180 ? title.Substring(0, 180) : title,
                PresentationText = notes,
                ImageUrl = obs.PhotoPath ?? "",
                LiveMeetingNotes = ""
            });

            obs.Status = "KararMasasinda";
            obs.LinkedMeetingRecordId = rec.Id;
            obs.UpdatedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync();

            return (true, "Saha tespiti Toplantı & Karar Masası'na acil karar konusu olarak açıldı.", rec.Id);
        }

        public async Task<(bool Success, string Message)> AttachProcedureToTaskAsync(int agencyId, int taskId, int? templateId)
        {
            var task = await _context.ProgramAgendaTasks
                .Include(t => t.Event)
                .FirstOrDefaultAsync(t => t.Id == taskId && !t.IsDeleted && t.Event.AgencyId == agencyId && !t.Event.IsDeleted);
            if (task == null) return (false, "Görev bulunamadı.");

            ProgramAgendaTemplate? tpl = null;
            if (templateId.HasValue && templateId.Value > 0)
            {
                tpl = await _context.ProgramAgendaTemplates
                    .Include(t => t.Steps.Where(s => !s.IsDeleted))
                    .FirstOrDefaultAsync(t => t.Id == templateId.Value && t.AgencyId == agencyId && !t.IsDeleted);
            }
            else
            {
                tpl = await FindMatchingTemplateAsync(agencyId, task.Title, task.Event.TargetModule);
            }

            if (tpl == null || !tpl.Steps.Any())
                return (false, "Eşleşen veya adımı olan prosedür bulunamadı.");

            var roleMap = await LoadProjectRoleMapAsync(agencyId, task.Event.ReferenceId);
            DateTime anchorDay = task.DueDate.Date;

            var ev = new ProgramAgendaEvent
            {
                AgencyId = agencyId,
                TemplateId = tpl.Id,
                EventTitle = task.Title,
                TargetModule = task.Event.TargetModule,
                ReferenceId = task.Event.ReferenceId,
                ReferenceLabel = task.Event.ReferenceLabel,
                AnchorDate = anchorDay,
                AssignedCrewSummary = task.AssignedPersonOrTeam,
                Status = "Aktif",
                CreatedAt = DateTime.UtcNow
            };

            var visited = new HashSet<int>();
            await AppendTemplateStepsRecursiveAsync(agencyId, ev, tpl, anchorDay, task.AssignedPersonOrTeam, roleMap, visited, 0);

            var zeroStep = ev.Tasks.FirstOrDefault(x => x.OffsetDays == 0);
            if (zeroStep != null)
            {
                task.TemplateStepId = zeroStep.TemplateStepId;
                ev.Tasks.Remove(zeroStep);
            }

            _context.ProgramAgendaEvents.Add(ev);
            await _context.SaveChangesAsync();

            return (true, $"'{tpl.Name}' prosedürü göreve bağlandı ({ev.Tasks.Count} öncesi/sonrası adımı takvime yayıldı).");
        }

        public async Task<(bool Success, string Message)> AssignTaskRosterAsync(
            int agencyId,
            int taskId,
            string? assigneeName,
            string? targetType,
            int? targetId)
        {
            if (string.IsNullOrWhiteSpace(assigneeName))
                return (false, "Lütfen atanacak kişi veya ekibi seçin.");

            var task = await _context.ProgramAgendaTasks
                .Include(t => t.Event)
                .FirstOrDefaultAsync(t => t.Id == taskId && !t.IsDeleted && t.Event.AgencyId == agencyId && !t.Event.IsDeleted);
            if (task == null) return (false, "Görev bulunamadı.");

            task.AssignedPersonOrTeam = assigneeName.Trim();
            task.AssignedTargetType = targetType?.Trim();
            task.AssignedTargetId = targetId;
            task.TeamType = targetType == "Taseron" ? "Taseron" : "KendiEkibimiz";
            task.DispatchStatus = "Atandi";
            task.UpdatedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync();

            return (true, $"'{task.Title}' görevi '{task.AssignedPersonOrTeam}' kişisine atandı.");
        }

        public async Task<(bool Success, string Message)> MoveTaskOrderAsync(int agencyId, int taskId, int direction)
        {
            var task = await _context.ProgramAgendaTasks
                .Include(t => t.Event)
                .FirstOrDefaultAsync(t => t.Id == taskId && !t.IsDeleted && t.Event.AgencyId == agencyId && !t.Event.IsDeleted);

            if (task == null) return (false, "Görev bulunamadı.");

            string? slotHour = !string.IsNullOrWhiteSpace(task.ScheduledTime) && task.ScheduledTime.Length >= 2
                ? task.ScheduledTime.Substring(0, 2)
                : null;

            var sameDayTasks = await _context.ProgramAgendaTasks
                .Where(t => !t.IsDeleted && t.Event.AgencyId == agencyId && !t.Event.IsDeleted && t.DueDate.Date == task.DueDate.Date)
                .OrderBy(t => t.SortOrder)
                .ThenBy(t => t.Id)
                .ToListAsync();

            var sameSlot = sameDayTasks
                .Where(t => (slotHour == null && string.IsNullOrWhiteSpace(t.ScheduledTime))
                         || (slotHour != null && t.ScheduledTime != null && t.ScheduledTime.StartsWith(slotHour)))
                .ToList();

            // Sıraları 1..N normalize et
            for (int i = 0; i < sameSlot.Count; i++)
            {
                sameSlot[i].SortOrder = i + 1;
            }

            int idx = sameSlot.FindIndex(t => t.Id == task.Id);
            int targetIdx = idx + (direction < 0 ? -1 : 1);
            if (idx >= 0 && targetIdx >= 0 && targetIdx < sameSlot.Count)
            {
                int tmp = sameSlot[idx].SortOrder;
                sameSlot[idx].SortOrder = sameSlot[targetIdx].SortOrder;
                sameSlot[targetIdx].SortOrder = tmp;
                sameSlot[idx].UpdatedAt = DateTime.UtcNow;
                sameSlot[targetIdx].UpdatedAt = DateTime.UtcNow;
                await _context.SaveChangesAsync();
                return (true, $"Öncelik sırası güncellendi (#{sameSlot[idx].SortOrder}).");
            }

            return (true, "Sıra zaten sınırda.");
        }

        public async Task<(bool Success, string Message)> UpdateTaskNoteAsync(int agencyId, int taskId, string? taskNote)
        {
            var task = await _context.ProgramAgendaTasks
                .Include(t => t.Event)
                .FirstOrDefaultAsync(t => t.Id == taskId && !t.IsDeleted && t.Event.AgencyId == agencyId && !t.Event.IsDeleted);
            if (task == null) return (false, "Görev bulunamadı.");

            task.TaskNote = string.IsNullOrWhiteSpace(taskNote) ? null : taskNote.Trim();
            task.UpdatedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync();
            return (true, "Görev açıklaması / notu kaydedildi.");
        }

        public async Task<(bool Success, string Message)> UpdateTemplatePhaseAndNextAsync(int agencyId, int templateId, string? phaseTag, int? nextTemplateId)
        {
            var tpl = await _context.ProgramAgendaTemplates
                .FirstOrDefaultAsync(t => t.Id == templateId && t.AgencyId == agencyId && !t.IsDeleted);
            if (tpl == null) return (false, "Şablon bulunamadı.");

            tpl.PhaseTag = string.IsNullOrWhiteSpace(phaseTag) ? null : phaseTag.Trim();
            tpl.NextTemplateId = (nextTemplateId.HasValue && nextTemplateId.Value > 0 && nextTemplateId.Value != tpl.Id)
                ? nextTemplateId.Value
                : null;
            tpl.UpdatedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync();
            return (true, "Şablon faz bilgisi ve sonraki aşama bağlantısı güncellendi.");
        }

        public async Task<(bool Created, string Message, ProgramAgendaTask Task)> CreateUnscheduledHandoffTaskAsync(
            int agencyId,
            string title,
            int? referenceId,
            string? referenceLabel,
            string? assignedRoleName,
            string? taskNote,
            string? handoffSource,
            string? targetTemplateKeyword = null,
            int? explicitPendingTemplateId = null)
        {
            // Aynı proje ve aynı başlık/şablon için zaten tarih bekleyen açık kart varsa tekrar oluşturma
            var existingPending = await _context.ProgramAgendaTasks
                .Include(t => t.Event)
                .FirstOrDefaultAsync(t =>
                    !t.IsDeleted &&
                    t.IsUnscheduled &&
                    t.Status == "Bekliyor" &&
                    t.Event.AgencyId == agencyId &&
                    !t.Event.IsDeleted &&
                    t.Event.ReferenceId == referenceId &&
                    ((explicitPendingTemplateId.HasValue && t.PendingTemplateId == explicitPendingTemplateId.Value) || t.Title == title.Trim()));

            if (existingPending != null)
            {
                return (false, "Şantiye şefinin ajandasında bu iş zaten tarihlenmeyi bekliyor.", existingPending);
            }

            int? pendingTplId = explicitPendingTemplateId;
            if (!pendingTplId.HasValue && !string.IsNullOrWhiteSpace(targetTemplateKeyword))
            {
                bool hasAnyTpl = await _context.ProgramAgendaTemplates
                    .AnyAsync(t => t.AgencyId == agencyId && !t.IsDeleted && t.ModuleCategory == "Santiye");
                if (!hasAnyTpl)
                {
                    await SeedSampleTemplatesForAgencyAsync(agencyId, "Santiye");
                }
                var matchedTpl = await FindMatchingTemplateAsync(agencyId, targetTemplateKeyword, "Santiye");
                pendingTplId = matchedTpl?.Id;
            }

            var created = await CreateAdHocTaskAsync(
                agencyId,
                DateTime.Today,
                title,
                "Santiye",
                referenceId,
                referenceLabel,
                string.IsNullOrWhiteSpace(assignedRoleName) ? "Şantiye Şefi" : assignedRoleName,
                null,
                "KendiEkibimiz",
                "Gorev",
                "NormalPlan",
                null,
                null,
                null,
                null,
                false,
                null,
                0,
                null,
                null,
                null,
                taskNote,
                null,
                isUnscheduled: true,
                pendingTemplateId: pendingTplId,
                handoffSource: handoffSource);

            return (true, $"Şantiye şefine tarihsiz başlatma bildirimi gönderildi: '{created.Title}'.", created);
        }

        public async Task<(bool Success, string Message, DateTime TargetDate)> ScheduleUnscheduledTaskAsync(
            int agencyId,
            int taskId,
            DateTime startDate)
        {
            var task = await _context.ProgramAgendaTasks
                .Include(t => t.Event)
                .FirstOrDefaultAsync(t => t.Id == taskId && !t.IsDeleted && t.Event.AgencyId == agencyId && !t.Event.IsDeleted);
            if (task == null) return (false, "Görev bulunamadı.", startDate.Date);

            DateTime targetDay = startDate.Date;

            if (task.PendingTemplateId.HasValue && task.PendingTemplateId.Value > 0)
            {
                var tpl = await _context.ProgramAgendaTemplates
                    .FirstOrDefaultAsync(t => t.Id == task.PendingTemplateId.Value && t.AgencyId == agencyId && !t.IsDeleted);
                if (tpl != null)
                {
                    var ev = await CreateEventFromTemplateAsync(
                        agencyId,
                        tpl.Id,
                        targetDay,
                        tpl.Name.Split('(')[0].Trim(),
                        task.Event.TargetModule,
                        task.Event.ReferenceId,
                        task.Event.ReferenceLabel,
                        task.AssignedPersonOrTeam,
                        null);

                    task.IsUnscheduled = false;
                    task.Status = "Tamamlandi";
                    task.CompletedAt = DateTime.UtcNow;
                    task.ResultNote = $"{targetDay:dd.MM.yyyy} tarihinde prosedür başlatıldı ({ev?.Tasks.Count ?? 0} adım).";
                    task.UpdatedAt = DateTime.UtcNow;
                    await _context.SaveChangesAsync();
                    return (true, $"'{tpl.Name.Split('(')[0].Trim()}' {targetDay:dd.MM.yyyy} tarihine göre başlatıldı ({ev?.Tasks.Count ?? 0} adım takvime dizildi).", targetDay);
                }
            }

            task.IsUnscheduled = false;
            task.DueDate = targetDay;
            task.UpdatedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync();
            return (true, $"'{task.Title}' {targetDay:dd.MM.yyyy} tarihli ajandaya yerleştirildi.", targetDay);
        }

        public async Task<List<PhaseCatalogItemDto>> GetPhaseCatalogAsync(int agencyId, int? referenceId)
        {
            var result = new List<PhaseCatalogItemDto>();
            var seenTitles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            static int ResolveFlowOrder(string? tagOrName)
            {
                string s = (tagOrName ?? "").Trim();
                if (s.Length >= 2 && char.IsDigit(s[0]) && char.IsDigit(s[1]) && int.TryParse(s.Substring(0, 2), out int n))
                    return n;
                string low = s.ToLowerInvariant();
                if (low.Contains("yıkım hazırlık") || low.Contains("yikim hazirlik")) return 1;
                if (low.Contains("çevre kapan") || low.Contains("cevre kapan")) return 2;
                if (low.Contains("yıkım") || low.Contains("yikim")) return 3;
                if (low.Contains("hafriyat") || low.Contains("iksa") || low.Contains("kazık") || low.Contains("kazik")) return 4;
                if (low.Contains("grobeton") || low.Contains("temel") || low.Contains("subasman")) return 5;
                if (low.Contains("kalıp") || low.Contains("kalip")) return 6;
                if (low.Contains("demir")) return 7;
                if (low.Contains("beton")) return 8;
                if (low.Contains("duvar") || low.Contains("çatı") || low.Contains("cati") || low.Contains("cephe") || low.Contains("mantolama")) return 9;
                if (low.Contains("sıva öncesi") || low.Contains("siva oncesi") || low.Contains("basınç") || low.Contains("tesisat") || low.Contains("su testi")) return 10;
                if (low.Contains("ince") || low.Contains("seramik") || low.Contains("boya") || low.Contains("iskan") || low.Contains("teslim")) return 11;
                return 50;
            }

            static string StageGroupLabel(int order, string? customTag) => order switch
            {
                1 => "01. Yıkım Hazırlık (Evrak & Kesimler)",
                2 => "02. Çevre Kapanması",
                3 => "03. Yıkım İcra",
                4 => "04. Hafriyat, İksa & Zemin",
                5 => "05. Temel, Topraklama & Subasman",
                6 => "06. Kalıp & Kalıp İçi Tesisat / Elektrik",
                7 => "07. Demir İşçiliği",
                8 => "08. Beton Dökümü & Kürlenme",
                9 => "09. Duvar, Çatı & Dış Cephe",
                10 => "10. Sıva Öncesi Tesisat, Elektrik & Su Testi",
                11 => "11. İnce İşler, Son Montaj & İskan",
                _ => string.IsNullOrWhiteSpace(customTag) ? "⚙️ Diğer Şantiye Prosedürleri" : customTag
            };

            // 1. Kullanıcının kendi tanımladığı / hazır prosedürler — kesin akış sırasıyla (01..11)
            var templates = await _context.ProgramAgendaTemplates
                .AsNoTracking()
                .Include(t => t.Steps.Where(s => !s.IsDeleted))
                .Where(t => t.AgencyId == agencyId && !t.IsDeleted && t.ModuleCategory == "Santiye")
                .ToListAsync();

            foreach (var tpl in templates)
            {
                string cleanName = tpl.Name.Split('(')[0].Trim();
                int ord = ResolveFlowOrder(!string.IsNullOrWhiteSpace(tpl.PhaseTag) ? tpl.PhaseTag : cleanName);
                seenTitles.Add(cleanName);
                seenTitles.Add(tpl.Name.Trim());
                result.Add(new PhaseCatalogItemDto
                {
                    PhaseOrder = ord,
                    PhaseLabel = StageGroupLabel(ord, tpl.PhaseTag),
                    Title = cleanName,
                    DefaultNote = tpl.Description,
                    SourceKind = "Prosedur",
                    HasProcedure = true,
                    TemplateId = tpl.Id,
                    StepCount = tpl.Steps.Count,
                    IsGatekeeper = tpl.Steps.Any(s => s.IsMandatoryGate || s.RequiresResult)
                });
            }

            // 2. Temiz Şantiye Akış İstasyonları (Prosedürü henüz açılmamışsa bile yazmadan seçilebilsin; çift kayıt yok, 1.1.A kodu yok)
            var cleanStations = new (int Order, string Title, string Note, bool IsGate)[]
            {
                (1, "Yıkım Hazırlık (Asbest, Ruhsat & Kesimler)", "Asbest raporu, belediye yıkım ruhsatı ve elektrik/su/doğalgaz kesimleri tamam mı?", true),
                (2, "Çevre Kapanması", "DXF çevre uzunluğu kadar sac/direk depoda var mı? Montaj & İSG tabelaları.", true),
                (3, "Yıkıma Başlanacak", "T-3 Çevre kapanması, sulama/toz bastırma ve günlük hafriyat çıkışı.", false),
                (4, "Hafriyat, İksa & Zemin", "Haritacı aplikasyon & iksa projesi hazırsa hafriyat / fore kazık başlar.", true),
                (5, "Temel, Topraklama & Subasman", "Grobeton, bohçalama, temel demiri + topraklama/drenaj, temel betonu ve subasman vizesi.", true),
                (6, "Kalıp & Kalıp İçi Tesisat / Elektrik", "Kalıp bitince tesisat kovan/rezervasyonları ve elektrik kalıp içi borulaması girer.", true),
                (7, "Demir İşçiliği", "DXF/depo demir kontrolü, çekme testi numunesi, bağlama & paspayı 1. göz onayı.", true),
                (8, "Beton Dökümü", "Santral randevusu, yol izni, vibratör, numune & 2. göz şef paspayı kontrolü.", true),
                (9, "Duvar, Çatı & Dış Cephe", "Kaba temizlik, tuğla/ytong duvar, çatı su testi ve iskele İSG onayıyla mantolama.", true),
                (10, "Sıva Öncesi Tesisat, Elektrik & Su Testi", "Basınç testi ve ıslak hacim 24 saat göllendirme testi geçmeden sıva/şap atılmaz.", true),
                (11, "İnce İşler, Son Montaj & İskan", "Sıva, şap, müşteri seçimi, seramik/boya/dolap, pano/vitrifiye montajı ve İskan.", false)
            };

            foreach (var st in cleanStations)
            {
                string shortTitle = st.Title.Split('(')[0].Trim();
                bool alreadyRepresented = result.Any(r => r.PhaseOrder == st.Order && r.HasProcedure) || !seenTitles.Add(shortTitle);
                if (alreadyRepresented) continue;

                result.Add(new PhaseCatalogItemDto
                {
                    PhaseOrder = st.Order,
                    PhaseLabel = StageGroupLabel(st.Order, null),
                    Title = st.Title,
                    DefaultNote = st.Note,
                    SourceKind = "AkisIstasyonu",
                    IsGatekeeper = st.IsGate
                });
            }

            // 3. Seçili Şantiyeye Özel Kalemler (Yalnızca kısa özet olarak sonda; ana akışı bozmaz)
            if (referenceId.HasValue && referenceId.Value > 0)
            {
                var projItems = await _context.ConstructionBudgetItems
                    .AsNoTracking()
                    .Where(b => b.ConstructionProjectId == referenceId.Value && !b.IsDeleted)
                    .OrderBy(b => b.PhaseCategory)
                    .ThenBy(b => b.Id)
                    .Take(15)
                    .ToListAsync();

                foreach (var pi in projItems)
                {
                    if (string.IsNullOrWhiteSpace(pi.ItemName) || !seenTitles.Add(pi.ItemName.Trim()))
                        continue;
                    result.Add(new PhaseCatalogItemDto
                    {
                        PhaseOrder = 90,
                        PhaseLabel = "📁 Projeye Özel Kalemler",
                        Title = pi.ItemName.Trim(),
                        DefaultNote = !string.IsNullOrWhiteSpace(pi.Description)
                            ? pi.Description
                            : (pi.Quantity > 0 ? $"Proje Miktarı: {pi.Quantity:N2} {pi.Unit}" : null),
                        SourceKind = "ProjeKalemi"
                    });
                }
            }

            return result.OrderBy(x => x.PhaseOrder).ThenByDescending(x => x.HasProcedure ? 1 : 0).ThenBy(x => x.Title).ToList();
        }

        public async Task<SiteMaterialSnapshotDto> GetSiteMaterialSnapshotAsync(int agencyId, int? referenceId)
        {
            var snap = new SiteMaterialSnapshotDto
            {
                HasProject = referenceId.HasValue && referenceId.Value > 0,
                ProjectId = referenceId
            };

            if (referenceId.HasValue && referenceId.Value > 0)
            {
                snap.DxfDemands = await _context.ProjectMaterialDemands
                    .AsNoTracking()
                    .Include(d => d.MasterMaterial)
                    .Where(d => d.ProjectId == referenceId.Value && !d.IsDeleted)
                    .OrderBy(d => d.IsDeliveredToSite ? 1 : 0)
                    .ThenBy(d => d.MasterMaterial.MaterialName)
                    .Select(d => new SiteMaterialDemandRow
                    {
                        MaterialName = d.MasterMaterial != null ? d.MasterMaterial.MaterialName : "Proje Malzemesi",
                        Quantity = d.TotalRequiredQuantity,
                        Unit = d.MasterMaterial != null ? d.MasterMaterial.BaseUnit : "Adet",
                        IsOrdered = d.IsOrdered,
                        IsDeliveredToSite = d.IsDeliveredToSite
                    })
                    .Take(12)
                    .ToListAsync();
            }

            snap.WarehouseStocks = await _context.InventoryItems
                .AsNoTracking()
                .Include(i => i.Warehouse)
                .Where(i => !i.IsDeleted && i.Quantity > 0 && i.Warehouse != null
                         && (i.Warehouse.AgencyId == agencyId || (referenceId.HasValue && i.Warehouse.ConstructionProjectId == referenceId.Value)))
                .OrderByDescending(i => referenceId.HasValue && i.Warehouse.ConstructionProjectId == referenceId.Value ? 1 : 0)
                .ThenBy(i => i.Name)
                .Select(i => new SiteStockRow
                {
                    WarehouseName = i.Warehouse.Name,
                    IsSiteWarehouse = referenceId.HasValue && i.Warehouse.ConstructionProjectId == referenceId.Value,
                    ItemName = i.Name,
                    Quantity = i.Quantity,
                    Unit = i.Unit,
                    Status = i.CurrentStatus
                })
                .Take(12)
                .ToListAsync();

            var quotesQuery = _context.B2BQuoteRequests
                .AsNoTracking()
                .Include(q => q.Items)
                .Where(q => !q.IsDeleted && q.RequesterAgencyId == agencyId);

            if (referenceId.HasValue && referenceId.Value > 0)
            {
                quotesQuery = quotesQuery.Where(q => q.SourceReferenceId == referenceId.Value || q.SourceReferenceId == 0);
            }

            var quotes = await quotesQuery
                .OrderByDescending(q => q.CreatedAt)
                .Take(10)
                .ToListAsync();

            var quoteIds = quotes.Select(q => q.Id).ToList();
            var receiptByQuote = quoteIds.Any()
                ? await _context.InventoryReceipts
                    .AsNoTracking()
                    .Where(r => !r.IsDeleted && r.B2BQuoteRequestId.HasValue && quoteIds.Contains(r.B2BQuoteRequestId.Value))
                    .Select(r => new { QuoteId = r.B2BQuoteRequestId!.Value, r.Status, r.SupplierName })
                    .ToListAsync()
                : new();

            foreach (var q in quotes)
            {
                var rec = receiptByQuote.FirstOrDefault(r => r.QuoteId == q.Id);
                bool isDecided = q.Status == "Awarded" || q.Status == "Completed" || q.Status == "Approved" || rec != null;
                snap.QuoteRequests.Add(new SiteQuoteRow
                {
                    QuoteId = q.Id,
                    Title = q.Title,
                    Status = q.Status,
                    IsDecided = isDecided,
                    SupplierSummary = rec?.SupplierName,
                    ItemCount = q.Items?.Count ?? 0,
                    Deadline = q.Deadline
                });
            }

            return snap;
        }

        public async Task<int> SeedSampleTemplatesForAgencyAsync(int agencyId, string? targetModule = null)
        {
            bool santiyeOnly = string.Equals(targetModule, "Santiye", StringComparison.OrdinalIgnoreCase);
            var existingNames = await _context.ProgramAgendaTemplates
                .Where(t => t.AgencyId == agencyId && !t.IsDeleted)
                .Select(t => t.Name)
                .ToListAsync();

            int added = 0;

            if (!existingNames.Any(n => n.Contains("Beton Dökümü")))
            {
                var beton = new ProgramAgendaTemplate
                {
                    AgencyId = agencyId,
                    Name = "Beton Dökümü (Kapsamlı T-4..T+28 Prosedürü)",
                    ModuleCategory = "Santiye",
                    PhaseTag = "Faz 3: Kaba Yapı",
                    Description = "Santral randevusu, belediye yol kapama izni, kalıp/demir/paspayı ikinci göz otokontrolü, numune & vibratör, iklim duyarlı kürlenme ve 7/28 gün test dallanması."
                };

                beton.Steps.Add(new ProgramAgendaTemplateStep
                {
                    StepOrder = 1, OffsetDays = -4, CategoryName = "Ekipman", StepType = "Gorev",
                    Title = "Beton santrali rezervasyonu, pompa ve m³ tarih teyidi",
                    DefaultRoleName = "Satın Alma / Şef", RequiredEquipmentOrAsset = "Beton Pompası + Transmikser Sırası",
                    Instructions = "Rezervasyon onay kodu ve ilk mikser çıkış saatini kesinleştirin."
                });
                beton.Steps.Add(new ProgramAgendaTemplateStep
                {
                    StepOrder = 2, OffsetDays = -3, CategoryName = "ResmiIzin", StepType = "Kontrol", IsMandatoryGate = true,
                    Title = "Pompa yolu kapatacak mı? Belediye / Zabıta yol kapama prosedürü kontrolü",
                    DefaultRoleName = "Şantiye Şefi", RequiredEquipmentOrAsset = "Trafik Konisi, Yol Kapama İzni",
                    Instructions = "Sokak kapanacaksa belediye ve zabıta başvurusunu 3 gün önceden tamamlayın."
                });
                beton.Steps.Add(new ProgramAgendaTemplateStep
                {
                    StepOrder = 3, OffsetDays = -1, CategoryName = "KaliteTest", StepType = "Kontrol", IsMandatoryGate = true,
                    Title = "Demir & paspayı kontrolü, numune kalıpları/etiketler ve vibratör (yedek dahil) testi",
                    DefaultRoleName = "Şef / Formen / Yapı Denetim", RequiredEquipmentOrAsset = "6'lı Numune Kalıbı, Etiket, 2 Adet Vibratör",
                    Instructions = "Tesisat kovanları sabitlendi mi, vibratörler çalışıyor mu sahada kontrol edin."
                });
                beton.Steps.Add(new ProgramAgendaTemplateStep
                {
                    StepOrder = 4, OffsetDays = 0, CategoryName = "Operasyon", StepType = "Gorev",
                    Title = "Beton Dökümü, Slump (Çökme) Testi & Küp Numune Alımı",
                    DefaultRoleName = "Beton Ekibi + Şef", RequiredEquipmentOrAsset = "Slump Hunisi, Numune Kalıpları",
                    Instructions = "Transmiksere kesinlikle su ekletmeyin; irsaliyeleri saklayın."
                });
                beton.Steps.Add(new ProgramAgendaTemplateStep
                {
                    StepOrder = 5, OffsetDays = 1, CategoryName = "Operasyon", StepType = "Gorev",
                    Title = "Beton kürlenme ve düzenli sulama takibi (7 gün)",
                    DefaultRoleName = "Saha Personeli",
                    WeatherConditionRule = "Sıcak (>28°C) veya rüzgarlı havada günde en az 3 kez sulama / kür membranı; soğukta (<5°C) don örtüsü kullanın."
                });

                var step7Day = new ProgramAgendaTemplateStep
                {
                    StepOrder = 6, OffsetDays = 7, CategoryName = "KaliteTest", StepType = "Kontrol", IsMandatoryGate = true,
                    RequiresResult = true, ExpectedResultDays = 2,
                    Title = "7 Günlük Beton Test Numunesinin Laboratuvara Gönderilmesi ve Sonuç Takibi",
                    DefaultRoleName = "Kalite / Laboratuvar Sorumlusu", RequiredEquipmentOrAsset = "Etiketli 7 Günlük Numune Küpleri"
                };
                step7Day.Rules.Add(new ProgramAgendaStepRule
                {
                    TriggerOutcome = "Olumsuz", ActionType = "SonrakiAdimiDurdur", ActionOffsetDays = 0,
                    ActionTitle = "7 Günlük Beton Sonucu Olumsuz — Üst Kat İmalatını Durdur & Yapı Denetim / Müellife Bildir",
                    TargetRoleName = "Şantiye Şefi + Patron",
                    ActionNotes = "28 günlük kırım sonucu ve gerekiyorsa karot/Schmidt çekici raporu alınmadan üst kat kalıbına geçilmez."
                });
                step7Day.Rules.Add(new ProgramAgendaStepRule
                {
                    TriggerOutcome = "Olumsuz", ActionType = "YeniGorevAc", ActionOffsetDays = 21,
                    ActionTitle = "28 Günlük Nihai Kırım Testi & Karot Alımı Takibi",
                    TargetRoleName = "Laboratuvar / Yapı Denetim",
                    ActionNotes = "7 günlük numune sınır altında kaldığı için 28 günlük nihai testi acil öncelikli izleyin."
                });
                beton.Steps.Add(step7Day);

                beton.Steps.Add(new ProgramAgendaTemplateStep
                {
                    StepOrder = 7, OffsetDays = 28, CategoryName = "KaliteTest", StepType = "Kontrol", RequiresResult = true,
                    Title = "28 Günlük Nihai Beton Basınç Raporu & İskan Arşivine Ekleme",
                    DefaultRoleName = "Kalite / Laboratuvar Sorumlusu"
                });

                _context.ProgramAgendaTemplates.Add(beton);
                added++;
            }

            if (!existingNames.Any(n => n.Contains("Grobeton")))
            {
                var gro = new ProgramAgendaTemplate
                {
                    AgencyId = agencyId,
                    Name = "Grobeton & Temel Demiri Ön Hazırlık Prosedürü",
                    ModuleCategory = "Santiye",
                    Description = "Zemin mıcır siparişi, demir siparişi, demir çekme testi ve temel altı drenaj kontrolü."
                };
                gro.Steps.Add(new ProgramAgendaTemplateStep
                {
                    StepOrder = 1, OffsetDays = -5, CategoryName = "KaliteTest", StepType = "Kontrol", RequiresResult = true, ExpectedResultDays = 2,
                    Title = "Demir siparişi ve şantiyeye inen demirden çekme/bükme lab testi numunesi",
                    DefaultRoleName = "Satın Alma / Lab", RequiredEquipmentOrAsset = "Her Çaptan (Q8-Q26) Çekme Numunesi",
                    Rules = new List<ProgramAgendaStepRule>
                    {
                        new ProgramAgendaStepRule
                        {
                            TriggerOutcome = "Olumsuz", ActionType = "SonrakiAdimiDurdur", ActionOffsetDays = 0,
                            ActionTitle = "Demir Çekme Testi Olumsuz — İmalatı Durdur & Tedarikçiye İade Süreci Başlat",
                            TargetRoleName = "Şantiye Şefi + Satın Alma"
                        }
                    }
                });
                gro.Steps.Add(new ProgramAgendaTemplateStep
                {
                    StepOrder = 2, OffsetDays = -3, CategoryName = "Operasyon", StepType = "Gorev",
                    Title = "Zemin altı blokaj / drenaj mıcır siparişi ve serim kotu kontrolü",
                    DefaultRoleName = "Satın Alma / Hafriyat"
                });
                gro.Steps.Add(new ProgramAgendaTemplateStep
                {
                    StepOrder = 3, OffsetDays = 0, CategoryName = "Operasyon", StepType = "Gorev",
                    Title = "Mastarlı C20/25 Grobeton Dökümü & Bohçalama Yüzey Tesviyesi",
                    DefaultRoleName = "Grobeton Ekibi"
                });
                _context.ProgramAgendaTemplates.Add(gro);
                added++;
            }

            if (!santiyeOnly && !existingNames.Any(n => n.Contains("Genel Kurul")))
            {
                var gk = new ProgramAgendaTemplate
                {
                    AgencyId = agencyId,
                    Name = "Apartman / Site Genel Kurul Prosedürü",
                    ModuleCategory = "BinaYonetimi",
                    Description = "Kat Mülkiyeti Kanunu'na göre T-15 davet tebliği, toplantı günü tutanağı ve T+3 karar defteri işlemi."
                };
                gk.Steps.Add(new ProgramAgendaTemplateStep
                {
                    StepOrder = 1, OffsetDays = -15, CategoryName = "ResmiIzin", StepType = "Gorev", IsMandatoryGate = true,
                    Title = "Maliklere 15 gün önceden yazılı / imzalı Genel Kurul Çağrı Tebligatı gönderimi",
                    DefaultRoleName = "Bina Yöneticisi"
                });
                gk.Steps.Add(new ProgramAgendaTemplateStep
                {
                    StepOrder = 2, OffsetDays = -1, CategoryName = "Idari", StepType = "Kontrol",
                    Title = "Hazirun cetveli, işletme projesi taslağı ve vekaletname belgelerinin hazırlanması",
                    DefaultRoleName = "Bina Yöneticisi"
                });
                gk.Steps.Add(new ProgramAgendaTemplateStep
                {
                    StepOrder = 3, OffsetDays = 0, CategoryName = "Idari", StepType = "Gorev", RequiresResult = true,
                    Title = "Kat Malikleri Genel Kurul Toplantısı (Çoğunluk & Oylama)",
                    DefaultRoleName = "Divan & Bina Yöneticisi",
                    Rules = new List<ProgramAgendaStepRule>
                    {
                        new ProgramAgendaStepRule
                        {
                            TriggerOutcome = "Olumsuz", ActionType = "YeniGorevAc", ActionOffsetDays = 7,
                            ActionTitle = "Çoğunluk Sağlanamadı — 2. Genel Kurul Oturumunu (Çoğunluk Şartsız) Planla",
                            TargetRoleName = "Bina Yöneticisi"
                        }
                    }
                });
                gk.Steps.Add(new ProgramAgendaTemplateStep
                {
                    StepOrder = 4, OffsetDays = 3, CategoryName = "Idari", StepType = "Gorev",
                    Title = "Kararların karar defterine işlenip katılmayan maliklere ilanı",
                    DefaultRoleName = "Bina Yöneticisi"
                });
                _context.ProgramAgendaTemplates.Add(gk);
                added++;
            }

            if (!santiyeOnly && !existingNames.Any(n => n.Contains("Kira Sözleşmesi")))
            {
                var kira = new ProgramAgendaTemplate
                {
                    AgencyId = agencyId,
                    Name = "Kiracı Sözleşme Yenileme & Tahliye Takip Prosedürü",
                    ModuleCategory = "KiraciTakibi",
                    Description = "Sözleşme bitişinden 30 gün önce TÜFE/yenileme bildirimi, T-7 teslim kontrolü ve T+3 depozito mutabakatı."
                };
                kira.Steps.Add(new ProgramAgendaTemplateStep
                {
                    StepOrder = 1, OffsetDays = -30, CategoryName = "Idari", StepType = "Kontrol", RequiresResult = true,
                    Title = "TÜFE artış oranı hesaplama ve kiracıyla yenileme / tahliye teyidi",
                    DefaultRoleName = "Mülk / Kiracı Sorumlusu",
                    Rules = new List<ProgramAgendaStepRule>
                    {
                        new ProgramAgendaStepRule
                        {
                            TriggerOutcome = "Olumsuz", ActionType = "YeniGorevAc", ActionOffsetDays = 1,
                            ActionTitle = "Kiracı Yenilemede Anlaşmazlık — Hukuk / Arabuluculuk Sürecini Başlat",
                            TargetRoleName = "Mülk Sahibi / Avukat"
                        }
                    }
                });
                kira.Steps.Add(new ProgramAgendaTemplateStep
                {
                    StepOrder = 2, OffsetDays = -7, CategoryName = "Operasyon", StepType = "Gorev",
                    Title = "Tahliye edilecekse daire demirbaş ve boya durumu ön kontrol randevusu",
                    DefaultRoleName = "Mülk / Kiracı Sorumlusu"
                });
                kira.Steps.Add(new ProgramAgendaTemplateStep
                {
                    StepOrder = 3, OffsetDays = 0, CategoryName = "Operasyon", StepType = "Kontrol", IsMandatoryGate = true,
                    Title = "Anahtar teslimi, elektrik/su/doğalgaz sayaç son okuma ve tutanak imzası",
                    DefaultRoleName = "Mülk / Kiracı Sorumlusu"
                });
                kira.Steps.Add(new ProgramAgendaTemplateStep
                {
                    StepOrder = 4, OffsetDays = 3, CategoryName = "Idari", StepType = "Gorev",
                    Title = "Aidat ve hasar mahsuplaşması sonrası depozito iadesi / portföy ilanı açma",
                    DefaultRoleName = "Finans / Emlak Sorumlusu"
                });
                _context.ProgramAgendaTemplates.Add(kira);
                added++;
            }

            if (added > 0)
            {
                await _context.SaveChangesAsync();
            }

            // Zincirleme 11 İstasyonlu Şantiye İş Akışı (01..11 — Her biri kendi Öncesi / Anında / Sonrası ve Eksikse Geri Dönüş kuralıyla)
            var existingMap = await _context.ProgramAgendaTemplates
                .Include(t => t.Steps.Where(s => !s.IsDeleted))
                .Where(t => t.AgencyId == agencyId && !t.IsDeleted)
                .ToListAsync();

            // Eski "Beton Dökümü" varsa faz etiketini temiz 08'e çek
            var betonExisting = existingMap.FirstOrDefault(t => t.Name.Contains("Beton Dökümü"));
            if (betonExisting != null && (string.IsNullOrWhiteSpace(betonExisting.PhaseTag) || betonExisting.PhaseTag.StartsWith("Faz")))
            {
                betonExisting.PhaseTag = "08. Beton Dökümü";
            }

            // 02. Çevre Kapanması
            var cevreTpl = existingMap.FirstOrDefault(t => t.Name.Contains("Çevre Kapanması"));
            if (cevreTpl == null)
            {
                cevreTpl = new ProgramAgendaTemplate
                {
                    AgencyId = agencyId,
                    Name = "Çevre Kapanması (T-2 Malzeme Kontrolü & T=0 Montaj)",
                    ModuleCategory = "Santiye",
                    PhaseTag = "02. Çevre Kapanması",
                    Description = "T-2 gün DXF/Depo/Satın Alma malzeme kontrolü ve T=0 çevre sac/direk/ikaz montajı."
                };
                var cevreMatStep = new ProgramAgendaTemplateStep
                {
                    StepOrder = 1, OffsetDays = -2, CategoryName = "Operasyon", StepType = "Kontrol",
                    IsMandatoryGate = true, RequiresResult = true, ExpectedResultDays = 1,
                    Title = "Çevre kapama malzemeleri depoda / elimizde var mı? (DXF & Satın Alma Kontrolü)",
                    DefaultRoleName = "Satın Alma / Şef",
                    RequiredEquipmentOrAsset = "Trapez Sac, Kutu Profil Direk, Emniyet Şeridi, İSG Levhaları",
                    Instructions = "Satıra tıklayıp DXF çevre uzunluğunu ve depo stoğunu kontrol edin. Karara bağlandıysa tedarikçiyi arayıp teslimat gününü kesinleştirin; eksikse B2B Fiyat Al / Karar Masasına gönderin."
                };
                cevreMatStep.Rules.Add(new ProgramAgendaStepRule
                {
                    TriggerOutcome = "Olumsuz", ActionType = "YeniGorevAc", ActionOffsetDays = 0,
                    ActionTitle = "Çevre Kapama Malzemesi Eksik — B2B Fiyat İste & Karar Masasına Dön",
                    TargetRoleName = "Satın Alma / Patron",
                    ActionNotes = "Depoda eksik çıkan trapez sac/direk kalemleri için B2B Satın Alma veya Karar Masasına dönün."
                });
                cevreTpl.Steps.Add(cevreMatStep);
                cevreTpl.Steps.Add(new ProgramAgendaTemplateStep
                {
                    StepOrder = 2, OffsetDays = 0, CategoryName = "ISG", StepType = "Kontrol", IsMandatoryGate = true,
                    Title = "Çevre kapanması montajı, İSG uyarı tabelaları ve gece aydınlatması kontrolü",
                    DefaultRoleName = "İSG Uzmanı / Saha Ekibi",
                    RequiredEquipmentOrAsset = "İkaz Levhası, Gece Aydınlatma Projektörü, Çöp Konteyneri",
                    Instructions = "Yaya yolu emniyeti sağlandı mı, tabela ve aydınlatmalar takıldı mı fotoğraflı teyit edin."
                });
                _context.ProgramAgendaTemplates.Add(cevreTpl);
                await _context.SaveChangesAsync();
                added++;
            }
            else if (cevreTpl.PhaseTag?.StartsWith("Faz") == true) { cevreTpl.PhaseTag = "02. Çevre Kapanması"; }

            // 11. İnce İşler, Son Montaj & İskan (önden ekle ki 10 ona bağlanabilsin)
            var inceTpl = existingMap.FirstOrDefault(t => t.Name.Contains("İnce İşler"));
            if (inceTpl == null)
            {
                inceTpl = new ProgramAgendaTemplate
                {
                    AgencyId = agencyId,
                    Name = "İnce İşler, Son Montaj & İskan",
                    ModuleCategory = "Santiye",
                    PhaseTag = "11. İnce İşler & İskan",
                    Description = "Sıva, şap, müşteri kaplama seçimleri, son mekanik/elektrik montajları ve İskan teslimi."
                };
                var musteriStep = new ProgramAgendaTemplateStep
                {
                    StepOrder = 1, OffsetDays = -7, CategoryName = "Idari", StepType = "Kontrol", IsMandatoryGate = true, RequiresResult = true,
                    Title = "Kaba/alçı sıva, şap & Müşteri seramik/parke/dolap seçimleri netleşti mi?",
                    DefaultRoleName = "Şantiye Şefi / Müşteri Temsilcisi",
                    Instructions = "Müşteri seçimi onaylı değilse kaplama ve dolap imalatı başlatılmaz; Karar Masası veya Satışa dönün."
                };
                musteriStep.Rules.Add(new ProgramAgendaStepRule
                {
                    TriggerOutcome = "Olumsuz", ActionType = "YeniGorevAc", ActionOffsetDays = 0,
                    ActionTitle = "Müşteri Seçimi Eksik — Satış / Karar Masasına Dön",
                    TargetRoleName = "Patron / Müşteri Temsilcisi"
                });
                inceTpl.Steps.Add(musteriStep);
                inceTpl.Steps.Add(new ProgramAgendaTemplateStep
                {
                    StepOrder = 2, OffsetDays = -3, CategoryName = "Operasyon", StepType = "Gorev",
                    Title = "Seramik, parke, iç cephe boya, mutfak dolabı ve iç kapı montajları",
                    DefaultRoleName = "İnce İşler Taşeronları",
                    Instructions = "Şap nem kontrolü yapılmadan parkeye geçmeyin."
                });
                inceTpl.Steps.Add(new ProgramAgendaTemplateStep
                {
                    StepOrder = 3, OffsetDays = -1, CategoryName = "Operasyon", StepType = "Kontrol", IsMandatoryGate = true,
                    Title = "Ana elektrik panosu, priz/anahtar, vitrifiye, kombi/VRF & yangın/asansör son montajları",
                    DefaultRoleName = "Elektrik & Mekanik Ekipleri",
                    Instructions = "Topraklama ölçümü, kaçak akım rölesi ve kombi/yangın testlerini tamamlayın."
                });
                inceTpl.Steps.Add(new ProgramAgendaTemplateStep
                {
                    StepOrder = 4, OffsetDays = 0, CategoryName = "ResmiIzin", StepType = "Kontrol", IsMandatoryGate = true,
                    Title = "İnce temizlik, enerji/su/gaz nihai açılışı, İskan ve daire teslim tutanağı",
                    DefaultRoleName = "Şantiye Şefi / Resmi İşler",
                    Instructions = "Evrak & Ruhsat masasından İskan ve abonelik açılışlarını tamamlayıp teslim edin."
                });
                _context.ProgramAgendaTemplates.Add(inceTpl);
                await _context.SaveChangesAsync();
                added++;
            }

            // 10. Sıva Öncesi Tesisat, Elektrik & Su Testi
            var sivaOncesiTpl = existingMap.FirstOrDefault(t => t.Name.Contains("Sıva Öncesi"));
            if (sivaOncesiTpl == null)
            {
                sivaOncesiTpl = new ProgramAgendaTemplate
                {
                    AgencyId = agencyId,
                    Name = "Sıva Öncesi Tesisat, Elektrik & Su Testi",
                    ModuleCategory = "Santiye",
                    PhaseTag = "10. Sıva Öncesi Tesisat & Test",
                    NextTemplateId = inceTpl.Id,
                    Description = "Duvar içi kablo/borulama, basınç testi ve 24 saat ıslak hacim su testi — geçmeden sıva/şap atılmaz."
                };
                sivaOncesiTpl.Steps.Add(new ProgramAgendaTemplateStep
                {
                    StepOrder = 1, OffsetDays = -3, CategoryName = "Operasyon", StepType = "Gorev",
                    Title = "Sıhhi/Isıtma/Doğalgaz borulaması ve duvar içi elektrik kasa & kablolama",
                    DefaultRoleName = "Mekanik & Elektrik Ekipleri",
                    Instructions = "Tüm tesisat ve kablo güzergahlarının sıva öncesi fotoğraflı kaydını alın."
                });
                var basincStep = new ProgramAgendaTemplateStep
                {
                    StepOrder = 2, OffsetDays = -1, CategoryName = "KaliteTest", StepType = "Kontrol", IsMandatoryGate = true, RequiresResult = true,
                    Title = "Tesisat basınç testi (manometreli) geçti mi?",
                    DefaultRoleName = "Mekanik Ekibi / Şef",
                    Instructions = "Kaçak varsa sıva kesinlikle başlatılmaz, tesisatçıya düzeltme görevi açılır."
                };
                basincStep.Rules.Add(new ProgramAgendaStepRule
                {
                    TriggerOutcome = "Olumsuz", ActionType = "SonrakiAdimiDurdur", ActionOffsetDays = 0,
                    ActionTitle = "Tesisat Basınç Testi Olumsuz — Tesisat Ekibine Dön (Sıva Durduruldu)",
                    TargetRoleName = "Mekanik Ekibi + Şantiye Şefi"
                });
                sivaOncesiTpl.Steps.Add(basincStep);
                var suYalitimStep = new ProgramAgendaTemplateStep
                {
                    StepOrder = 3, OffsetDays = 0, CategoryName = "KaliteTest", StepType = "Kontrol", IsMandatoryGate = true, RequiresResult = true,
                    Title = "Islak hacim su yalıtımı + 24 saat göllendirme testi geçti mi?",
                    DefaultRoleName = "Şantiye Şefi / İzolasyon",
                    Instructions = "24 saat su testi onaylandığında sıradaki aşama olan 'İnce İşler, Son Montaj & İskan' planlanır."
                };
                suYalitimStep.Rules.Add(new ProgramAgendaStepRule
                {
                    TriggerOutcome = "Olumsuz", ActionType = "SonrakiAdimiDurdur", ActionOffsetDays = 0,
                    ActionTitle = "Su Yalıtım Testinde Kaçak — İzolasyona Dön (Şap & Seramik Durduruldu)",
                    TargetRoleName = "İzolasyon Ekibi + Şef"
                });
                sivaOncesiTpl.Steps.Add(suYalitimStep);
                _context.ProgramAgendaTemplates.Add(sivaOncesiTpl);
                await _context.SaveChangesAsync();
                added++;
            }

            // 09. Duvar, Çatı & Dış Cephe
            var duvarCatiTpl = existingMap.FirstOrDefault(t => t.Name.Contains("Duvar, Çatı"));
            if (duvarCatiTpl == null)
            {
                duvarCatiTpl = new ProgramAgendaTemplate
                {
                    AgencyId = agencyId,
                    Name = "Duvar, Çatı & Dış Cephe",
                    ModuleCategory = "Santiye",
                    PhaseTag = "09. Duvar, Çatı & Cephe",
                    NextTemplateId = sivaOncesiTpl.Id,
                    Description = "Malzeme DXF/Depo/B2B kontrolü, iskele İSG kapısı, duvar örümü, çatı su yalıtımı ve mantolama."
                };
                var matDuvarStep = new ProgramAgendaTemplateStep
                {
                    StepOrder = 1, OffsetDays = -3, CategoryName = "Operasyon", StepType = "Kontrol", RequiresResult = true,
                    Title = "Tuğla/Ytong & Çatı/Mantolama malzemesi depoda / siparişte hazır mı?",
                    DefaultRoleName = "Satın Alma / Şef",
                    Instructions = "DXF metrajını ve depo stoğunu kontrol edin; yoksa B2B Fiyat Al veya Karar Masasına taşıyın."
                };
                matDuvarStep.Rules.Add(new ProgramAgendaStepRule
                {
                    TriggerOutcome = "Olumsuz", ActionType = "YeniGorevAc", ActionOffsetDays = 0,
                    ActionTitle = "Duvar/Çatı Malzemesi Eksik — B2B Fiyat Al & Sipariş Geç",
                    TargetRoleName = "Satın Alma"
                });
                duvarCatiTpl.Steps.Add(matDuvarStep);
                duvarCatiTpl.Steps.Add(new ProgramAgendaTemplateStep
                {
                    StepOrder = 2, OffsetDays = -1, CategoryName = "ISG", StepType = "Kontrol", IsMandatoryGate = true,
                    Title = "Kaba temizlik (şaftlara moloz dökülmez) & Dış cephe iskele İSG onayı",
                    DefaultRoleName = "İSG Uzmanı / Saha Ekibi",
                    Instructions = "İskele ankrajları ve korkuluklar onaylanmadan dış cephe ekibi çıkamaz."
                });
                duvarCatiTpl.Steps.Add(new ProgramAgendaTemplateStep
                {
                    StepOrder = 3, OffsetDays = 0, CategoryName = "Operasyon", StepType = "Kontrol", RequiresResult = true,
                    Title = "Duvar örümü, çatı yağmur/su yalıtım testi & dış cephe mantolama tamamlandı mı?",
                    DefaultRoleName = "Duvar / Çatı / Cephe Ekipleri",
                    Instructions = "Tamamlandığında sıradaki aşama olan 'Sıva Öncesi Tesisat, Elektrik & Su Testi' açılır."
                });
                _context.ProgramAgendaTemplates.Add(duvarCatiTpl);
                await _context.SaveChangesAsync();
                added++;
            }

            if (betonExisting != null && !betonExisting.NextTemplateId.HasValue)
            {
                betonExisting.NextTemplateId = duvarCatiTpl.Id;
            }

            // 07. Demir İşçiliği (Kullanıcının boş "Demir işçiliğine başlanacak" şablonu varsa içine doldur!)
            var demirTpl = existingMap.FirstOrDefault(t => t.Name.IndexOf("Demir işçiliğine", StringComparison.OrdinalIgnoreCase) >= 0 || t.Name.Contains("Demir İşçiliği"));
            if (demirTpl == null)
            {
                demirTpl = new ProgramAgendaTemplate
                {
                    AgencyId = agencyId,
                    Name = "Demir İşçiliği (Öncesi, Çekme Testi & Paspayı Onayı)",
                    ModuleCategory = "Santiye",
                    PhaseTag = "07. Demir İşçiliği",
                    NextTemplateId = betonExisting?.Id,
                    Description = "Demir DXF/B2B sipariş kontrolü, çekme testi, elektrik/tesisat borusunu ezmeden bağlama ve Beton öncesi 1. göz onayı."
                };
                _context.ProgramAgendaTemplates.Add(demirTpl);
                await _context.SaveChangesAsync();
                added++;
            }
            else
            {
                demirTpl.PhaseTag = "07. Demir İşçiliği";
                if (!demirTpl.NextTemplateId.HasValue && betonExisting != null) demirTpl.NextTemplateId = betonExisting.Id;
            }

            if (!demirTpl.Steps.Any())
            {
                var dMat = new ProgramAgendaTemplateStep
                {
                    StepOrder = 1, OffsetDays = -3, CategoryName = "Operasyon", StepType = "Kontrol", RequiresResult = true,
                    Title = "Demir metrajı (DXF), depo & B2B satın alma / sevkiyat teyidi",
                    DefaultRoleName = "Satın Alma / Şef",
                    Instructions = "Satıra tıklayıp DXF demir metrajını ve B2B sipariş durumunu kontrol edin; yoksa fiyat isteyin."
                };
                dMat.Rules.Add(new ProgramAgendaStepRule
                {
                    TriggerOutcome = "Olumsuz", ActionType = "YeniGorevAc", ActionOffsetDays = 0,
                    ActionTitle = "Demir Siparişi Eksik — B2B Fiyat Al & Karar Masasına Taşı",
                    TargetRoleName = "Satın Alma / Patron"
                });
                demirTpl.Steps.Add(dMat);

                var dTest = new ProgramAgendaTemplateStep
                {
                    StepOrder = 2, OffsetDays = -1, CategoryName = "KaliteTest", StepType = "Kontrol", IsMandatoryGate = true, RequiresResult = true,
                    Title = "Şantiyeye inen demirden çekme/bükme laboratuvar numunesi sonucu olumlu mu?",
                    DefaultRoleName = "Kalite / Laboratuvar Sorumlusu",
                    RequiredEquipmentOrAsset = "Her Çaptan (Q8–Q26) Çekme Numunesi",
                    Instructions = "Lab testi olumsuzsa demir bağlanmaz, tedarikçiye iade başlatılır."
                };
                dTest.Rules.Add(new ProgramAgendaStepRule
                {
                    TriggerOutcome = "Olumsuz", ActionType = "SonrakiAdimiDurdur", ActionOffsetDays = 0,
                    ActionTitle = "Demir Çekme Testi Olumsuz — İmalatı Durdur & Tedarikçiye İade Et",
                    TargetRoleName = "Şantiye Şefi + Satın Alma"
                });
                demirTpl.Steps.Add(dTest);

                demirTpl.Steps.Add(new ProgramAgendaTemplateStep
                {
                    StepOrder = 3, OffsetDays = 0, CategoryName = "Operasyon", StepType = "Gorev",
                    Title = "Demir bağlama, etriye sıklaştırma & tesisat/elektrik borularını ezmeden paspayı yerleşimi",
                    DefaultRoleName = "Demir Taşeronu",
                    Instructions = "Kalıp içi elektrik ve tesisat kovanlarına zarar verilmeden üst hasır ve paspayı tamamlanır."
                });
                demirTpl.Steps.Add(new ProgramAgendaTemplateStep
                {
                    StepOrder = 4, OffsetDays = 1, CategoryName = "KaliteTest", StepType = "Kontrol", IsMandatoryGate = true, RequiresResult = true,
                    Title = "Demir & Paspayı Bitti (1. Kademe Ustabaşı + Yapı Denetim Onayı)",
                    DefaultRoleName = "Demir Taşeronu / Yapı Denetim",
                    Instructions = "Onaylandığında sıradaki aşama olan 'Beton Dökümü' (2. kademe şef kontrolüyle) planlanır."
                });
                added++;
            }

            // 06. Kalıp & Kalıp İçi Tesisat / Elektrik
            var kalipMep = existingMap.FirstOrDefault(t => t.Name.Contains("Kalıp, Demir") || t.Name.Contains("Kalıp & Kalıp İçi"));
            if (kalipMep == null)
            {
                kalipMep = new ProgramAgendaTemplate
                {
                    AgencyId = agencyId,
                    Name = "Kalıp & Kalıp İçi Tesisat / Elektrik Hazırlığı",
                    ModuleCategory = "Santiye",
                    PhaseTag = "06. Kalıp & Kalıp İçi MEP",
                    NextTemplateId = demirTpl.Id,
                    Description = "Kalıp bitince tesisat kovanları ve elektrik kalıp içi borulaması devreye girer; onay sonrası Demir İşçiliği aşamasına geçer."
                };
                kalipMep.Steps.Add(new ProgramAgendaTemplateStep
                {
                    StepOrder = 1, OffsetDays = -2, CategoryName = "Operasyon", StepType = "Gorev",
                    Title = "Kolon, perde ve döşeme kalıbı kurulumu (+ Santral ön beton randevusu)",
                    DefaultRoleName = "Kalıpçıbaşı / Taşeron",
                    Instructions = "Kalıp bitiş gününe yaklaşırken santralle ön tarih konuşulur; tesisat ve elektrik ekiplerine haber verilir."
                });
                var tesStep = new ProgramAgendaTemplateStep
                {
                    StepOrder = 2, OffsetDays = -1, CategoryName = "Operasyon", StepType = "Kontrol", IsMandatoryGate = true, RequiresResult = true,
                    Title = "Tesisat boru geçiş rezervasyonları (kovan & şaft boşlukları) sabitlendi mi?",
                    DefaultRoleName = "Mekanik / Tesisat Ekibi",
                    Instructions = "Beton dökülmeden pis/temiz su geçiş boruları sabitleme kapısı — eksikse üst demir kapanmaz."
                };
                tesStep.Rules.Add(new ProgramAgendaStepRule
                {
                    TriggerOutcome = "Olumsuz", ActionType = "SonrakiAdimiDurdur", ActionOffsetDays = 0,
                    ActionTitle = "Tesisat Geçiş Rezervasyonu Eksik — Tesisat Ekibine Dön",
                    TargetRoleName = "Mekanik / Tesisat Ekibi"
                });
                kalipMep.Steps.Add(tesStep);

                var elekStep = new ProgramAgendaTemplateStep
                {
                    StepOrder = 3, OffsetDays = 0, CategoryName = "Operasyon", StepType = "Kontrol", IsMandatoryGate = true, RequiresResult = true,
                    Title = "Elektrik kalıp içi borulama, buat ve kasa çıkışları tamamlandı mı?",
                    DefaultRoleName = "Elektrik Ekibi",
                    Instructions = "Onaylandığında sıradaki aşama olan 'Demir İşçiliği' (çekme testi ve paspayı) başlatılır."
                };
                elekStep.Rules.Add(new ProgramAgendaStepRule
                {
                    TriggerOutcome = "Olumsuz", ActionType = "SonrakiAdimiDurdur", ActionOffsetDays = 0,
                    ActionTitle = "Elektrik Kalıp İçi Borulaması Eksik — Elektrik Ekibine Dön",
                    TargetRoleName = "Elektrik Ekibi"
                });
                kalipMep.Steps.Add(elekStep);
                _context.ProgramAgendaTemplates.Add(kalipMep);
                await _context.SaveChangesAsync();
                added++;
            }
            else
            {
                kalipMep.PhaseTag = "06. Kalıp & Kalıp İçi MEP";
                if (!kalipMep.NextTemplateId.HasValue) kalipMep.NextTemplateId = demirTpl.Id;
            }

            // 05. Temel, Topraklama & Subasman
            var temelTpl = existingMap.FirstOrDefault(t => t.Name.Contains("Temel, Topraklama"));
            if (temelTpl == null)
            {
                temelTpl = new ProgramAgendaTemplate
                {
                    AgencyId = agencyId,
                    Name = "Temel, Topraklama & Subasman Vizesi",
                    ModuleCategory = "Santiye",
                    PhaseTag = "05. Temel & Subasman",
                    NextTemplateId = kalipMep.Id,
                    Description = "Grobeton, bohçalama yalıtımı, temel demiri + topraklama + drenaj, temel betonu ve belediye subasman vizesi."
                };
                temelTpl.Steps.Add(new ProgramAgendaTemplateStep
                {
                    StepOrder = 1, OffsetDays = -3, CategoryName = "Operasyon", StepType = "Gorev",
                    Title = "Mıcır blokaj, grobeton ve temel bohçalama su yalıtımı",
                    DefaultRoleName = "Hafriyat / İzolasyon Ekibi",
                    Instructions = "Bohçalama yalıtımının yırtılmaması için grobeton yüzeyi mastarlı pürüzsüz olur."
                });
                temelTpl.Steps.Add(new ProgramAgendaTemplateStep
                {
                    StepOrder = 2, OffsetDays = -1, CategoryName = "KaliteTest", StepType = "Kontrol", IsMandatoryGate = true,
                    Title = "Temel demiri, paspayı + Temel topraklama şeridi + Alt drenaj (Yapı Denetim Onayı)",
                    DefaultRoleName = "Demir + Elektrik Ekibi + Yapı Denetim",
                    Instructions = "Topraklama şeridi bağlanmadan ve yapı denetim onaylamadan temel betonu dökülmez."
                });
                temelTpl.Steps.Add(new ProgramAgendaTemplateStep
                {
                    StepOrder = 3, OffsetDays = 0, CategoryName = "Operasyon", StepType = "Gorev",
                    Title = "Temel betonu dökümü & sulama/kürlenme",
                    DefaultRoleName = "Beton Ekibi + Şef",
                    WeatherConditionRule = "Sıcak havada (>28°C) günde en az 3 kez sulama; <5°C ise don koruma örtüsü."
                });
                var vizeStep = new ProgramAgendaTemplateStep
                {
                    StepOrder = 4, OffsetDays = 7, CategoryName = "ResmiIzin", StepType = "Kontrol", IsMandatoryGate = true, RequiresResult = true,
                    Title = "Belediye Subasman Vizesi alındı mı?",
                    DefaultRoleName = "Şantiye Şefi / Teknik Ofis",
                    Instructions = "Vize alınmadıysa Resmi Evrak / Belediyeye dönün; onaylandığında 'Kalıp & Kalıp İçi Tesisat/Elektrik' aşamasına geçin."
                };
                vizeStep.Rules.Add(new ProgramAgendaStepRule
                {
                    TriggerOutcome = "Olumsuz", ActionType = "SonrakiAdimiDurdur", ActionOffsetDays = 0,
                    ActionTitle = "Subasman Vizesi Eksik — Belediye / Evrak Masasına Dön (1. Kat Filizleri Bekler)",
                    TargetRoleName = "Teknik Ofis / Şantiye Şefi"
                });
                temelTpl.Steps.Add(vizeStep);
                _context.ProgramAgendaTemplates.Add(temelTpl);
                await _context.SaveChangesAsync();
                added++;
            }

            // 04. Hafriyat, İksa & Zemin
            var iksaTpl = existingMap.FirstOrDefault(t => t.Name.Contains("Hafriyat, İksa"));
            if (iksaTpl == null)
            {
                iksaTpl = new ProgramAgendaTemplate
                {
                    AgencyId = agencyId,
                    Name = "Hafriyat, İksa & Zemin (Fore Kazık)",
                    ModuleCategory = "Santiye",
                    PhaseTag = "04. Hafriyat & İksa",
                    NextTemplateId = temelTpl.Id,
                    Description = "Haritacı aplikasyon ve iksa projesi kontrolü sonrası hafriyat & zemin iyileştirme akışı."
                };
                var aplikStep = new ProgramAgendaTemplateStep
                {
                    StepOrder = 1, OffsetDays = -4, CategoryName = "ResmiIzin", StepType = "Kontrol", IsMandatoryGate = true, RequiresResult = true,
                    Title = "Haritacı aplikasyon ölçümü & Zemin/İksa projesi hazır mı?",
                    DefaultRoleName = "Teknik Ofis / Şantiye Şefi",
                    Instructions = "Sınır kotları haritacı tarafından işaretlenmeden ve zemin etüdü onaylanmadan kazı başlamaz; eksikse Evrak / Teknik Ofise dönün."
                };
                aplikStep.Rules.Add(new ProgramAgendaStepRule
                {
                    TriggerOutcome = "Olumsuz", ActionType = "SonrakiAdimiDurdur", ActionOffsetDays = 0,
                    ActionTitle = "Aplikasyon / İksa Projesi Eksik — Teknik Ofis & Evrak Masasına Dön",
                    TargetRoleName = "Teknik Ofis / Şantiye Şefi"
                });
                iksaTpl.Steps.Add(aplikStep);
                iksaTpl.Steps.Add(new ProgramAgendaTemplateStep
                {
                    StepOrder = 2, OffsetDays = -2, CategoryName = "Ekipman", StepType = "Gorev",
                    Title = "İksa / Fore Kazık ekibi, malzeme & iş makinesi teyidi",
                    DefaultRoleName = "Şantiye Şefi / Satın Alma",
                    Instructions = "Fore kazık makinesi ve beton/demir sevkiyat takvimini doğrulayın."
                });
                iksaTpl.Steps.Add(new ProgramAgendaTemplateStep
                {
                    StepOrder = 3, OffsetDays = 0, CategoryName = "Operasyon", StepType = "Kontrol", RequiresResult = true,
                    Title = "Hafriyat kazısı, İksa/Kazık imalatı & döküm fişleri tamamlandı mı?",
                    DefaultRoleName = "Hafriyat & İksa Taşeronu",
                    Instructions = "Tamamlandığında sıradaki aşama olan 'Temel, Topraklama & Subasman Vizesi' planlanır."
                });
                _context.ProgramAgendaTemplates.Add(iksaTpl);
                await _context.SaveChangesAsync();
                added++;
            }

            // 03. Yıkıma Başlanacak (T-3 Çevre Kapanması zincirli + Bitince 04'e geçer)
            var yikimIcrTpl = existingMap.FirstOrDefault(t => t.Name.Contains("Yıkıma Başlanacak"));
            if (yikimIcrTpl == null)
            {
                yikimIcrTpl = new ProgramAgendaTemplate
                {
                    AgencyId = agencyId,
                    Name = "Yıkıma Başlanacak (Saha İcra)",
                    ModuleCategory = "Santiye",
                    PhaseTag = "03. Yıkım İcra",
                    NextTemplateId = iksaTpl.Id,
                    Description = "Bürokrasi bittikten sonra açılan saha yıkım akışı: T-3 Çevre Kapanması zinciri, İSG/sulama ve günlük yıkım kontrolü."
                };
                yikimIcrTpl.Steps.Add(new ProgramAgendaTemplateStep
                {
                    StepOrder = 1, OffsetDays = -3, CategoryName = "ISG", StepType = "Gorev",
                    Title = "Çevre Kapanması (Zincirli Prosedür — T-5 Malzeme Kontrolü dahil)",
                    DefaultRoleName = "Şantiye Şefi",
                    LinkedSubTemplateId = cevreTpl.Id,
                    Instructions = "Bu adım bağlı olduğu Çevre Kapanması (ve 2 gün öncesindeki malzeme kontrolü) adımlarını otomatik açar."
                });
                yikimIcrTpl.Steps.Add(new ProgramAgendaTemplateStep
                {
                    StepOrder = 2, OffsetDays = -1, CategoryName = "ISG", StepType = "Kontrol", IsMandatoryGate = true,
                    Title = "Yıkım öncesi son İSG kontrolü, toz bastırma su hattı ve komşu bina tutanağı",
                    DefaultRoleName = "İSG Uzmanı / Şef",
                    RequiredEquipmentOrAsset = "Arazöz / Sulama Hortumu, Komşu Bina Çatlak Tutanakları",
                    Instructions = "Yıkım makinesi sahaya inmeden hatların kesik olduğundan ve sulama suyunun hazır olduğundan emin olun."
                });
                yikimIcrTpl.Steps.Add(new ProgramAgendaTemplateStep
                {
                    StepOrder = 3, OffsetDays = 0, CategoryName = "Operasyon", StepType = "Kontrol", RequiresResult = true,
                    Title = "Yıkıma Başlanacak — Günlük yıkım, sulama ve hafriyat çıkışı tamam mı?",
                    DefaultRoleName = "Yıkım Taşeronu / Şef",
                    Instructions = "Yıkım bittiğinde sıradaki aşama olan 'Hafriyat, İksa & Zemin' tarihini açabilirsiniz."
                });
                _context.ProgramAgendaTemplates.Add(yikimIcrTpl);
                await _context.SaveChangesAsync();
                added++;
            }
            else
            {
                if (yikimIcrTpl.PhaseTag?.StartsWith("Faz") == true || string.IsNullOrWhiteSpace(yikimIcrTpl.PhaseTag))
                    yikimIcrTpl.PhaseTag = "03. Yıkım İcra";
                if (!yikimIcrTpl.NextTemplateId.HasValue) yikimIcrTpl.NextTemplateId = iksaTpl.Id;
            }

            // Çevre Kapanması bitince Yıkıma Başlanacak önerilsin
            if (!cevreTpl.NextTemplateId.HasValue)
                cevreTpl.NextTemplateId = yikimIcrTpl.Id;

            // 01. Yıkım Hazırlık (Evrak & Kesimler -> Bitince 02. Çevre Kapanması'na geçer)
            var yikimHaz = existingMap.FirstOrDefault(t => t.Name.Contains("Yıkım Hazırlık"));
            if (yikimHaz == null)
            {
                yikimHaz = new ProgramAgendaTemplate
                {
                    AgencyId = agencyId,
                    Name = "Yıkım Hazırlık (Evrak, Kesimler & Anlaşma)",
                    ModuleCategory = "Santiye",
                    PhaseTag = "01. Yıkım Hazırlık",
                    NextTemplateId = cevreTpl.Id,
                    Description = "Asbest raporu, elektrik/su/doğalgaz kesimleri ve yıkım firması anlaşması. Bitince Çevre Kapanması başlatılır."
                };
                yikimHaz.Steps.Add(new ProgramAgendaTemplateStep
                {
                    StepOrder = 1, OffsetDays = -7, CategoryName = "ResmiIzin", StepType = "Kontrol", IsMandatoryGate = true, RequiresResult = true,
                    Title = "Asbest envanter raporu & Belediye yıkım ruhsatı hazır mı?",
                    DefaultRoleName = "Şantiye Şefi / Teknik Ofis",
                    Instructions = "Eksikse Evrak & Ruhsat Masasına dönüp sorumlusuna tarih kurun.",
                    Rules = new List<ProgramAgendaStepRule>
                    {
                        new ProgramAgendaStepRule
                        {
                            TriggerOutcome = "Olumsuz", ActionType = "SonrakiAdimiDurdur", ActionOffsetDays = 0,
                            ActionTitle = "Asbest / Yıkım Ruhsatı Eksik — Evrak & Ruhsat Masasına Dön",
                            TargetRoleName = "Teknik Ofis / Şef"
                        }
                    }
                });
                yikimHaz.Steps.Add(new ProgramAgendaTemplateStep
                {
                    StepOrder = 2, OffsetDays = -5, CategoryName = "ResmiIzin", StepType = "Kontrol", IsMandatoryGate = true, RequiresResult = true,
                    Title = "Elektrik, su ve doğalgaz abonelik kapatma & hat kesim belgeleri alındı mı?",
                    DefaultRoleName = "Şantiye Şefi",
                    Instructions = "BEDAŞ, İSKİ ve İGDAŞ kesim yazıları alınmadan makine sokulmaz; eksikse Evrak Masasına dönün.",
                    Rules = new List<ProgramAgendaStepRule>
                    {
                        new ProgramAgendaStepRule
                        {
                            TriggerOutcome = "Olumsuz", ActionType = "SonrakiAdimiDurdur", ActionOffsetDays = 0,
                            ActionTitle = "Hat Kesim Belgesi Eksik — Evrak & Abonelik Takibine Dön",
                            TargetRoleName = "Şantiye Şefi"
                        }
                    }
                });
                yikimHaz.Steps.Add(new ProgramAgendaTemplateStep
                {
                    StepOrder = 3, OffsetDays = -3, CategoryName = "Idari", StepType = "Gorev",
                    Title = "Yıkım firması anlaşması, döküm sahası izni ve saha sorumlusu ataması",
                    DefaultRoleName = "Patron / Şantiye Şefi",
                    Instructions = "Anlaşma yapılınca yıkım ekibi şefini görevlere atayın."
                });
                yikimHaz.Steps.Add(new ProgramAgendaTemplateStep
                {
                    StepOrder = 4, OffsetDays = 0, CategoryName = "ResmiIzin", StepType = "Kontrol", IsMandatoryGate = true, RequiresResult = true,
                    Title = "Yıkım Hazırlık Tamamlandı — Tüm kesim & ruhsat onayları hazır mı?",
                    DefaultRoleName = "Şantiye Şefi",
                    Instructions = "Olumlu işaretlendiğinde sıradaki aşama olan 'Çevre Kapanması' tarihini planlayabilirsiniz."
                });
                _context.ProgramAgendaTemplates.Add(yikimHaz);
                added++;
            }
            else
            {
                if (yikimHaz.PhaseTag?.StartsWith("Faz") == true || string.IsNullOrWhiteSpace(yikimHaz.PhaseTag))
                    yikimHaz.PhaseTag = "01. Yıkım Hazırlık";
                if (!yikimHaz.NextTemplateId.HasValue) yikimHaz.NextTemplateId = cevreTpl.Id;
            }

            // Grobeton da 05 numaraya temiz gruplansın
            var groExisting = existingMap.FirstOrDefault(t => t.Name.Contains("Grobeton"));
            if (groExisting != null && string.IsNullOrWhiteSpace(groExisting.PhaseTag))
            {
                groExisting.PhaseTag = "05. Temel & Subasman";
            }

            await _context.SaveChangesAsync();
            return added;
        }
    }

    public class PhaseCatalogItemDto
    {
        public int PhaseOrder { get; set; } = 99;
        public string PhaseLabel { get; set; } = "";
        public string Title { get; set; } = "";
        public string? DefaultNote { get; set; }
        public string SourceKind { get; set; } = "FazHavuzu";
        public bool HasProcedure { get; set; }
        public int? TemplateId { get; set; }
        public int StepCount { get; set; }
        public bool IsGatekeeper { get; set; }
    }

    public class SiteMaterialSnapshotDto
    {
        public bool HasProject { get; set; }
        public int? ProjectId { get; set; }
        public List<SiteMaterialDemandRow> DxfDemands { get; set; } = new();
        public List<SiteStockRow> WarehouseStocks { get; set; } = new();
        public List<SiteQuoteRow> QuoteRequests { get; set; } = new();
    }

    public class SiteMaterialDemandRow
    {
        public string MaterialName { get; set; } = "";
        public decimal Quantity { get; set; }
        public string Unit { get; set; } = "";
        public bool IsOrdered { get; set; }
        public bool IsDeliveredToSite { get; set; }
    }

    public class SiteStockRow
    {
        public string WarehouseName { get; set; } = "";
        public bool IsSiteWarehouse { get; set; }
        public string ItemName { get; set; } = "";
        public decimal Quantity { get; set; }
        public string Unit { get; set; } = "";
        public string Status { get; set; } = "";
    }

    public class AgendaGarageCatalogDto
    {
        public List<OwnVehicleOptionDto> OwnVehicles { get; set; } = new();
        public List<PastRentalOptionDto> PastRentals { get; set; } = new();
    }

    public class OwnVehicleOptionDto
    {
        public int VehicleId { get; set; }
        public string PlateNumber { get; set; } = "";
        public string VehicleType { get; set; } = "";
        public string? BrandModel { get; set; }
        public decimal CurrentHours { get; set; }
    }

    public class PastRentalOptionDto
    {
        public string LogId { get; set; } = "";
        public string MachineCategory { get; set; } = "";
        public string SupplierOrOperator { get; set; } = "";
        public string? PlateNumber { get; set; }
        public string? SupplierPhone { get; set; }
        public string DurationType { get; set; } = "Saat";
        public decimal UnitRate { get; set; }
        public DateTime LastRentalDate { get; set; }
    }

    public class SiteQuoteRow
    {
        public int QuoteId { get; set; }
        public string Title { get; set; } = "";
        public string Status { get; set; } = "";
        public bool IsDecided { get; set; }
        public string? SupplierSummary { get; set; }
        public int ItemCount { get; set; }
        public DateTime Deadline { get; set; }
    }
}
