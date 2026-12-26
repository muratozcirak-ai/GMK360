using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using GMK360.Core.Entities.Construction;
using GMK360.Core.Entities.ProgramAgenda;
using GMK360.Data.Contexts;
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
            string? paymentRecipient)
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

            if (costAmount.HasValue && costAmount.Value > 0)
            {
                task.CostAmount = costAmount.Value;
                task.CostType = string.IsNullOrWhiteSpace(costType) ? "SahaKasasi" : costType.Trim();
                if (!string.IsNullOrWhiteSpace(paymentRecipient)) task.PaymentRecipient = paymentRecipient.Trim();
                task.PaymentStatus = task.CostType == "OdemeTalimati" ? "OnayBekliyor" : (task.CostType == "SahaKasasi" ? "Odendi" : "Bekliyor");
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
            }
            else if (task.Event.Status == "Tamamlandi")
            {
                task.Event.Status = "Aktif";
                task.Event.UpdatedAt = DateTime.UtcNow;
                await _context.SaveChangesAsync();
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
            string? beforePhotoPath = null)
        {
            string mod = string.IsNullOrWhiteSpace(targetModule) ? "Santiye" : targetModule.Trim();
            string? cleanTime = NormalizeTime(scheduledTime);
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

            if (matchedTpl != null && matchedTpl.Steps.Any())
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
                    string? paymentStatus = cleanCost.HasValue
                        ? (normalizedCostType == "OdemeTalimati" ? "OnayBekliyor" : (normalizedCostType == "SahaKasasi" ? "Odendi" : "Bekliyor"))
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

                    await _context.SaveChangesAsync();
                    int backgroundCount = ev.Tasks.Count(t => t.Id != mainTask.Id);
                    return (true, matchedTpl.Name, backgroundCount, mainTask);
                }
            }

            var adhocTask = await CreateAdHocTaskAsync(
                agencyId, dueDate, title, mod, referenceId, referenceLabel,
                assignedRoleName, assignedPersonOrTeam, teamType, stepType,
                rootCauseCategory, rootCauseNote, costAmount, costType, paymentRecipient, requiresResult,
                cleanTime, sortOrder, reminderMinutesBefore, assignedTargetType, assignedTargetId, taskNote, beforePhotoPath);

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
            string? beforePhotoPath = null)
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
            string? paymentStatus = cleanCost.HasValue
                ? (normalizedCostType == "OdemeTalimati" ? "OnayBekliyor" : (normalizedCostType == "SahaKasasi" ? "Odendi" : "Bekliyor"))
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

        public async Task<(bool Success, string Message)> UpdatePaymentStatusAsync(int agencyId, int taskId, string paymentStatus)
        {
            var task = await _context.ProgramAgendaTasks
                .Include(t => t.Event)
                .FirstOrDefaultAsync(t => t.Id == taskId && !t.IsDeleted && t.Event.AgencyId == agencyId && !t.Event.IsDeleted);

            if (task == null) return (false, "Görev bulunamadı.");
            task.PaymentStatus = string.IsNullOrWhiteSpace(paymentStatus) ? "Odendi" : paymentStatus.Trim();
            task.UpdatedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync();
            return (true, $"Ödeme durumu '{task.PaymentStatus}' olarak güncellendi.");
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

        public async Task<List<PhaseCatalogItemDto>> GetPhaseCatalogAsync(int agencyId, int? referenceId)
        {
            var result = new List<PhaseCatalogItemDto>();
            var seenTitles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            static string MapBudgetPhaseLabel(BudgetPhaseCategory cat) => cat switch
            {
                BudgetPhaseCategory.ResmiEvraklarVeProsedurler => "Faz 0: Resmi Evrak & İzin",
                BudgetPhaseCategory.YikimVeZeminHazirligi => "Faz 1: Yıkım & Zemin",
                BudgetPhaseCategory.TemelVeAltYapi => "Faz 2: Temel & Altyapı",
                BudgetPhaseCategory.KabaInsaatKarkas => "Faz 3: Kaba Yapı",
                BudgetPhaseCategory.CatiVeDisCephe => "Faz 4: Çatı & Cephe",
                BudgetPhaseCategory.InceIslerIcMekan => "Faz 5: İnce İşler",
                BudgetPhaseCategory.ElektrikVeZayifAkim => "Faz 7: Elektrik & Zayıf Akım",
                BudgetPhaseCategory.MekanikTesisatVeMakine => "Faz 6: Mekanik & Tesisat",
                BudgetPhaseCategory.PeyzajVeTeslim => "Faz 8: Peyzaj & Teslim",
                _ => "Diğer İnşaat İşleri"
            };

            static string MapWorkflowPhaseLabel(string? phaseCategory, string? taskName)
            {
                string tn = (taskName ?? "").ToLowerInvariant();
                if (tn.Contains("tesisat") || tn.Contains("yangın")) return "Faz 6: Mekanik & Tesisat";
                if (tn.Contains("elektrik")) return "Faz 7: Elektrik & Zayıf Akım";
                return (phaseCategory ?? "").Trim() switch
                {
                    "Temel" => "Faz 2: Temel & Altyapı",
                    "TipKat" => "Faz 3: Kaba Yapı",
                    "Cati" => "Faz 4: Çatı & Cephe",
                    _ => "Faz 5: İnce İşler"
                };
            }

            // 1. Önce kullanıcının kendi tanımladığı Prosedürlü Şablonlar (T-X adımları tetikler)
            var templates = await _context.ProgramAgendaTemplates
                .AsNoTracking()
                .Include(t => t.Steps.Where(s => !s.IsDeleted))
                .Where(t => t.AgencyId == agencyId && !t.IsDeleted && t.ModuleCategory == "Santiye")
                .OrderBy(t => t.PhaseTag ?? "Z")
                .ThenBy(t => t.Name)
                .ToListAsync();

            foreach (var tpl in templates)
            {
                string cleanName = tpl.Name.Split('(')[0].Trim();
                seenTitles.Add(cleanName);
                seenTitles.Add(tpl.Name.Trim());
                result.Add(new PhaseCatalogItemDto
                {
                    PhaseLabel = string.IsNullOrWhiteSpace(tpl.PhaseTag) ? "⚙️ Hazır Prosedürler" : tpl.PhaseTag,
                    Title = cleanName,
                    DefaultNote = tpl.Description,
                    SourceKind = "Prosedur",
                    HasProcedure = true,
                    TemplateId = tpl.Id,
                    StepCount = tpl.Steps.Count
                });
            }

            // 2. Eski Faz İş Akışı Şablonları (WorkflowTemplates — Deneyim notu ve Kontrol kapısı bilgisiyle)
            var wfList = await _context.WorkflowTemplates
                .AsNoTracking()
                .Where(w => !w.IsDeleted)
                .OrderBy(w => w.PhaseCategory)
                .ThenBy(w => w.StepOrder)
                .ToListAsync();

            foreach (var wf in wfList)
            {
                if (string.IsNullOrWhiteSpace(wf.TaskName) || !seenTitles.Add(wf.TaskName.Trim()))
                    continue;
                result.Add(new PhaseCatalogItemDto
                {
                    PhaseLabel = MapWorkflowPhaseLabel(wf.PhaseCategory, wf.TaskName),
                    Title = wf.TaskName.Trim(),
                    DefaultNote = wf.ExperienceNote,
                    SourceKind = "IsAkisi",
                    IsGatekeeper = wf.IsGatekeeper
                });
            }

            // 3. Global Faz 1..8 Şablon Havuzu (SystemPhaseTemplates)
            var sysPhases = await _context.SystemPhaseTemplates
                .AsNoTracking()
                .Where(s => !s.IsDeleted)
                .OrderBy(s => s.PhaseCategory)
                .ThenBy(s => s.SubCategory)
                .ToListAsync();

            foreach (var sp in sysPhases)
            {
                if (string.IsNullOrWhiteSpace(sp.ItemName) || !seenTitles.Add(sp.ItemName.Trim()))
                    continue;
                result.Add(new PhaseCatalogItemDto
                {
                    PhaseLabel = MapBudgetPhaseLabel(sp.PhaseCategory),
                    Title = sp.ItemName.Trim(),
                    DefaultNote = !string.IsNullOrWhiteSpace(sp.SubCategory) ? $"Alt Grup: {sp.SubCategory}" : null,
                    SourceKind = "FazHavuzu"
                });
            }

            // 4. Seçili Şantiyenin Faz 1..8 Bütçe / İş Kalemleri (ConstructionBudgetItems)
            if (referenceId.HasValue && referenceId.Value > 0)
            {
                var projItems = await _context.ConstructionBudgetItems
                    .AsNoTracking()
                    .Where(b => b.ConstructionProjectId == referenceId.Value && !b.IsDeleted)
                    .OrderBy(b => b.PhaseCategory)
                    .ThenBy(b => b.Id)
                    .ToListAsync();

                foreach (var pi in projItems)
                {
                    if (string.IsNullOrWhiteSpace(pi.ItemName) || !seenTitles.Add(pi.ItemName.Trim()))
                        continue;
                    result.Add(new PhaseCatalogItemDto
                    {
                        PhaseLabel = MapBudgetPhaseLabel(pi.PhaseCategory),
                        Title = pi.ItemName.Trim(),
                        DefaultNote = !string.IsNullOrWhiteSpace(pi.Description)
                            ? pi.Description
                            : (pi.Quantity > 0 ? $"Proje Miktarı: {pi.Quantity:N2} {pi.Unit}" : null),
                        SourceKind = "ProjeKalemi"
                    });
                }
            }

            // 5. Fallback / Faz 1..8 çekirdek kalemleri (veritabanı boş olsa bile seçmeli liste eksiksiz olsun)
            var coreCatalog = new (string Phase, string Title, string Note)[]
            {
                ("Faz 1: Yıkım & Zemin", "Asbest Raporu & Yıkım Ruhsatı", "Belediye ve Çevre Şehircilik onaylı asbest envanteri ve yıkım ruhsatı takibi."),
                ("Faz 1: Yıkım & Zemin", "Elektrik, Su & Doğalgaz Kesim İşlemleri", "BEDAŞ, İSKİ ve İGDAŞ abonelik kapatma ve hat kesim teyit belgeleri."),
                ("Faz 1: Yıkım & Zemin", "Çevre Kapanması (Trapez Sac / Direk / İkaz)", "DXF çevre uzunluğu kadar sac, direk, İSG şeridi, ikaz tabelası ve aydınlatma."),
                ("Faz 1: Yıkım & Zemin", "Çevre Kapama Malzemeleri Depo & Satın Alma Kontrolü", "Depo stoğu, DXF metrajı ve B2B satın alma karar durumu kontrolü."),
                ("Faz 1: Yıkım & Zemin", "Yıkım Firması Anlaşması & Döküm Sahası İzni", "Yıkım firması sözleşmesi, sorumlu ataması ve hafriyat/moloz döküm fişi."),
                ("Faz 1: Yıkım & Zemin", "Yıkıma Başlanacak", "Tüm kesim ve çevre kapama kapıları onaylandıktan sonra sahada yıkım başlangıcı."),
                ("Faz 2: Temel & Altyapı", "İksa / Fore Kazık İmalatı", "Komşu bina güvenliği ve zemin iyileştirme / fore kazık başlangıcı."),
                ("Faz 2: Temel & Altyapı", "Radye Temel Demiri & Topraklama", "Topraklama şeridi bağlandıktan sonra paspayı ve yapı denetim onayı."),
                ("Faz 3: Kaba Yapı", "Kalıp İşçiliği & Takviye Kontrolü", "Kalıp tamamlandığında tesisat ve elektrik rezervasyon ekiplerine geçiş açılır."),
                ("Faz 3: Kaba Yapı", "Tesisat Boru Geçiş Rezervasyonları (Kovan & Şaft)", "Beton dökülmeden pis/temiz su geçiş boruları ve şaft boşluklarını sabitle."),
                ("Faz 3: Kaba Yapı", "Elektrik Kalıp İçi Borulama & Buat Yerleşimi", "Üst demir kapanmadan kalıp içi elektrik boruları ve kasa/buat çıkışları kontrolü."),
                ("Faz 3: Kaba Yapı", "Beton Dökülecek", "Randevu teyidi, numune kalıpları, vibratör ve son paspayı otokontrolü."),
                ("Faz 4: Çatı & Cephe", "Dış Cephe Mantolama & İskele İSG Kontrolü", "İskele kurulum ve düşme önleyici İSG kontrolü sonrası dış cephe kaplama."),
                ("Faz 5: İnce İşler", "Kaba Sıva, Şap & Islak Hacim İzolasyonu", "24 saat su testi yapılmadan şap ve seramiğe geçilmez."),
                ("Faz 6: Mekanik & Tesisat", "Sıhhi Tesisat Basınç Testi & Kolon Çıkışları", "Sıva öncesi tesisat basınç testi ve fotoğraflı kapama onayı."),
                ("Faz 7: Elektrik & Zayıf Akım", "Elektrik Kablo Çekimi & Pano Montajı", "Kaba sıva öncesi buat ve sorti son kontrolleri."),
                ("Faz 8: Peyzaj & Teslim", "İskan Başvurusu & Geçici Kabul", "Tüm abonelikler, asansör ruhsatı ve ince temizlik kontrolü.")
            };

            foreach (var item in coreCatalog)
            {
                if (seenTitles.Add(item.Title))
                {
                    result.Add(new PhaseCatalogItemDto
                    {
                        PhaseLabel = item.Phase,
                        Title = item.Title,
                        DefaultNote = item.Note,
                        SourceKind = "StandartFaz"
                    });
                }
            }

            return result;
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

            // Zincirleme Faz-1 & Faz-3 İnşaat Prosedürleri (Çevre -> Yıkım Hazırlık -> Yıkım | Kalıp/MEP -> Beton)
            var existingMap = await _context.ProgramAgendaTemplates
                .Where(t => t.AgencyId == agencyId && !t.IsDeleted)
                .ToListAsync();

            var cevreTpl = existingMap.FirstOrDefault(t => t.Name.Contains("Çevre Kapanması"));
            if (cevreTpl == null)
            {
                cevreTpl = new ProgramAgendaTemplate
                {
                    AgencyId = agencyId,
                    Name = "Çevre Kapanması (Faz 1)",
                    ModuleCategory = "Santiye",
                    PhaseTag = "Faz 1: Yıkım & Zemin",
                    Description = "T-2 gün DXF/Depo/Satın Alma malzeme kontrolü ve T=0 çevre sac/direk/ikaz montajı."
                };
                var cevreMatStep = new ProgramAgendaTemplateStep
                {
                    StepOrder = 1, OffsetDays = -2, CategoryName = "Operasyon", StepType = "Kontrol",
                    IsMandatoryGate = true, RequiresResult = true, ExpectedResultDays = 1,
                    Title = "Çevre kapama malzemeleri depoda / elimizde var mı? (DXF & Satın Alma Kontrolü)",
                    DefaultRoleName = "Satın Alma / Şef",
                    RequiredEquipmentOrAsset = "Trapez Sac, Kutu Profil Direk, Emniyet Şeridi, İSG Levhaları",
                    Instructions = "Satıra tıklayıp DXF çevre uzunluğunu ve depo stoğunu kontrol edin. Satın alma karara bağlandıysa tedarikçiyi arayıp teslimat gününü kesinleştirin; eksikse B2B Fiyat Al / Karar Masasına gönderin."
                };
                cevreMatStep.Rules.Add(new ProgramAgendaStepRule
                {
                    TriggerOutcome = "Olumsuz", ActionType = "YeniGorevAc", ActionOffsetDays = 0,
                    ActionTitle = "Çevre Kapama Malzemesi Eksik — Acil B2B Fiyat İste & Karar Masasına Taşı",
                    TargetRoleName = "Satın Alma / Patron",
                    ActionNotes = "Depoda eksik çıkan trapez sac/direk kalemleri için aynı gün satın alma siparişi açılacak."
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

            var yikimIcrTpl = existingMap.FirstOrDefault(t => t.Name.Contains("Yıkıma Başlanacak"));
            if (yikimIcrTpl == null)
            {
                yikimIcrTpl = new ProgramAgendaTemplate
                {
                    AgencyId = agencyId,
                    Name = "Yıkıma Başlanacak (Faz 1 — Saha İcra)",
                    ModuleCategory = "Santiye",
                    PhaseTag = "Faz 1: Yıkım & Zemin",
                    Description = "Bürokrasi bittikten sonra açılan net saha yıkım akışı: T-3 Çevre Kapanması zinciri, İSG/sulama ve günlük yıkım kontrolü."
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
                    StepOrder = 3, OffsetDays = 0, CategoryName = "Operasyon", StepType = "Gorev",
                    Title = "Yıkıma Başlanacak — Günlük Yıkım, Çevre Emniyeti ve Hafriyat Çıkışı",
                    DefaultRoleName = "Yıkım Taşeronu / Şef",
                    Instructions = "Gün sonu çevre bariyerleri ve döküm sahası irsaliyeleri kontrol edilir."
                });
                _context.ProgramAgendaTemplates.Add(yikimIcrTpl);
                await _context.SaveChangesAsync();
                added++;
            }

            if (!existingMap.Any(t => t.Name.Contains("Yıkım Hazırlık")))
            {
                var yikimHaz = new ProgramAgendaTemplate
                {
                    AgencyId = agencyId,
                    Name = "Yıkım Hazırlık (Faz 1 — Evrak, Kesimler & Anlaşma)",
                    ModuleCategory = "Santiye",
                    PhaseTag = "Faz 1: Yıkım & Zemin",
                    NextTemplateId = yikimIcrTpl.Id,
                    Description = "Asbest raporu, elektrik/su/doğalgaz kesimleri ve yıkım firması anlaşması. Tamamlandığında 'Yıkıma Başlanacak' tarihini açar."
                };
                yikimHaz.Steps.Add(new ProgramAgendaTemplateStep
                {
                    StepOrder = 1, OffsetDays = -7, CategoryName = "ResmiIzin", StepType = "Gorev",
                    Title = "Asbest envanter raporu ve belediye yıkım ruhsatı başvurusu",
                    DefaultRoleName = "Şantiye Şefi / Teknik Ofis",
                    Instructions = "Yetkili laboratuvar asbest raporu olmadan belediye yıkım ruhsatı vermez."
                });
                yikimHaz.Steps.Add(new ProgramAgendaTemplateStep
                {
                    StepOrder = 2, OffsetDays = -5, CategoryName = "ResmiIzin", StepType = "Kontrol", IsMandatoryGate = true,
                    Title = "Elektrik, su ve doğalgaz abonelik kapatma & hat kesim belgeleri",
                    DefaultRoleName = "Şantiye Şefi",
                    Instructions = "BEDAŞ, İSKİ ve İGDAŞ kesim yazıları alınmadan kesinlikle makine sokulmaz."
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
                    Instructions = "Olumlu işaretlendiğinde sıradaki aşama olan 'Yıkıma Başlanacak' tarihini planlayabilirsiniz."
                });
                _context.ProgramAgendaTemplates.Add(yikimHaz);
                added++;
            }

            var betonExisting = existingMap.FirstOrDefault(t => t.Name.Contains("Beton Dökümü"));
            if (!existingMap.Any(t => t.Name.Contains("Kalıp, Demir")))
            {
                var kalipMep = new ProgramAgendaTemplate
                {
                    AgencyId = agencyId,
                    Name = "Kalıp, Demir & Tesisat/Elektrik Hazırlığı (Faz 3)",
                    ModuleCategory = "Santiye",
                    PhaseTag = "Faz 3: Kaba Yapı",
                    NextTemplateId = betonExisting?.Id,
                    Description = "Kalıp bitince tesisat geçiş rezervasyonları ve elektrik kalıp içi borulaması devreye girer; demir 1. göz kontrolü sonrası Beton Dökümü aşamasına geçer."
                };
                kalipMep.Steps.Add(new ProgramAgendaTemplateStep
                {
                    StepOrder = 1, OffsetDays = -3, CategoryName = "Operasyon", StepType = "Gorev",
                    Title = "Kalıp işçiliği, şakül/gönye ve takviye tamamlanması",
                    DefaultRoleName = "Kalıpçıbaşı / Taşeron",
                    Instructions = "Döşeme kalıbı ve kiriş kanatları kapandığında tesisat & elektrik ekiplerine haber verilir."
                });
                kalipMep.Steps.Add(new ProgramAgendaTemplateStep
                {
                    StepOrder = 2, OffsetDays = -2, CategoryName = "Operasyon", StepType = "Kontrol", IsMandatoryGate = true,
                    Title = "Tesisat boru geçiş rezervasyonları (kovan / şaft boşlukları) ve beton randevu teyidi",
                    DefaultRoleName = "Mekanik / Tesisat Ekibi",
                    Instructions = "Beton dökülmeden pis/temiz su geçiş borularını sabitleyin; kalıp bitişiyle birlikte santrale beton günü ön rezervasyonu geçilir."
                });
                kalipMep.Steps.Add(new ProgramAgendaTemplateStep
                {
                    StepOrder = 3, OffsetDays = -1, CategoryName = "Operasyon", StepType = "Kontrol", IsMandatoryGate = true,
                    Title = "Elektrik kalıp içi borulama, buat ve kasa çıkışları kontrolü",
                    DefaultRoleName = "Elektrik Ekibi",
                    Instructions = "Üst demir bağlanmadan elektrik borularının ezilmediğini ve buat yerlerini projeye göre kontrol edin."
                });
                kalipMep.Steps.Add(new ProgramAgendaTemplateStep
                {
                    StepOrder = 4, OffsetDays = 0, CategoryName = "KaliteTest", StepType = "Kontrol", IsMandatoryGate = true, RequiresResult = true,
                    Title = "Demir & Paspayı Bitti (1. Kademe Ustabaşı + Yapı Denetim Onayı)",
                    DefaultRoleName = "Demir Taşeronu / Yapı Denetim",
                    Instructions = "1. kademe otokontrol onaylandığında sıradaki aşama olan Beton Dökümü (2. kademe şef kontrolüyle) planlanır."
                });
                _context.ProgramAgendaTemplates.Add(kalipMep);
                added++;
            }

            if (added > 0)
            {
                await _context.SaveChangesAsync();
            }
            return added;
        }
    }

    public class PhaseCatalogItemDto
    {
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
