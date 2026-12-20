using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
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

            foreach (var step in template.Steps.OrderBy(s => s.OffsetDays).ThenBy(s => s.StepOrder))
            {
                ev.Tasks.Add(new ProgramAgendaTask
                {
                    TemplateStepId = step.Id,
                    Title = step.Title,
                    OffsetDays = step.OffsetDays,
                    DueDate = anchorDay.AddDays(step.OffsetDays),
                    CategoryName = step.CategoryName,
                    StepType = step.StepType,
                    IsMandatoryGate = step.IsMandatoryGate,
                    AssignedRoleName = step.DefaultRoleName,
                    AssignedPersonOrTeam = assignedCrewSummary?.Trim(),
                    RequiredEquipmentOrAsset = step.RequiredEquipmentOrAsset,
                    WeatherConditionRule = step.WeatherConditionRule,
                    RequiresResult = step.RequiresResult,
                    ExpectedResultDays = step.ExpectedResultDays,
                    Status = "Bekliyor",
                    IsAutoTriggeredByRule = false,
                    CreatedAt = DateTime.UtcNow
                });
            }

            _context.ProgramAgendaEvents.Add(ev);
            await _context.SaveChangesAsync();
            return ev;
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
            var triggered = new List<ProgramAgendaTask>();

            var task = await _context.ProgramAgendaTasks
                .Include(t => t.Event)
                .FirstOrDefaultAsync(t => t.Id == taskId && !t.IsDeleted && t.Event.AgencyId == agencyId && !t.Event.IsDeleted);

            if (task == null) return (false, "Görev bulunamadı.", triggered);

            task.Status = newStatus;
            if (resultNote != null) task.ResultNote = resultNote.Trim();
            task.CompletedAt = (newStatus == "Tamamlandi" || newStatus == "Olumlu" || newStatus == "Olumsuz" || newStatus == "MazeretleGecildi")
                ? DateTime.UtcNow
                : null;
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
                        IsAutoTriggeredByRule = true,
                        CreatedAt = DateTime.UtcNow
                    };
                    _context.ProgramAgendaTasks.Add(autoTask);
                    triggered.Add(autoTask);
                }
            }

            // Olay altındaki tüm görevler tamamlandıysa olayı da tamamlandı say (olumsuz açık yoksa)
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

            string msg = triggered.Count > 0
                ? $"Durum '{newStatus}' olarak güncellendi ve kural gereği {triggered.Count} otomatik takip görevi takvime eklendi."
                : $"Görev durumu '{newStatus}' olarak kaydedildi.";

            return (true, msg, triggered);
        }

        public async Task<int> SeedSampleTemplatesForAgencyAsync(int agencyId)
        {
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
                    Description = "Santral randevusu, belediye yol kapama izni, kalıp/demir/paspayı, numune & vibratör, iklim duyarlı kürlenme ve 7/28 gün test dallanması."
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

            if (!existingNames.Any(n => n.Contains("Genel Kurul")))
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

            if (!existingNames.Any(n => n.Contains("Kira Sözleşmesi")))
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
            return added;
        }
    }
}
