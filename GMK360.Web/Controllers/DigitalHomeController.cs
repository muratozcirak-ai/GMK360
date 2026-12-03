using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using GMK360.Data.Contexts;
using GMK360.Core.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using GMK360.Core.Entities.Identity;
using GMK360.Web.Models;

using GMK360.Web.Filters;
namespace GMK360.Web.Controllers
{
    [Authorize]
    [RequireOnboarding] public class DigitalHomeController : Controller
    {
        private readonly ApplicationDbContext _context;
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly GMK360.Core.Interfaces.IWebhookService _webhookManager;
        private readonly GMK360.Core.Interfaces.IFinancialEngineService _financialEngine;

        public DigitalHomeController(ApplicationDbContext context, UserManager<ApplicationUser> userManager, GMK360.Core.Interfaces.IWebhookService webhookManager, GMK360.Core.Interfaces.IFinancialEngineService financialEngine)
        {
            _context = context;
            _userManager = userManager;
            _webhookManager = webhookManager;
            _financialEngine = financialEngine;
        }

                [HttpGet]
        public async Task<IActionResult> GetNeighborhoodAnalysis(int propertyId)
        {
            try
            {
                var user = await _userManager.GetUserAsync(User);
                                var property = await _context.Properties
                    .Include(p => p.Building)
                        .ThenInclude(b => b.Neighborhood)
                    .Include(p => p.Building)
                        .ThenInclude(b => b.District)
                    .FirstOrDefaultAsync(p => p.Id == propertyId && p.UserId == user.Id);

                if (property?.Building?.Neighborhood == null || property?.Building?.District == null)
                    return Json(new { success = false, message = "Lokasyon bilgisi eksik." });

                var neighborhood = property.Building.Neighborhood;
                var district = property.Building.District;

                // Eğer önbellekte rapor varsa ve 30 günden eskiyse (opsiyonel) veya hiç yoksa yeni rapor üret
                if (string.IsNullOrEmpty(neighborhood.AiAnalysisReport))
                {
                    var geminiService = HttpContext.RequestServices.GetService<GMK360.Core.Interfaces.IGeminiAiService>();
                    if (geminiService != null)
                    {
                        var report = await geminiService.AnalyzeNeighborhoodAsync(district.Name, neighborhood.Name);
                        
                        neighborhood.AiAnalysisReport = report;
                        neighborhood.AiAnalysisUpdatedAt = DateTime.UtcNow;

                        _context.Neighborhoods.Update(neighborhood);
                        await _context.SaveChangesAsync();
                    }
                }

                return Json(new { 
                    success = true, 
                    report = neighborhood.AiAnalysisReport,
                    updatedAt = neighborhood.AiAnalysisUpdatedAt?.ToString("dd.MM.yyyy HH:mm")
                });
            }
            catch (Exception ex)
            {
                return Json(new { success = false, message = "Analiz üretilirken hata oluştu: " + ex.Message });
            }
        }

        // GET: Dijital Evim (Mülklerim & Gün Odaklı Plan Bütçe Ajandası)
        public async Task<IActionResult> Index(string? tab = null, int? propertyId = null)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return Challenge();

            var properties = await _context.Properties
                .Include(p => p.Building).ThenInclude(b => b.City)
                .Include(p => p.Building).ThenInclude(b => b.District)
                .Include(p => p.Building).ThenInclude(b => b.Neighborhood)
                .Include(p => p.Images)
                .Where(p => !p.IsDeleted && (p.UserId == user.Id || p.OwnerUserId == user.Id)
                    && (p.State == ListingState.PrivateTracking || p.State == ListingState.Active || p.State == ListingState.Passive || p.State == ListingState.Rented))
                .OrderByDescending(p => p.CreatedAt)
                .ToListAsync();

            var propertyIds = properties.Select(p => p.Id).ToList();
            var filteredPropertyIds = propertyId.HasValue && propertyIds.Contains(propertyId.Value)
                ? new List<int> { propertyId.Value }
                : propertyIds;

            // Finansal Ajanda Verilerini Topla (Bu Ay İçin)
            var now = DateTime.Now;
            var today = now.Date;
            var startOfMonth = new DateTime(now.Year, now.Month, 1);
            var endOfMonth = startOfMonth.AddMonths(1).AddDays(-1);

            // 1. Beklenen Kiralar (Aktif sözleşmeler üzerinden)
            var activeContracts = filteredPropertyIds.Any()
                ? await _context.Set<TenancyContract>()
                    .Where(c => filteredPropertyIds.Contains(c.PropertyId) && c.IsActive)
                    .ToListAsync()
                : new List<TenancyContract>();

            decimal totalExpectedRent = activeContracts.Sum(c => c.MonthlyRentAmount);

            // 2. Bu Ayki Giderler
            decimal totalExpenses = filteredPropertyIds.Any()
                ? await _context.Set<PropertyExpense>()
                    .Where(e => filteredPropertyIds.Contains(e.PropertyId) && e.ExpenseDate >= startOfMonth && e.ExpenseDate <= endOfMonth)
                    .SumAsync(e => e.Amount)
                : 0m;

            // 3. Yaklaşan Etkinlikler (Önümüzdeki 30 gün)
            var upcomingEvents = new List<AgendaEvent>();
            var next30Days = now.AddDays(30);

            foreach (var contract in activeContracts)
            {
                var paymentDate = GMK360.Web.Helpers.PropertyPortfolioHelper.ComputeDueDateForMonth(now.Year, now.Month, contract.PaymentDay);
                if (paymentDate < today)
                {
                    var nextMonth = startOfMonth.AddMonths(1);
                    paymentDate = GMK360.Web.Helpers.PropertyPortfolioHelper.ComputeDueDateForMonth(nextMonth.Year, nextMonth.Month, contract.PaymentDay);
                }

                if (paymentDate <= next30Days)
                {
                    upcomingEvents.Add(new AgendaEvent
                    {
                        Date = paymentDate,
                        Title = $"Kira Bekleniyor ({contract.TenantName})",
                        PropertyName = properties.First(p => p.Id == contract.PropertyId).Title ?? "İsimsiz Mülk",
                        Amount = contract.MonthlyRentAmount,
                        IsIncome = true,
                        IconClass = "ph-wallet",
                        ColorClass = "text-success",
                        StatusText = "Bekleniyor"
                    });
                }
            }

            var upcomingPayments = filteredPropertyIds.Any()
                ? await _context.Set<PropertyPayment>()
                    .Include(p => p.LiabilityType)
                    .Where(p => filteredPropertyIds.Contains(p.PropertyId) && !p.IsPaid && p.DueDate >= now && p.DueDate <= next30Days)
                    .ToListAsync()
                : new List<PropertyPayment>();

            foreach (var pay in upcomingPayments)
            {
                upcomingEvents.Add(new AgendaEvent
                {
                    Date = pay.DueDate,
                    Title = pay.Description ?? pay.LiabilityType?.Name ?? "Ödeme",
                    PropertyName = properties.First(p => p.Id == pay.PropertyId).Title ?? "İsimsiz Mülk",
                    Amount = pay.Amount,
                    IsIncome = false,
                    IconClass = "ph-receipt",
                    ColorClass = "text-danger",
                    StatusText = "Ödenecek"
                });
            }

            // 4. Hane Bütçesi & Gün Odaklı Ödeme Ajandası (Kira, Aidat, Faturalar, Cep Tel, İnternet, Çocuk Kursu)
            if (properties.Any())
            {
                var propIdsAll = properties.Select(p => p.Id).ToList();
                var activeAidatRows = await _context.PropertyLiabilities
                    .Where(l => !l.IsDeleted && propIdsAll.Contains(l.PropertyId) && l.Title.Contains("Aidat"))
                    .ToListAsync();

                bool syncedAidat = false;
                foreach (var p in properties.Where(p => p.DraftStep == 0 && p.Dues.HasValue && p.Dues.Value > 0))
                {
                    var existingAidat = activeAidatRows.FirstOrDefault(l => l.PropertyId == p.Id);
                    if (existingAidat == null)
                    {
                        _context.PropertyLiabilities.Add(new PropertyLiability
                        {
                            PropertyId = p.Id,
                            Title = "[CAT:Aidat] Apartman / Site Aidatı",
                            ReferenceNumber = "Daire Aidatı",
                            DueDayOfMonth = 15,
                            RecurringAmount = p.Dues!.Value,
                            CreatedAt = DateTime.UtcNow
                        });
                        syncedAidat = true;
                    }
                    else if ((existingAidat.RecurringAmount ?? 0m) <= 0m)
                    {
                        existingAidat.RecurringAmount = p.Dues!.Value;
                        existingAidat.UpdatedAt = DateTime.UtcNow;
                        syncedAidat = true;
                    }
                }
                if (syncedAidat)
                {
                    await _context.SaveChangesAsync();
                }
            }

            var liabilities = filteredPropertyIds.Any()
                ? await _context.PropertyLiabilities
                    .Include(l => l.UtilityCompany)
                    .Include(l => l.LiabilityType)
                    .Where(l => !l.IsDeleted && filteredPropertyIds.Contains(l.PropertyId))
                    .ToListAsync()
                : new List<PropertyLiability>();

            var monthBillRecords = filteredPropertyIds.Any()
                ? await _context.PropertyFinancialRecords
                    .Where(r => !r.IsDeleted
                        && filteredPropertyIds.Contains(r.PropertyId)
                        && r.ExpenseCategory == "HaneOdeme"
                        && r.DueDate >= startOfMonth
                        && r.DueDate <= endOfMonth)
                    .OrderByDescending(r => r.Id)
                    .ToListAsync()
                : new List<PropertyFinancialRecord>();

            var primaryProperty = propertyId.HasValue
                ? properties.FirstOrDefault(p => p.Id == propertyId.Value) ?? properties.FirstOrDefault()
                : properties.FirstOrDefault();

            var householdBills = new List<HouseholdBillItem>();
            foreach (var l in liabilities)
            {
                var (cat, cleanTitle, icon, badge) = GMK360.Web.Helpers.PropertyPortfolioHelper.ResolveBillCategoryMeta(l.Title);
                bool isIncome = string.Equals(cat, GMK360.Web.Helpers.PropertyPortfolioHelper.HouseholdIncomeCategory, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(cat, "Gelir", StringComparison.OrdinalIgnoreCase);
                bool hasVariableDay = !l.DueDayOfMonth.HasValue || l.DueDayOfMonth.Value <= 0;
                int dueDay = hasVariableDay ? 0 : Math.Clamp(l.DueDayOfMonth!.Value, 1, 31);
                var dueDate = hasVariableDay ? today : GMK360.Web.Helpers.PropertyPortfolioHelper.ComputeDueDateForMonth(now.Year, now.Month, dueDay);
                int daysUntilDue = hasVariableDay ? 999 : (dueDate.Date - today).Days;

                var periodTag = GMK360.Web.Helpers.PropertyPortfolioHelper.BuildBillPeriodTag(l.Id, now.Year, now.Month);
                var paidRecord = monthBillRecords.FirstOrDefault(r =>
                    r.PropertyId == l.PropertyId
                    && r.IsCompleted
                    && (r.Description ?? "").Contains(periodTag, StringComparison.OrdinalIgnoreCase));

                bool isPaid = paidRecord != null;
                string? varianceNote = null;
                if (paidRecord != null && !string.IsNullOrWhiteSpace(paidRecord.Description))
                {
                    var noteMarker = "[NOT:";
                    int nIdx = paidRecord.Description.IndexOf(noteMarker, StringComparison.OrdinalIgnoreCase);
                    if (nIdx >= 0)
                    {
                        int nEnd = paidRecord.Description.IndexOf(']', nIdx + noteMarker.Length);
                        if (nEnd > nIdx + noteMarker.Length)
                        {
                            varianceNote = paidRecord.Description[(nIdx + noteMarker.Length)..nEnd].Trim();
                        }
                    }
                }

                string urgencyStatus;
                string urgencyBadgeClass;
                if (isIncome)
                {
                    if (isPaid)
                    {
                        urgencyStatus = "Hesaba Geçti";
                        urgencyBadgeClass = "bg-success bg-opacity-10 text-success border border-success border-opacity-25";
                    }
                    else if (hasVariableDay)
                    {
                        urgencyStatus = "Değişken / Belirsiz Gün";
                        urgencyBadgeClass = "bg-info bg-opacity-10 text-info-emphasis border border-info border-opacity-25";
                    }
                    else if (daysUntilDue < 0)
                    {
                        urgencyStatus = "Bekleniyor (Tarih Esnek)";
                        urgencyBadgeClass = "bg-secondary bg-opacity-10 text-secondary border";
                    }
                    else if (daysUntilDue == 0)
                    {
                        urgencyStatus = "Bugün Bekleniyor";
                        urgencyBadgeClass = "bg-success bg-opacity-10 text-success border border-success";
                    }
                    else
                    {
                        urgencyStatus = $"{daysUntilDue} Gün Kaldı";
                        urgencyBadgeClass = "bg-light text-secondary border";
                    }
                }
                else
                {
                    if (isPaid)
                    {
                        urgencyStatus = "Bu Ay Ödendi";
                        urgencyBadgeClass = "bg-success bg-opacity-10 text-success border border-success border-opacity-25";
                    }
                    else if (daysUntilDue < 0)
                    {
                        urgencyStatus = $"{Math.Abs(daysUntilDue)} Gün Gecikti";
                        urgencyBadgeClass = "bg-danger text-white";
                    }
                    else if (daysUntilDue == 0)
                    {
                        urgencyStatus = "Bugün Son Gün!";
                        urgencyBadgeClass = "bg-danger bg-opacity-10 text-danger border border-danger";
                    }
                    else if (daysUntilDue <= 5)
                    {
                        urgencyStatus = $"{daysUntilDue} Gün Kaldı";
                        urgencyBadgeClass = "bg-warning text-dark";
                    }
                    else
                    {
                        urgencyStatus = $"{daysUntilDue} Gün Kaldı";
                        urgencyBadgeClass = "bg-light text-secondary border";
                    }
                }

                var propTitle = properties.FirstOrDefault(p => p.Id == l.PropertyId)?.Title ?? "Evim";

                householdBills.Add(new HouseholdBillItem
                {
                    Id = l.Id,
                    PropertyId = l.PropertyId,
                    PropertyTitle = propTitle,
                    Category = cat,
                    Title = cleanTitle,
                    SubscriberNo = string.IsNullOrWhiteSpace(l.ReferenceNumber) ? "-" : l.ReferenceNumber,
                    DueDayOfMonth = dueDay,
                    DueDateThisMonth = dueDate,
                    DaysUntilDue = daysUntilDue,
                    EstimatedMonthlyAmount = l.RecurringAmount ?? 0m,
                    LastPaidAmount = paidRecord?.PaidAmount,
                    IsPaidThisMonth = isPaid,
                    PaidDateThisMonth = paidRecord?.DueDate,
                    UrgencyStatus = urgencyStatus,
                    UrgencyBadgeClass = urgencyBadgeClass,
                    IconClass = icon,
                    BadgeColor = badge,
                    IsIncome = isIncome,
                    HasVariableDay = hasVariableDay,
                    VarianceNote = varianceNote,
                    ProviderName = l.UtilityCompany?.Name ?? (isIncome ? "Hane Geliri" : (cat == "Çocuk Eğitim / Kurs" ? "Kurs / Eğitim Kurumu" : cat == "Cep Telefonu" ? "GSM Operatörü" : cat == "Kira" ? "Kira Ödemesi" : cat == "Aidat" ? "Bina / Site Yönetimi" : "Sabit Ödeme"))
                });

                if (!isPaid && !hasVariableDay && dueDate >= today && dueDate <= next30Days)
                {
                    upcomingEvents.Add(new AgendaEvent
                    {
                        Date = dueDate,
                        Title = $"{cleanTitle} ({cat})",
                        PropertyName = propTitle,
                        Amount = l.RecurringAmount ?? 0m,
                        IsIncome = isIncome,
                        IconClass = icon,
                        ColorClass = isIncome ? "text-success" : (daysUntilDue <= 3 ? "text-danger" : "text-warning"),
                        StatusText = urgencyStatus
                    });
                }
            }

            // Gün odaklı ajanda sıralaması: Önce geciken ve yaklaşan günler, değişken günlü gelirler, en altta tamamlananlar
            householdBills = householdBills
                .OrderBy(b => b.IsPaidThisMonth ? 1 : 0)
                .ThenBy(b => b.HasVariableDay ? 1 : 0)
                .ThenBy(b => b.DaysUntilDue)
                .ThenBy(b => b.DueDayOfMonth)
                .ToList();

            upcomingEvents = upcomingEvents.OrderBy(e => e.Date).ToList();

            var repairNeeds = new List<HouseholdRepairItem>
            {
                new HouseholdRepairItem { IssueTitle = "Kombi & Petek Yıllık Bakımı", Category = "Isıtma / Kombi", UrgencyLevel = "Sezonluk İhtiyaç", SuggestedActionUrl = "/Usta", ActionButtonText = "Kombi Ustası Çağır" },
                new HouseholdRepairItem { IssueTitle = "Banyo & Mutfak Tesisat Kontrolü", Category = "Sıhhi Tesisat", UrgencyLevel = "Önleyici Bakım", SuggestedActionUrl = "/Usta", ActionButtonText = "Tesisatçı Bul" },
                new HouseholdRepairItem { IssueTitle = "İç Cephe Boya Badana & Rutubet Tamiri", Category = "Boya & Alçı", UrgencyLevel = "İsteğe Bağlı", SuggestedActionUrl = "/Tedarikci", ActionButtonText = "Nalbur / Boya Fiyatı Gör" }
            };

            var householdBudget = new HouseholdBudgetCockpitViewModel
            {
                IsSingleApartmentFreeUser = properties.Count <= 1,
                ApartmentName = primaryProperty?.Title ?? "Kişisel Daire & Hane Bütçem",
                SelectedPropertyId = propertyId,
                CurrentPeriodLabel = now.ToString("MMMM yyyy", new System.Globalization.CultureInfo("tr-TR")),
                HasSavedItems = householdBills.Any(),
                Bills = householdBills,
                ActiveRepairNeeds = repairNeeds,
                SeasonalAdvice = now.Month >= 10 || now.Month <= 3
                    ? "Kış sezonu yaklaşıyor: Kombi ve petek temizliği ile faturanızda %20-25 tasarruf sağlayabilirsiniz."
                    : "İlkbahar / Yaz sezonu: Balkon su yalıtımı ve klima filtre kontrollerinizi tamamlamanızı öneririz."
            };

            ViewBag.ActiveTab = string.IsNullOrWhiteSpace(tab)
                ? (properties.Any() ? "household" : "household")
                : tab.Trim().ToLowerInvariant();
            ViewBag.UtilityCompanies = await _context.UtilityCompanies.Where(u => u.IsActive).OrderBy(u => u.Name).ToListAsync();
            ViewBag.Cities = await _context.Cities.OrderBy(c => c.Name).ToListAsync();

            var vm = new DigitalHomeDashboardViewModel
            {
                Properties = properties,
                FinancialAgenda = new FinancialAgendaViewModel
                {
                    TotalExpectedRentThisMonth = totalExpectedRent,
                    TotalExpensesThisMonth = totalExpenses,
                    UpcomingEvents = upcomingEvents
                },
                HouseholdBudget = householdBudget
            };

            return View(vm);
        }

        // GET: Dijital Evim Kurulum Sihirbazı (Adım 1: Adres / Mevcut Mülk Düzenleme)
        public async Task<IActionResult> SetupWizard(int? propertyId = null, int? step = null)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return Challenge();

            ViewBag.Cities = await _context.Cities.OrderBy(c => c.Name).ToListAsync();

            Property? targetProperty = null;
            bool isEditingExisting = false;

            if (propertyId.HasValue && propertyId.Value > 0)
            {
                targetProperty = await _context.Properties
                    .Include(p => p.Building).ThenInclude(b => b.City)
                    .Include(p => p.Building).ThenInclude(b => b.District)
                    .Include(p => p.Building).ThenInclude(b => b.Neighborhood)
                    .Include(p => p.Building).ThenInclude(b => b.Street)
                    .FirstOrDefaultAsync(p => p.Id == propertyId.Value && !p.IsDeleted && (p.UserId == user.Id || p.OwnerUserId == user.Id));

                if (targetProperty != null)
                {
                    isEditingExisting = true;
                    ViewBag.InitialStep = step.HasValue ? Math.Clamp(step.Value, 1, 4) : 2;
                    var existingAidat = await _context.PropertyLiabilities
                        .AsNoTracking()
                        .FirstOrDefaultAsync(l => !l.IsDeleted && l.PropertyId == targetProperty.Id && l.Title.Contains("Aidat"));
                    ViewBag.ExistingDuesDay = existingAidat?.DueDayOfMonth ?? 15;
                }
            }

            if (targetProperty == null)
            {
                targetProperty = await _context.Properties
                    .Include(p => p.Building).ThenInclude(b => b.City)
                    .Include(p => p.Building).ThenInclude(b => b.District)
                    .Include(p => p.Building).ThenInclude(b => b.Neighborhood)
                    .Include(p => p.Building).ThenInclude(b => b.Street)
                    .Where(p => p.UserId == user.Id && !p.IsDeleted && p.DraftStep > 0)
                    .OrderByDescending(p => p.CreatedAt)
                    .FirstOrDefaultAsync();
            }

            if (targetProperty?.Building != null)
            {
                var bld = targetProperty.Building;
                if (bld.CityId > 0)
                {
                    ViewBag.SavedDistricts = await _context.Districts.AsNoTracking()
                        .Where(d => d.CityId == bld.CityId).OrderBy(d => d.Name).ToListAsync();
                }
                if (bld.DistrictId > 0)
                {
                    ViewBag.SavedNeighborhoods = await _context.Neighborhoods.AsNoTracking()
                        .Where(n => n.DistrictId == bld.DistrictId).OrderBy(n => n.Name).ToListAsync();
                }
                if (bld.NeighborhoodId > 0)
                {
                    ViewBag.SavedStreets = await _context.Streets.AsNoTracking()
                        .Where(s => s.NeighborhoodId == bld.NeighborhoodId).OrderBy(s => s.Name).ToListAsync();
                }
                if (bld.StreetId.HasValue && bld.StreetId.Value > 0)
                {
                    ViewBag.SavedBuildings = await _context.Buildings.AsNoTracking()
                        .Where(b => b.StreetId == bld.StreetId.Value && !b.HasBlock && b.IsApproved)
                        .OrderBy(b => b.Name).ToListAsync();
                }
            }

            ViewBag.IsEditingExisting = isEditingExisting;
            ViewBag.CompletedHomes = await _context.Properties
                .AsNoTracking()
                .Where(p => !p.IsDeleted && (p.UserId == user.Id || p.OwnerUserId == user.Id) && p.DraftStep == 0)
                .OrderByDescending(p => p.Id)
                .Select(p => new { p.Id, p.Title, p.DoorNumber })
                .ToListAsync();

            return View(targetProperty);
        }

        [HttpGet]
        public async Task<IActionResult> WizardLocations(string type, int parentId)
        {
            var t = (type ?? "").Trim().ToLowerInvariant();
            switch (t)
            {
                case "districts":
                {
                    var list = await _context.Districts
                        .AsNoTracking()
                        .Where(d => d.CityId == parentId)
                        .OrderBy(d => d.Name)
                        .Select(d => new { id = d.Id, name = d.Name })
                        .ToListAsync();
                    return Json(list);
                }
                case "neighborhoods":
                {
                    var list = await _context.Neighborhoods
                        .AsNoTracking()
                        .Where(n => n.DistrictId == parentId)
                        .OrderBy(n => n.Name)
                        .Select(n => new { id = n.Id, name = n.Name })
                        .ToListAsync();
                    return Json(list);
                }
                case "streets":
                {
                    var list = await _context.Streets
                        .AsNoTracking()
                        .Where(s => s.NeighborhoodId == parentId)
                        .OrderBy(s => s.Name)
                        .Select(s => new { id = s.Id, name = s.Name })
                        .ToListAsync();
                    return Json(list);
                }
                case "buildings":
                {
                    var list = await _context.Buildings
                        .AsNoTracking()
                        .Where(b => b.StreetId == parentId && !b.HasBlock && b.IsApproved)
                        .OrderBy(b => b.Name)
                        .Select(b => new { id = b.Id, name = b.Name, blockName = b.BlockName, buildingNumber = b.BuildingNumber })
                        .ToListAsync();
                    return Json(list);
                }
                default:
                    return Json(Array.Empty<object>());
            }
        }

        [HttpGet]
        [Route("DigitalHome/SeedUtilities")]
        public async Task<IActionResult> SeedUtilities()
        {
            if(!_context.UtilityCompanies.Any())
            {
                _context.UtilityCompanies.AddRange(
                    new GMK360.Core.Entities.UtilityCompany { Name = "İSKİ", Type = "Su", IsActive = true, City = "İstanbul" },
                    new GMK360.Core.Entities.UtilityCompany { Name = "İGDAŞ", Type = "Doğalgaz", IsActive = true, City = "İstanbul" },
                    new GMK360.Core.Entities.UtilityCompany { Name = "BEDAŞ", Type = "Elektrik", IsActive = true, City = "İstanbul" },
                    new GMK360.Core.Entities.UtilityCompany { Name = "Türk Telekom", Type = "İnternet", IsActive = true },
                    new GMK360.Core.Entities.UtilityCompany { Name = "Turkcell Superonline", Type = "İnternet", IsActive = true },
                    new GMK360.Core.Entities.UtilityCompany { Name = "ASKİ", Type = "Su", IsActive = true, City = "Ankara" },
                    new GMK360.Core.Entities.UtilityCompany { Name = "Enerjisa", Type = "Elektrik", IsActive = true }
                );
                await _context.SaveChangesAsync();
                return Ok("Kurumlar başarıyla eklendi.");
            }
            return Ok("Kurumlar zaten mevcut.");
        }

        [HttpPost]
        public async Task<IActionResult> SaveWizardStep1(
            string city, string district, string neighborhood, string streetId, 
            string propertySubTypeId, string isComplex, string buildingId, string selectedComplexName, 
            string newBuildingName, string newBuildingNo, string complexName, string complexBlock, 
            string doorNumber, string lat, string lng, string normalBuildingBlockName,
            int? reuseExistingBuildingId = null,
            int? editingPropertyId = null)
        {
            try
            {
                var user = await _userManager.GetUserAsync(User);
                if (user == null) return Unauthorized();

                int parsedStreetId = 0;
                int.TryParse(streetId, out parsedStreetId);
                
                int parsedPropertySubTypeId = 0;
                int.TryParse(propertySubTypeId, out parsedPropertySubTypeId);
                
                bool parsedIsComplex = false;
                if (!string.IsNullOrEmpty(isComplex) && (isComplex.ToLower() == "true" || isComplex == "1" || isComplex.ToLower() == "on"))
                    parsedIsComplex = true;

                // Sadece şehir vs isimleri bul
                var dbCity = await _context.Cities.FirstOrDefaultAsync(c => c.Name == city);
                var dbDistrict = dbCity != null ? await _context.Districts.FirstOrDefaultAsync(d => d.Name == district && d.CityId == dbCity.Id) : null;
                var dbNeighborhood = dbDistrict != null ? await _context.Neighborhoods.FirstOrDefaultAsync(n => n.Name == neighborhood && n.DistrictId == dbDistrict.Id) : null;

                int cityId = dbCity?.Id ?? 0;
                int districtId = dbDistrict?.Id ?? 0;
                int neighborhoodId = dbNeighborhood?.Id ?? 0;
                
                if (cityId == 0 || districtId == 0 || neighborhoodId == 0)
                {
                    return BadRequest("Geçersiz konum bilgisi.");
                }

                Property? editingProp = null;
                if (editingPropertyId.HasValue && editingPropertyId.Value > 0)
                {
                    editingProp = await _context.Properties.FirstOrDefaultAsync(p => p.Id == editingPropertyId.Value && !p.IsDeleted && (p.UserId == user.Id || p.OwnerUserId == user.Id));
                }

                // --- TCKN & 1 ÜCRETSİZ DAİRE KOTASI KONTROLÜ (Yeni mülk açarken) ---
                if (editingProp == null)
                {
                    var quotaSvc = HttpContext.RequestServices.GetService<GMK360.Web.Services.SaasSubscriptionService>();
                var quota = quotaSvc != null ? await quotaSvc.GetLandlordFreeQuotaSummaryAsync(user) : null;
                bool isPro = quota != null
                    ? quota.HasActiveMultiUnitSubscription
                    : await _context.UserSubscriptions.AnyAsync(s => s.UserId == user.Id && s.IsActive && (s.EndDate == null || s.EndDate >= DateTime.UtcNow));

                var cleanUserTc = GMK360.Web.Helpers.TcknHelper.Normalize(user.TcIdentityNo);
                var sameIdentityUserIds = GMK360.Web.Helpers.TcknHelper.IsValidTcIdentity(cleanUserTc)
                    ? await _context.Users.Where(u => u.TcIdentityNo == cleanUserTc).Select(u => u.Id).ToListAsync()
                    : new System.Collections.Generic.List<string> { user.Id };
                if (!sameIdentityUserIds.Contains(user.Id)) sameIdentityUserIds.Add(user.Id);

                var userBuildingIds = await _context.Properties
                    .Where(p => !p.IsDeleted && sameIdentityUserIds.Contains(p.UserId))
                    .Select(p => p.BuildingId)
                    .Distinct()
                    .ToListAsync();

                int totalExistingOwned = quota?.DistinctOwnedUnitCount ?? userBuildingIds.Count;
                if (!isPro && totalExistingOwned >= 1 && userBuildingIds.Count > 0)
                {
                    bool isSameBuilding = false;
                    
                    if (parsedIsComplex)
                    {
                        if (selectedComplexName != "NEW")
                        {
                            var existingComplexCheck = await _context.HousingComplexes.FirstOrDefaultAsync(hc => hc.Name == selectedComplexName && hc.StreetId == parsedStreetId);
                            if (existingComplexCheck != null)
                            {
                                var existingBlockCheck = await _context.Buildings.FirstOrDefaultAsync(b => b.HousingComplexId == existingComplexCheck.Id && b.BlockName == complexBlock);
                                if (existingBlockCheck != null && userBuildingIds.Contains(existingBlockCheck.Id))
                                {
                                    isSameBuilding = true;
                                }
                            }
                        }
                    }
                    else
                    {
                        if (buildingId != "NEW")
                        {
                            if (int.TryParse(buildingId, out int bId) && userBuildingIds.Contains(bId))
                            {
                                isSameBuilding = true;
                            }
                        }
                    }

                    if (!isSameBuilding)
                    {
                        return Ok(new { success = false, requiresPro = true, message = "Demo / Tek Mülk planında (aynı T.C. Kimlik No altında) yalnızca 1 daire yönetebilirsiniz. 2. daire ve kiracı takibi için Çoklu Mülk Tarifesine geçmeniz gerekir." });
                    }
                }
                }
                // --- KONTROL BİTİŞİ ---

                Building buildingToUse = null;

                if (reuseExistingBuildingId.HasValue && reuseExistingBuildingId.Value > 0)
                {
                    buildingToUse = await _context.Buildings.FirstOrDefaultAsync(b => b.Id == reuseExistingBuildingId.Value);
                }

                if (buildingToUse == null && parsedIsComplex)
                {
                    string targetComplexName = selectedComplexName == "NEW" ? complexName : selectedComplexName;
                    
                    // 1. İlgili Siteyi Bul veya Yarat (HousingComplex)
                    var existingComplex = await _context.HousingComplexes
                        .FirstOrDefaultAsync(hc => hc.Name == targetComplexName && hc.StreetId == parsedStreetId);
                        
                    if (existingComplex == null)
                    {
                        existingComplex = new HousingComplex
                        {
                            Name = targetComplexName ?? "",
                            CityId = cityId,
                            DistrictId = districtId,
                            NeighborhoodId = neighborhoodId,
                            StreetId = parsedStreetId,
                            Address = "", // Sokak ve bina no ile hesaplanabilir
                            TotalBlocks = 1
                        };
                        _context.HousingComplexes.Add(existingComplex);
                        await _context.SaveChangesAsync();
                    }

                    // 2. İlgili Bloğu Bul veya Yarat (Building)
                    if (selectedComplexName == "NEW")
                    {
                        var dupComplexBld = await GMK360.Web.Helpers.PropertyPortfolioHelper.FindDuplicateBuildingAsync(
                            _context, parsedStreetId, neighborhoodId, $"{targetComplexName} - {complexBlock} Blok", newBuildingNo, complexBlock);
                        if (dupComplexBld != null)
                        {
                            var lbl = GMK360.Web.Helpers.PropertyPortfolioHelper.FormatBuildingChoiceLabel(dupComplexBld);
                            return Ok(new
                            {
                                success = false,
                                duplicateBuilding = true,
                                existingBuildingId = dupComplexBld.Id,
                                existingBuildingLabel = lbl,
                                message = $"Bu sokakta '{lbl}' zaten kayıtlıdır! Mükerrer bina oluşmaması için kayıtlı binayı seçerek devam edebilirsiniz."
                            });
                        }

                        buildingToUse = new Building
                        {
                            Name = $"{targetComplexName} - {complexBlock} Blok",
                            HasBlock = true,
                            BlockName = complexBlock ?? "",
                            BuildingNumber = newBuildingNo ?? "",
                            StreetId = parsedStreetId,
                            HousingComplexId = existingComplex.Id,
                            CityId = cityId,
                            DistrictId = districtId,
                            NeighborhoodId = neighborhoodId,
                            ManagerUserId = user.Id,
                            CreatedAt = DateTime.UtcNow,
                            OnboardingStep = 1,
                            IsApproved = true
                        };
                        
                        if (!string.IsNullOrEmpty(lat) && double.TryParse(lat, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out double parsedLat))
                            buildingToUse.Latitude = parsedLat;
                        if (!string.IsNullOrEmpty(lng) && double.TryParse(lng, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out double parsedLng))
                            buildingToUse.Longitude = parsedLng;
                            
                        _context.Buildings.Add(buildingToUse);
                        await _context.SaveChangesAsync();
                    }
                    else
                    {
                        var existingBlock = await _context.Buildings.FirstOrDefaultAsync(b => b.HousingComplexId == existingComplex.Id && b.BlockName == complexBlock);
                        if (existingBlock != null)
                        {
                            buildingToUse = existingBlock;
                        }
                        else
                        {
                            var anyBlock = await _context.Buildings.FirstOrDefaultAsync(b => b.HousingComplexId == existingComplex.Id);
                            buildingToUse = new Building
                            {
                                Name = $"{targetComplexName} - {complexBlock} Blok",
                                HasBlock = true,
                                BlockName = complexBlock ?? "",
                                BuildingNumber = anyBlock?.BuildingNumber ?? "",
                                StreetId = parsedStreetId,
                                HousingComplexId = existingComplex.Id,
                                CityId = cityId,
                                DistrictId = districtId,
                                NeighborhoodId = neighborhoodId,
                                ManagerUserId = user.Id,
                                CreatedAt = DateTime.UtcNow,
                                OnboardingStep = 1,
                                IsApproved = true
                            };
                            
                            if (!string.IsNullOrEmpty(lat) && double.TryParse(lat, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out double parsedLat))
                                buildingToUse.Latitude = parsedLat;
                            if (!string.IsNullOrEmpty(lng) && double.TryParse(lng, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out double parsedLng))
                                buildingToUse.Longitude = parsedLng;
                                
                            _context.Buildings.Add(buildingToUse);
                            await _context.SaveChangesAsync();
                        }
                    }
                }
                else
                {
                    if (buildingId == "NEW")
                    {
                        var dupBuilding = await GMK360.Web.Helpers.PropertyPortfolioHelper.FindDuplicateBuildingAsync(
                            _context, parsedStreetId, neighborhoodId, newBuildingName, newBuildingNo, normalBuildingBlockName);
                        if (dupBuilding != null)
                        {
                            var lbl = GMK360.Web.Helpers.PropertyPortfolioHelper.FormatBuildingChoiceLabel(dupBuilding);
                            return Ok(new
                            {
                                success = false,
                                duplicateBuilding = true,
                                existingBuildingId = dupBuilding.Id,
                                existingBuildingLabel = lbl,
                                message = $"Bu sokakta '{lbl}' binası zaten kayıtlıdır! Mükerrer kayıt oluşmaması için mevcut binayı seçerek devam edebilirsiniz."
                            });
                        }

                        buildingToUse = new Building
                        {
                            Name = newBuildingName ?? "",
                            HasBlock = !string.IsNullOrWhiteSpace(normalBuildingBlockName),
                            BlockName = normalBuildingBlockName ?? "",
                            BuildingNumber = newBuildingNo ?? "",
                            StreetId = parsedStreetId,
                            StreetName = "",
                            CityId = cityId,
                            DistrictId = districtId,
                            NeighborhoodId = neighborhoodId,
                            ManagerUserId = user.Id,
                            CreatedAt = DateTime.UtcNow,
                            OnboardingStep = 1,
                            IsApproved = true
                        };
                        
                        if (!string.IsNullOrEmpty(lat) && double.TryParse(lat, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out double parsedLat))
                            buildingToUse.Latitude = parsedLat;
                        if (!string.IsNullOrEmpty(lng) && double.TryParse(lng, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out double parsedLng))
                            buildingToUse.Longitude = parsedLng;
                            
                        _context.Buildings.Add(buildingToUse);
                        await _context.SaveChangesAsync();
                    }
                    else
                    {
                        int bId = 0;
                        if (int.TryParse(buildingId, out bId))
                        {
                            buildingToUse = await _context.Buildings.FindAsync(bId);
                        }
                        if (buildingToUse == null)
                        {
                            buildingToUse = await _context.Buildings.FirstOrDefaultAsync(b => b.StreetId == parsedStreetId);
                        }
                    }
                }

                string title = buildingToUse.Name;
                if (buildingToUse.HasBlock && !string.IsNullOrEmpty(buildingToUse.BlockName))
                    title += $" ({buildingToUse.BlockName} Blok)";
                title += $" No: {doorNumber}";

                if (editingProp != null)
                {
                    bool addressChanged = editingProp.BuildingId != buildingToUse.Id
                        || !string.Equals(editingProp.DoorNumber, doorNumber, StringComparison.OrdinalIgnoreCase);
                    editingProp.BuildingId = buildingToUse.Id;
                    editingProp.DoorNumber = doorNumber ?? editingProp.DoorNumber ?? "1";
                    if (parsedPropertySubTypeId > 0)
                    {
                        editingProp.SubTypeId = parsedPropertySubTypeId;
                    }
                    editingProp.UpdatedAt = DateTime.UtcNow;
                    if (addressChanged || string.IsNullOrWhiteSpace(editingProp.Title))
                    {
                        editingProp.Title = title ?? "";
                    }
                    await _context.SaveChangesAsync();
                    return Ok(new { success = true, propertyId = editingProp.Id });
                }

                var defaultStatus = await _context.DefinitionValues.FirstOrDefaultAsync(d => d.CategoryId == 1) ?? await _context.DefinitionValues.FirstOrDefaultAsync();
                var defaultType = await _context.DefinitionValues.FirstOrDefaultAsync(d => d.CategoryId == 2) ?? await _context.DefinitionValues.FirstOrDefaultAsync();
                
                var prop = new Property
                {
                    Title = title ?? "",
                    Description = "",
                    ICalUrl = "",
                    VideoFilePath = "",
                    VideoUrl = "",
                    RoomCount = "",
                    BuildingAge = "",
                    DeedStatus = "",
                    BlockNumber = "",
                    ParcelNumber = "",
                    UserId = user.Id,
                    State = ListingState.PrivateTracking,
                    BuildingId = buildingToUse.Id,
                    DoorNumber = doorNumber ?? "1",
                    CreatedAt = DateTime.UtcNow,
                    SubTypeId = parsedPropertySubTypeId,
                    StatusId = defaultStatus?.Id ?? 1,
                    TypeId = defaultType?.Id ?? 1,
                    DraftStep = 1 // Adım 1 tamamlandı
                };

                _context.Properties.Add(prop);
                await _context.SaveChangesAsync();

                return Ok(new { success = true, propertyId = prop.Id });
            }
            catch (Exception ex)
            {
                string errorMsg = ex.Message;
                if (ex.InnerException != null) errorMsg += " | Inner: " + ex.InnerException.Message;
                return BadRequest(errorMsg);
            }
        }

        [HttpPost]
        public async Task<IActionResult> SaveWizardStep2(
            int propertyId,
            string? title = null,
            int? grossArea = null,
            int? netArea = null,
            string? roomCount = null,
            int? bathroomCount = null,
            int? floorNumber = null,
            string? buildingAge = null,
            bool isFurnished = false,
            bool hasParking = false,
            bool hasElevator = false,
            bool hasShowerCabin = false)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return Unauthorized();

            var prop = await _context.Properties.FirstOrDefaultAsync(p => p.Id == propertyId && !p.IsDeleted && (p.UserId == user.Id || p.OwnerUserId == user.Id));
            if (prop == null) return BadRequest(new { success = false, message = "Güncellenecek daire kaydı bulunamadı." });

            if (!string.IsNullOrWhiteSpace(title)) prop.Title = title.Trim();
            prop.GrossArea = grossArea ?? 0;
            prop.NetArea = netArea ?? 0;
            prop.RoomCount = roomCount?.Trim() ?? "";
            prop.BathroomCount = bathroomCount ?? 1;
            prop.FloorNumber = floorNumber ?? 0;
            prop.BuildingAge = buildingAge?.Trim() ?? "";
            prop.IsFurnished = isFurnished;
            
            // To be thorough, we can add a text note about parking/elevator if we don't map them to exact DefinitionValues right now.
            // But we will use the existing DB features if possible. We will store it in Description for AI context if needed.
            string extraFeatures = "";
            if (hasParking) extraFeatures += "Kapalı Otopark, ";
            if (hasElevator) extraFeatures += "Asansör, ";
            if (hasShowerCabin) extraFeatures += "Duşakabin, ";
            if (isFurnished) extraFeatures += "Eşyalı, ";

            if (!string.IsNullOrEmpty(extraFeatures))
            {
                prop.Description = $"Sihirbaz Ek Özellikleri: {extraFeatures.TrimEnd(',', ' ')}";
            }

            if (prop.DraftStep > 0) prop.DraftStep = 2; // Sadece taslakken adımı ilerlet
            await _context.SaveChangesAsync();

            return Ok(new { success = true });
        }

        [HttpPost]
        public async Task<IActionResult> SaveWizardStep3(int propertyId, string userRole)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return Unauthorized();

            var prop = await _context.Properties.FirstOrDefaultAsync(p => p.Id == propertyId && !p.IsDeleted && (p.UserId == user.Id || p.OwnerUserId == user.Id));
            if (prop == null) return BadRequest(new { success = false, message = "Güncellenecek daire kaydı bulunamadı." });

            ManagementRole mRole = ManagementRole.Owner;
            bool isResident = true;
            
            if (userRole == "Tenant")
            {
                mRole = ManagementRole.Tenant;
                isResident = true;
            }
            else if (userRole == "OwnerLiving")
            {
                mRole = ManagementRole.Owner;
                isResident = true;
            }
            else if (userRole == "OwnerInvestment")
            {
                mRole = ManagementRole.Owner;
                isResident = false;
            }

            prop.ManagementRole = mRole;
            prop.IsResident = isResident;
            if (prop.DraftStep > 0) prop.DraftStep = 3; // Sadece taslakken adımı ilerlet

            await _context.SaveChangesAsync();
            return Ok(new { success = true });
        }

        [HttpPost]
        public async Task<IActionResult> UpdatePropertyQuickAddress(
            int propertyId,
            string buildingName,
            string? buildingNo = null,
            string? blockName = null,
            string? doorNumber = null)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return Unauthorized();

            var prop = await _context.Properties
                .Include(p => p.Building)
                .FirstOrDefaultAsync(p => p.Id == propertyId && !p.IsDeleted && (p.UserId == user.Id || p.OwnerUserId == user.Id));
            if (prop == null) return BadRequest(new { success = false, message = "Daire kaydı bulunamadı." });

            var cleanBuilding = (buildingName ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(cleanBuilding))
            {
                return BadRequest(new { success = false, message = "Bina / Site adı boş olamaz." });
            }

            var cleanBlock = (blockName ?? string.Empty).Trim();
            var cleanNo = (buildingNo ?? string.Empty).Trim();
            var cleanDoor = string.IsNullOrWhiteSpace(doorNumber) ? (prop.DoorNumber ?? "1") : doorNumber.Trim();

            Building? targetBuilding = prop.Building;
            if (targetBuilding != null)
            {
                bool sharedWithOthers = await _context.Properties.AnyAsync(p =>
                        !p.IsDeleted && p.BuildingId == targetBuilding.Id && p.UserId != user.Id && p.OwnerUserId != user.Id)
                    || await _context.BuildingUnits.AnyAsync(u =>
                        u.BuildingId == targetBuilding.Id && u.OwnerUserId != null && u.OwnerUserId != user.Id);

                if (!sharedWithOthers)
                {
                    targetBuilding.Name = cleanBuilding;
                    targetBuilding.BlockName = cleanBlock;
                    targetBuilding.HasBlock = !string.IsNullOrWhiteSpace(cleanBlock);
                    if (!string.IsNullOrWhiteSpace(cleanNo)) targetBuilding.BuildingNumber = cleanNo;
                }
                else
                {
                    var dup = await GMK360.Web.Helpers.PropertyPortfolioHelper.FindDuplicateBuildingAsync(
                        _context, targetBuilding.StreetId, targetBuilding.NeighborhoodId, cleanBuilding, cleanNo, cleanBlock);
                    if (dup != null)
                    {
                        targetBuilding = dup;
                    }
                    else
                    {
                        targetBuilding = new Building
                        {
                            Name = cleanBuilding,
                            HasBlock = !string.IsNullOrWhiteSpace(cleanBlock),
                            BlockName = cleanBlock,
                            BuildingNumber = string.IsNullOrWhiteSpace(cleanNo) ? targetBuilding.BuildingNumber : cleanNo,
                            StreetId = targetBuilding.StreetId,
                            StreetName = targetBuilding.StreetName ?? "",
                            CityId = targetBuilding.CityId,
                            DistrictId = targetBuilding.DistrictId,
                            NeighborhoodId = targetBuilding.NeighborhoodId,
                            ManagerUserId = user.Id,
                            CreatedByUserId = user.Id,
                            CreatedAt = DateTime.UtcNow,
                            OnboardingStep = 1,
                            IsApproved = true
                        };
                        _context.Buildings.Add(targetBuilding);
                        await _context.SaveChangesAsync();
                    }
                    prop.BuildingId = targetBuilding.Id;
                }
            }

            string newTitle = cleanBuilding;
            if (targetBuilding != null && targetBuilding.HasBlock && !string.IsNullOrWhiteSpace(targetBuilding.BlockName))
            {
                newTitle += $" ({targetBuilding.BlockName} Blok)";
            }
            newTitle += $" No: {cleanDoor}";

            prop.DoorNumber = cleanDoor;
            prop.Title = newTitle;
            prop.UpdatedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync();

            return Ok(new
            {
                success = true,
                buildingName = cleanBuilding,
                doorNumber = cleanDoor,
                propertyTitle = newTitle,
                message = $"Adres bilgisi '{newTitle}' olarak güncellendi."
            });
        }

        [HttpPost]
        public async Task<IActionResult> SaveWizardStep4(
            int propertyId, decimal? duesAmount, decimal? duesDay, decimal? rentAmount, int? rentPaymentDay, 
            DateTime? contractStartDate, DateTime? contractEndDate, string? payeeFirstName, string? payeeLastName, bool useIyzico, 
            string? waterInstitution, string? waterSubscriberNo, 
            string? electricityInstitution, string? electricitySubscriberNo,
            string? tenantFirstName, string? tenantLastName, string? tenantPhone, string? tenantEmail, string? tenantIdentityNumber,
            bool isUtilitiesOnOwner, IFormFile? leaseContractFile)
        {
            try
            {
                string? payeeName = (!string.IsNullOrWhiteSpace(payeeFirstName) || !string.IsNullOrWhiteSpace(payeeLastName)) 
                    ? $"{payeeFirstName} {payeeLastName}".Trim() : null;
                    
                string? tenantName = (!string.IsNullOrWhiteSpace(tenantFirstName) || !string.IsNullOrWhiteSpace(tenantLastName)) 
                    ? $"{tenantFirstName} {tenantLastName}".Trim() : null;
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return Unauthorized();

            var prop = await _context.Properties.FirstOrDefaultAsync(p => p.Id == propertyId && !p.IsDeleted && (p.UserId == user.Id || p.OwnerUserId == user.Id));
            if (prop == null) return BadRequest(new { success = false, message = "Güncellenecek daire kaydı bulunamadı." });

            prop.Dues = duesAmount;
            prop.Price = rentAmount ?? 0;
            prop.ContractStartDate = contractStartDate;
            prop.ContractEndDate = contractEndDate;
            
            // Eğer OwnerInvestment ise Kiracı Bilgileri gelir
            if (prop.ManagementRole == ManagementRole.Owner && !prop.IsResident)
            {
                prop.TenantName = tenantName;
                prop.TenantPhone = tenantPhone;
                prop.TenantEmail = tenantEmail;
                prop.TenantIdentityNumber = tenantIdentityNumber;
                prop.IsUtilitiesOnOwner = isUtilitiesOnOwner;
            }

            // Dosya yükleme (Kira Sözleşmesi)
            if (leaseContractFile != null && leaseContractFile.Length > 0)
            {
                var uploadsFolder = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot", "uploads", "contracts");
                if (!Directory.Exists(uploadsFolder))
                {
                    Directory.CreateDirectory(uploadsFolder);
                }
                var uniqueFileName = Guid.NewGuid().ToString() + "_" + Path.GetFileName(leaseContractFile.FileName);
                var filePath = Path.Combine(uploadsFolder, uniqueFileName);
                using (var fileStream = new FileStream(filePath, FileMode.Create))
                {
                    await leaseContractFile.CopyToAsync(fileStream);
                }
                prop.LeaseContractFilePath = "/uploads/contracts/" + uniqueFileName;
            }

            prop.DraftStep = 0; // Taslaktan çıktı

            await UpsertWizardLiabilityAsync(prop.Id, "Aidat", "Apartman / Site Aidatı", "Daire Aidatı", duesAmount, duesDay.HasValue ? (int)duesDay.Value : 15);
            if (prop.ManagementRole == ManagementRole.Tenant)
            {
                await UpsertWizardLiabilityAsync(prop.Id, "Kira", "Ev Kirası", payeeName ?? "Ev Sahibi", rentAmount, rentPaymentDay ?? 1);
            }
            if (!string.IsNullOrWhiteSpace(waterSubscriberNo) || !string.IsNullOrWhiteSpace(waterInstitution))
            {
                await UpsertWizardLiabilityAsync(prop.Id, "Su", string.IsNullOrWhiteSpace(waterInstitution) ? "Su Faturası" : $"{waterInstitution.Trim()} Su", string.IsNullOrWhiteSpace(waterSubscriberNo) ? "-" : waterSubscriberNo.Trim(), null, 15);
            }
            if (!string.IsNullOrWhiteSpace(electricitySubscriberNo) || !string.IsNullOrWhiteSpace(electricityInstitution))
            {
                await UpsertWizardLiabilityAsync(prop.Id, "Elektrik", string.IsNullOrWhiteSpace(electricityInstitution) ? "Elektrik Faturası" : $"{electricityInstitution.Trim()} Elektrik", string.IsNullOrWhiteSpace(electricitySubscriberNo) ? "-" : electricitySubscriberNo.Trim(), null, 15);
            }

            await _context.SaveChangesAsync();
            
            // Vergi ve Yükümlülükleri Otomatik Ata
            await _financialEngine.AssignObligationsToPropertyAsync(prop.Id);

            bool isInvestor = prop.ManagementRole == ManagementRole.Owner && !prop.IsResident;
            TempData["SuccessMessage"] = isInvestor
                ? $"'{prop.Title}' kurulumu tamamlandı!"
                : $"'{prop.Title}' kurulumu tamamlandı! Aidat ve abonelikleriniz ajandanıza işlendi.";

            return Ok(new
            {
                success = true,
                redirectUrl = isInvestor
                    ? $"/DigitalHome/Index?tab=properties"
                    : $"/DigitalHome/Index?tab=household"
            });
            }
            catch (Exception ex)
            {
                return BadRequest(new { success = false, message = ex.Message });
            }
        }

        private async Task UpsertWizardLiabilityAsync(
            int propertyId,
            string category,
            string defaultTitle,
            string referenceNumber,
            decimal? amount,
            int dueDay)
        {
            if (amount.HasValue && amount.Value <= 0 && string.Equals(category, "Aidat", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
            if (amount.HasValue && amount.Value <= 0 && string.Equals(category, "Kira", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
            if (!amount.HasValue && (category == "Aidat" || category == "Kira"))
            {
                return;
            }

            string catTag = $"[CAT:{category}]";
            var existing = await _context.PropertyLiabilities
                .FirstOrDefaultAsync(l => !l.IsDeleted && l.PropertyId == propertyId && l.Title.StartsWith(catTag));

            int safeDay = Math.Clamp(dueDay <= 0 ? 15 : dueDay, 1, 31);
            if (existing != null)
            {
                existing.Title = GMK360.Web.Helpers.PropertyPortfolioHelper.EncodeCategorizedTitle(category, defaultTitle);
                if (!string.IsNullOrWhiteSpace(referenceNumber) && referenceNumber != "-")
                {
                    existing.ReferenceNumber = referenceNumber;
                }
                if (amount.HasValue) existing.RecurringAmount = amount.Value;
                existing.DueDayOfMonth = safeDay;
                existing.UpdatedAt = DateTime.UtcNow;
            }
            else
            {
                _context.PropertyLiabilities.Add(new PropertyLiability
                {
                    PropertyId = propertyId,
                    Title = GMK360.Web.Helpers.PropertyPortfolioHelper.EncodeCategorizedTitle(category, defaultTitle),
                    ReferenceNumber = string.IsNullOrWhiteSpace(referenceNumber) ? "-" : referenceNumber,
                    DueDayOfMonth = safeDay,
                    RecurringAmount = amount ?? 0m,
                    CreatedAt = DateTime.UtcNow
                });
            }
        }

        // POST: Yeni Mülk Ekle (Sadece Takip Amaçlı)
        [HttpPost]
        public async Task<IActionResult> AddProperty(string title, ManagementRole role, string roomCount)
        {
            var user = await _userManager.GetUserAsync(User);
            
            // Bireysel Kullanıcı Abonelik Limiti Kontrolü
            if (user.UserType == GMK360.Core.Entities.Identity.UserType.Individual)
            {
                var existingPropertyCount = await _context.Properties.CountAsync(p => p.UserId == user.Id);
                var hasActiveSubscription = await _context.UserSubscriptions
                    .AnyAsync(s => s.UserId == user.Id && s.IsActive && s.EndDate >= DateTime.UtcNow);

                if (existingPropertyCount >= 1 && !hasActiveSubscription)
                {
                    TempData["ErrorMessage"] = "Ücretsiz kullanım limitinizi (1 Ev) doldurdunuz. Daha fazla ev eklemek veya Yapay Zeka özelliklerini kullanmak için Bireysel Premium Paketi'ne geçin.";
                    return RedirectToAction("Packages", "Subscription");
                }
            }
            
            var newProperty = new Property
            {
                Title = title,
                UserId = user.Id,
                State = ListingState.PrivateTracking,
                ManagementRole = role,
                RoomCount = roomCount,
                CreatedAt = DateTime.Now
            };

            _context.Properties.Add(newProperty);
            await _context.SaveChangesAsync();

            // Vergi ve Yükümlülükleri Otomatik Ata
            await _financialEngine.AssignObligationsToPropertyAsync(newProperty.Id);

            return RedirectToAction(nameof(Index));
        }

        // GET: Mülk Detay ve Yönetim (Dashboard)
        public async Task<IActionResult> Details(int id)
        {
            try
            {
                var user = await _userManager.GetUserAsync(User);
                var property = await _context.Properties
                    .Include(p => p.Building)
                    .Include(p => p.Liabilities)
                        .ThenInclude(l => l.UtilityCompany)
                    .Include(p => p.Liabilities)
                        .ThenInclude(l => l.LiabilityType)
                    .Include(p => p.Payments)
                    .FirstOrDefaultAsync(p => p.Id == id && p.UserId == user.Id);

                if (property == null) return NotFound();

                // Sadece Aktif Dağıtım Firmalarını al
                ViewBag.UtilityCompanies = await _context.UtilityCompanies.Where(u => u.IsActive).OrderBy(u => u.Name).ToListAsync();
                
                // Dinamik Vergi/Yükümlülük türlerini ViewBag'e at (Tüm kurallar)
                ViewBag.ObligationTypes = await _context.FinancialObligationTypes.Where(f => f.IsActive).OrderBy(f => f.Name).ToListAsync();
                
                // Mülke atanmış sistem takvimini getir
                var schedules = await _context.PropertyFinancialSchedules
                    .Include(s => s.ObligationType)
                    .Where(s => s.PropertyId == id)
                    .OrderBy(s => s.DueDate)
                    .ToListAsync();

                // SELF-HEALING: Eğer takvim boşsa (eski kayıtlar için), otomatik oluştur
                if (!schedules.Any() && property.Type != null && property.ManagementRole != null)
                {
                    await _financialEngine.AssignObligationsToPropertyAsync(property.Id);
                    
                    // Yeniden çek
                    schedules = await _context.PropertyFinancialSchedules
                        .Include(s => s.ObligationType)
                        .Where(s => s.PropertyId == id)
                        .OrderBy(s => s.DueDate)
                        .ToListAsync();
                }
                
                ViewBag.Schedules = schedules;

                // Eğer varsa manuel girilmiş eski geçmiş (PropertyFinancialRecord)
                ViewBag.Expenses = await _context.PropertyFinancialRecords
                    .Where(f => f.PropertyId == id)
                    .OrderByDescending(f => f.DueDate)
                    .ToListAsync();

                return View(property);
            }
            catch (Exception ex)
            {
                TempData["ErrorMessage"] = "Mülk detayları yüklenirken bir hata oluştu: " + ex.Message;
                return RedirectToAction(nameof(Index));
            }
        }

        [HttpPost]
        public async Task<IActionResult> EditTenant(int propertyId, string tenantFirstName, string tenantLastName, string tenantPhone, string tenantEmail, int? occupantType, decimal? rayicBedel, decimal? rentAmount)
        {
            var user = await _userManager.GetUserAsync(User);
            var property = await _context.Properties.FirstOrDefaultAsync(p => p.Id == propertyId && p.UserId == user.Id);
            
            if (property == null) return NotFound();

            property.TenantName = $"{tenantFirstName?.Trim().ToUpper()} {tenantLastName?.Trim().ToUpper()}".Trim();
            property.TenantPhone = tenantPhone?.Trim();
            property.TenantEmail = tenantEmail?.Trim();

            if (occupantType.HasValue)
            {
                property.OccupantType = (GMK360.Core.Entities.Enums.OccupantType)occupantType.Value;
                
                if (property.OccupantType == GMK360.Core.Entities.Enums.OccupantType.PayingTenant)
                {
                    property.RentAmount = rentAmount;
                    property.PropertyTaxBaseValue = null; // Kiracı varsa rayiç bedele gerek yok
                }
                else if (property.OccupantType == GMK360.Core.Entities.Enums.OccupantType.NonExemptResident)
                {
                    property.PropertyTaxBaseValue = rayicBedel;
                    property.RentAmount = null; // Emsal kira hesaplanacak
                }
                else
                {
                    // Muaf durumlar
                    property.RentAmount = 0;
                    property.PropertyTaxBaseValue = null;
                }
            }

            await _context.SaveChangesAsync();
            return RedirectToAction(nameof(Details), new { id = propertyId });
        }

        private async Task<Property> EnsureDefaultTrackingPropertyAsync(ApplicationUser user)
        {
            var prop = await _context.Properties
                .Where(p => !p.IsDeleted && (p.UserId == user.Id || p.OwnerUserId == user.Id))
                .OrderByDescending(p => p.State == ListingState.PrivateTracking)
                .ThenBy(p => p.Id)
                .FirstOrDefaultAsync();
            if (prop != null) return prop;

            var (cityId, districtId, neighborhoodId) = await GMK360.Web.Helpers.PropertyPortfolioHelper.EnsureValidLocationAsync(_context, null, null, null);
            var building = new Building
            {
                Name = $"{GMK360.Web.Helpers.PropertyPortfolioHelper.GetPersonalFullName(user, "Kişisel")} - Evim",
                BlockName = "Müstakil / Daire",
                StreetName = "Adres Belirtilmedi",
                BuildingNumber = "1",
                TotalUnits = 1,
                TotalFloors = 1,
                CityId = cityId,
                DistrictId = districtId,
                NeighborhoodId = neighborhoodId,
                ManagerUserId = user.Id,
                CreatedByUserId = user.Id,
                CreatedAt = DateTime.UtcNow,
                IsApproved = true
            };
            _context.Buildings.Add(building);
            await _context.SaveChangesAsync();

            var statusDef = await _context.DefinitionValues.FirstOrDefaultAsync(v => v.SystemCode == "RENT")
                         ?? await _context.DefinitionValues.OrderBy(v => v.Id).FirstOrDefaultAsync();
            var typeDef = await _context.DefinitionValues.FirstOrDefaultAsync(v => v.SystemCode == "RESIDENTIAL")
                       ?? await _context.DefinitionValues.OrderBy(v => v.Id).FirstOrDefaultAsync();

            prop = new Property
            {
                Title = "Evim / Kişisel Bütçe Takibi",
                Description = "Daire içi sabit giderler, faturalar ve aile bütçe ajandası",
                Price = 0m,
                Currency = "TRY",
                GrossArea = 100,
                NetArea = 85,
                RoomCount = "3+1",
                State = ListingState.PrivateTracking,
                ManagementRole = ManagementRole.Owner,
                IsResident = true,
                BuildingId = building.Id,
                UserId = user.Id,
                OwnerUserId = user.Id,
                StatusId = statusDef?.Id ?? 1,
                TypeId = typeDef?.Id ?? 1,
                CreatedAt = DateTime.UtcNow
            };
            _context.Properties.Add(prop);
            await _context.SaveChangesAsync();
            return prop;
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SaveSubscription(
            int id,
            int propertyId,
            string? category,
            string title,
            int? utilityCompanyId,
            string? referenceNumber,
            decimal? amount,
            int? dueDayOfMonth,
            bool isVariableDay = false,
            bool returnToIndex = false)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return Unauthorized();

            Property? property = null;
            if (propertyId > 0)
            {
                property = await _context.Properties.FirstOrDefaultAsync(p => p.Id == propertyId && !p.IsDeleted && (p.UserId == user.Id || p.OwnerUserId == user.Id));
                if (property == null) return NotFound();
            }
            else
            {
                property = await EnsureDefaultTrackingPropertyAsync(user);
            }

            bool isIncome = string.Equals(category?.Trim(), "Gelir", StringComparison.OrdinalIgnoreCase);

            if (string.IsNullOrWhiteSpace(title))
            {
                TempData["ErrorMessage"] = isIncome ? "Lütfen gelir başlığını yazınız (ör. Maaşım, Hakediş)." : "Lütfen ödeme / fatura başlığını yazınız.";
                return RedirectToAction(nameof(Index), new { tab = "household" });
            }

            var encodedTitle = GMK360.Web.Helpers.PropertyPortfolioHelper.EncodeCategorizedTitle(category, title);
            int? safeDueDay = (isVariableDay || (isIncome && (!dueDayOfMonth.HasValue || dueDayOfMonth.Value <= 0)))
                ? null
                : (dueDayOfMonth.HasValue ? Math.Clamp(dueDayOfMonth.Value, 1, 31) : 15);
            var safeRef = string.IsNullOrWhiteSpace(referenceNumber) ? "-" : referenceNumber.Trim();

            if (id > 0)
            {
                var existing = await _context.PropertyLiabilities
                    .Include(l => l.Property)
                    .FirstOrDefaultAsync(l => l.Id == id && !l.IsDeleted && (l.Property.UserId == user.Id || l.Property.OwnerUserId == user.Id));
                if (existing == null) return NotFound();

                existing.Title = encodedTitle;
                existing.UtilityCompanyId = utilityCompanyId;
                existing.ReferenceNumber = safeRef;
                existing.RecurringAmount = amount ?? 0m;
                existing.DueDayOfMonth = safeDueDay;
                existing.UpdatedAt = DateTime.UtcNow;
                await _context.SaveChangesAsync();
                TempData["SuccessMessage"] = $"'{title.Trim()}' kalemi güncellendi.";
                return returnToIndex || propertyId <= 0
                    ? RedirectToAction(nameof(Index), new { tab = "household" })
                    : RedirectToAction(nameof(Details), new { id = existing.PropertyId });
            }

            var liability = new PropertyLiability
            {
                PropertyId = property.Id,
                UtilityCompanyId = utilityCompanyId,
                ReferenceNumber = safeRef,
                Title = encodedTitle,
                RecurringAmount = amount ?? 0m,
                DueDayOfMonth = safeDueDay,
                CreatedAt = DateTime.UtcNow
            };

            _context.PropertyLiabilities.Add(liability);
            await _context.SaveChangesAsync();

            TempData["SuccessMessage"] = safeDueDay.HasValue
                ? $"'{title.Trim()}' her ayın {safeDueDay.Value}. günü için bütçe ajandanıza eklendi."
                : $"'{title.Trim()}' değişken tarihli kalem olarak bütçe ajandanıza eklendi.";
            return returnToIndex || propertyId <= 0
                ? RedirectToAction(nameof(Index), new { tab = "household" })
                : RedirectToAction(nameof(Details), new { id = property.Id });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ToggleHouseholdBillPaid(int liabilityId, decimal? paidAmount = null, string? receiptNote = null)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return Unauthorized();

            var liability = await _context.PropertyLiabilities
                .Include(l => l.Property)
                .FirstOrDefaultAsync(l => l.Id == liabilityId && !l.IsDeleted && (l.Property.UserId == user.Id || l.Property.OwnerUserId == user.Id));
            if (liability == null) return NotFound();

            var now = DateTime.Now;
            var startOfMonth = new DateTime(now.Year, now.Month, 1);
            var endOfMonth = startOfMonth.AddMonths(1).AddDays(-1);
            var tag = GMK360.Web.Helpers.PropertyPortfolioHelper.BuildBillPeriodTag(liability.Id, now.Year, now.Month);
            var (cat, cleanTitle, _, _) = GMK360.Web.Helpers.PropertyPortfolioHelper.ResolveBillCategoryMeta(liability.Title);
            bool isIncome = string.Equals(cat, "Gelir", StringComparison.OrdinalIgnoreCase);

            var existing = await _context.PropertyFinancialRecords
                .FirstOrDefaultAsync(r => !r.IsDeleted
                    && r.PropertyId == liability.PropertyId
                    && r.ExpenseCategory == "HaneOdeme"
                    && r.DueDate >= startOfMonth
                    && r.DueDate <= endOfMonth
                    && r.Description.Contains(tag));

            if (existing != null && existing.IsCompleted && !paidAmount.HasValue)
            {
                existing.IsCompleted = false;
                existing.PaidAmount = 0m;
                existing.UpdatedAt = DateTime.UtcNow;
                await _context.SaveChangesAsync();
                TempData["SuccessMessage"] = isIncome
                    ? $"'{cleanTitle}' giriş işareti geri alındı."
                    : $"'{cleanTitle}' ödeme işareti geri alındı (Bekliyor).";
            }
            else
            {
                decimal amt = paidAmount.HasValue && paidAmount.Value >= 0
                    ? paidAmount.Value
                    : (liability.RecurringAmount ?? 0m);
                var safeNote = string.IsNullOrWhiteSpace(receiptNote) ? "" : $" [NOT:{receiptNote.Trim().Replace("]", "")}]";
                var fullDesc = $"{tag}{safeNote} {cleanTitle}";

                if (existing != null)
                {
                    existing.IsCompleted = true;
                    existing.Description = fullDesc;
                    existing.TotalAmount = amt;
                    existing.PaidAmount = amt;
                    existing.DueDate = DateTime.Now;
                    existing.UpdatedAt = DateTime.UtcNow;
                }
                else
                {
                    _context.PropertyFinancialRecords.Add(new PropertyFinancialRecord
                    {
                        PropertyId = liability.PropertyId,
                        ExpenseCategory = "HaneOdeme",
                        Description = fullDesc,
                        TotalAmount = amt,
                        PaidAmount = amt,
                        DueDate = DateTime.Now,
                        IsCompleted = true,
                        DocumentUrl = "",
                        CreatedAt = DateTime.UtcNow
                    });
                }

                await _context.SaveChangesAsync();
                if (isIncome)
                {
                    decimal expected = liability.RecurringAmount ?? 0m;
                    if (expected > 0 && amt < expected)
                    {
                        TempData["SuccessMessage"] = $"'{cleanTitle}' için {amt:N0} ₺ hesaba geçti ({(expected - amt):N0} ₺ kesinti / eksik kaydedildi).";
                    }
                    else if (expected > 0 && amt > expected)
                    {
                        TempData["SuccessMessage"] = $"'{cleanTitle}' için {amt:N0} ₺ hesaba geçti (+{(amt - expected):N0} ₺ fazla).";
                    }
                    else
                    {
                        TempData["SuccessMessage"] = $"'{cleanTitle}' ({amt:N0} ₺) hesaba geçti olarak işaretlendi.";
                    }
                }
                else
                {
                    TempData["SuccessMessage"] = $"'{cleanTitle}' bu ay ({amt:N0} ₺) ödendi olarak işaretlendi.";
                }
            }

            return RedirectToAction(nameof(Index), new { tab = "household" });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteHouseholdBill(int liabilityId)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return Unauthorized();

            var liability = await _context.PropertyLiabilities
                .Include(l => l.Property)
                .FirstOrDefaultAsync(l => l.Id == liabilityId && !l.IsDeleted && (l.Property.UserId == user.Id || l.Property.OwnerUserId == user.Id));
            if (liability == null) return NotFound();

            var (_, cleanTitle, _, _) = GMK360.Web.Helpers.PropertyPortfolioHelper.ResolveBillCategoryMeta(liability.Title);
            liability.IsDeleted = true;
            liability.UpdatedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync();

            TempData["SuccessMessage"] = $"'{cleanTitle}' bütçe ajandanızdan silindi.";
            return RedirectToAction(nameof(Index), new { tab = "household" });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> LoadSampleHouseholdTemplate()
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return Unauthorized();

            var prop = await EnsureDefaultTrackingPropertyAsync(user);
            var existingCount = await _context.PropertyLiabilities.CountAsync(l => !l.IsDeleted && l.PropertyId == prop.Id);
            if (existingCount == 0)
            {
                var samples = new[]
                {
                    new PropertyLiability { PropertyId = prop.Id, Title = "[CAT:Aidat] Apartman / Site Aidatı", ReferenceNumber = "Daire Aidatı", DueDayOfMonth = 5, RecurringAmount = 850m, CreatedAt = DateTime.UtcNow },
                    new PropertyLiability { PropertyId = prop.Id, Title = "[CAT:Çocuk Eğitim / Kurs] Çocuk Yabancı Dil / Spor Kursu", ReferenceNumber = "Aylık Taksit", DueDayOfMonth = 10, RecurringAmount = 3200m, CreatedAt = DateTime.UtcNow },
                    new PropertyLiability { PropertyId = prop.Id, Title = "[CAT:Elektrik] Ev Elektrik Faturası", ReferenceNumber = "Tesisat 10482910", DueDayOfMonth = 12, RecurringAmount = 780m, CreatedAt = DateTime.UtcNow },
                    new PropertyLiability { PropertyId = prop.Id, Title = "[CAT:Doğalgaz] Doğalgaz & Kombi Faturası", ReferenceNumber = "Abone 59201948", DueDayOfMonth = 18, RecurringAmount = 1450m, CreatedAt = DateTime.UtcNow },
                    new PropertyLiability { PropertyId = prop.Id, Title = "[CAT:Su] Şebeke Su Faturası", ReferenceNumber = "Sayaç 3829104", DueDayOfMonth = 20, RecurringAmount = 390m, CreatedAt = DateTime.UtcNow },
                    new PropertyLiability { PropertyId = prop.Id, Title = "[CAT:İnternet / TV] Ev Fiber İnternet & Yayın", ReferenceNumber = "88291039", DueDayOfMonth = 22, RecurringAmount = 520m, CreatedAt = DateTime.UtcNow },
                    new PropertyLiability { PropertyId = prop.Id, Title = "[CAT:Cep Telefonu] Aile Cep Telefonu Faturaları", ReferenceNumber = "3 Hat", DueDayOfMonth = 25, RecurringAmount = 1100m, CreatedAt = DateTime.UtcNow }
                };
                _context.PropertyLiabilities.AddRange(samples);
                await _context.SaveChangesAsync();
                TempData["SuccessMessage"] = "Örnek aylık hane & sabit ödeme ajandası eklendi! Tutarları veya günleri istediğiniz gibi düzenleyip silebilirsiniz.";
            }

            return RedirectToAction(nameof(Index), new { tab = "household" });
        }



        [HttpPost]
        public async Task<IActionResult> EditPropertySettings(
            int propertyId, string title, string roomCount, string propertyStatus, 
            int netArea, int grossArea, int bathroomCount, int? balconyCount, int? wcCount, 
            string buildingAge, int floorNumber, string isFurnished, string furnitureDetails, 
            string trackingAgentName)
        {
            var user = await _userManager.GetUserAsync(User);
            var property = await _context.Properties.FirstOrDefaultAsync(p => p.Id == propertyId && p.UserId == user.Id);
            if (property == null) return NotFound();

            property.Title = title;
            property.RoomCount = roomCount;
            property.NetArea = netArea;
            property.GrossArea = grossArea;
            property.BathroomCount = bathroomCount;
            property.BalconyCount = balconyCount;
            property.WcCount = wcCount;
            property.BuildingAge = buildingAge;
            property.FloorNumber = floorNumber;
            property.TrackingAgentName = trackingAgentName;
            
            bool parsedIsFurnished = false;
            if (!string.IsNullOrEmpty(isFurnished) && (isFurnished.ToLower() == "true" || isFurnished == "1" || isFurnished.ToLower() == "on"))
                parsedIsFurnished = true;
                
            property.IsFurnished = parsedIsFurnished;
            property.FurnitureDetails = parsedIsFurnished ? furnitureDetails : null;

            if(propertyStatus == "Passive")
            {
                // Enum yapısına göre pasife al (Örn: Sold/Passive vs.)
                // property.State = ListingState.Passive;
            }

            await _context.SaveChangesAsync();
            return RedirectToAction(nameof(Details), new { id = propertyId });
        }

        [HttpGet]
        public async Task<IActionResult> GetOtherUnitsInBuilding(int currentPropertyId)
        {
            var user = await _userManager.GetUserAsync(User);
            var currentProp = await _context.Properties.FirstOrDefaultAsync(p => p.Id == currentPropertyId && p.UserId == user.Id);
            if (currentProp == null || !currentProp.ComplexId.HasValue) return Json(new object[] { });

            var otherUnits = await _context.Properties
                .Where(p => p.UserId == user.Id && p.ComplexId == currentProp.ComplexId && p.Id != currentProp.Id)
                .Select(p => new {
                    id = p.Id,
                    unitNumber = p.UnitNumber,
                    title = p.Title
                })
                .OrderBy(p => p.unitNumber)
                .ToListAsync();

            return Json(otherUnits);
        }

        [HttpPost]
        public async Task<IActionResult> CopyPropertySettings(int sourcePropertyId, List<int> targetPropertyIds, List<string> options)
        {
            var user = await _userManager.GetUserAsync(User);
            var source = await _context.Properties
                .Include(p => p.Features)
                .Include(p => p.Images)
                .FirstOrDefaultAsync(p => p.Id == sourcePropertyId && p.UserId == user.Id);

            if (source == null || targetPropertyIds == null || !targetPropertyIds.Any())
                return RedirectToAction(nameof(Details), new { id = sourcePropertyId });

            var targets = await _context.Properties
                .Include(p => p.Features)
                .Include(p => p.Images)
                .Where(p => targetPropertyIds.Contains(p.Id) && p.UserId == user.Id)
                .ToListAsync();

            bool copyPhysical = options != null && options.Contains("Physical");
            bool copyFurniture = options != null && options.Contains("Furniture");
            bool copyMedia = options != null && options.Contains("Media");
            bool copyTracking = options != null && options.Contains("Tracking");

            foreach (var target in targets)
            {
                if (copyPhysical)
                {
                    target.GrossArea = source.GrossArea;
                    target.NetArea = source.NetArea;
                    target.RoomCount = source.RoomCount;
                    target.BathroomCount = source.BathroomCount;
                    target.WcCount = source.WcCount;
                    target.BalconyCount = source.BalconyCount;
                    target.FloorNumber = source.FloorNumber;
                    target.BuildingAge = source.BuildingAge;
                }

                if (copyFurniture)
                {
                    target.IsFurnished = source.IsFurnished;
                    target.FurnitureDetails = source.FurnitureDetails;
                }

                if (copyTracking)
                {
                    target.TrackingAgentName = source.TrackingAgentName;
                }

                if (copyMedia)
                {
                    target.VideoUrl = source.VideoUrl;
                    target.VideoFilePath = source.VideoFilePath;
                    
                    if (target.Images != null && target.Images.Any())
                    {
                        _context.PropertyImages.RemoveRange(target.Images);
                    }
                    
                    target.Images = new List<PropertyImage>();
                    if (source.Images != null)
                    {
                        foreach (var img in source.Images)
                        {
                            target.Images.Add(new PropertyImage
                            {
                                ImageUrl = img.ImageUrl,
                                IsCover = img.IsCover,
                                SortOrder = img.SortOrder,
                                RoomTag = img.RoomTag,
                                IsVideo = img.IsVideo
                            });
                        }
                    }
                }
            }

            await _context.SaveChangesAsync();
            TempData["SuccessMessage"] = $"{targets.Count} adet daire başarıyla kopyalandı ve güncellendi.";
            return RedirectToAction(nameof(Details), new { id = sourcePropertyId });
        }

        [HttpPost]
        public async Task<IActionResult> AddExpense(int propertyId, string category, string description, decimal amount, DateTime dueDate, IFormFile document, bool applyToBuilding = false)
        {
            var user = await _userManager.GetUserAsync(User);
            var property = await _context.Properties.FirstOrDefaultAsync(p => p.Id == propertyId && p.UserId == user.Id);
            if (property == null) return NotFound();

            string documentUrl = "";

            if (document != null && document.Length > 0)
            {
                var extension = Path.GetExtension(document.FileName).ToLower();
                var fileName = Guid.NewGuid().ToString() + extension;
                var uploadsFolder = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot", "uploads", "documents");
                Directory.CreateDirectory(uploadsFolder);
                var filePath = Path.Combine(uploadsFolder, fileName);

                using (var stream = new FileStream(filePath, FileMode.Create))
                {
                    await document.CopyToAsync(stream);
                }

                documentUrl = $"/uploads/documents/{fileName}";
            }

            var propertiesToApply = new List<Property> { property };

            if (applyToBuilding && property.BuildingId > 0)
            {
                var otherProperties = await _context.Properties
                    .Where(p => p.UserId == user.Id && p.BuildingId == property.BuildingId && p.Id != propertyId && !p.IsDeleted)
                    .ToListAsync();
                
                propertiesToApply.AddRange(otherProperties);
            }

            foreach (var p in propertiesToApply)
            {
                var expense = new PropertyFinancialRecord
                {
                    PropertyId = p.Id,
                    ExpenseCategory = category,
                    Description = description,
                    TotalAmount = amount,
                    DueDate = dueDate,
                    DocumentUrl = documentUrl,
                    CreatedAt = DateTime.Now
                };

                _context.PropertyFinancialRecords.Add(expense);
            }

            await _context.SaveChangesAsync();

            // AI/n8n Entegrasyonu: Tadilat (Fault) bildirimiyse webhook'u tetikle
            if (category == "Tadilat")
            {
                var faultData = new
                {
                    UserId = user.Id,
                    UserEmail = user.Email,
                    PropertyId = propertyId,
                    Description = description,
                    Amount = amount,
                    Date = DateTime.Now
                };
                _ = _webhookManager.SendFaultReportWebhookAsync(faultData); // Fire and forget
            }

            return RedirectToAction(nameof(Details), new { id = propertyId });
        }

        // --- TADİLAT VE İHALE MODÜLÜ ---
        
        public async Task<IActionResult> Renovations()
        {
            var user = await _userManager.GetUserAsync(User);
            
            var requests = await _context.RenovationRequests
                .Include(r => r.Property)
                .Include(r => r.Offers)
                .Where(r => r.UserId == user.Id)
                .OrderByDescending(r => r.CreatedAt)
                .ToListAsync();
                
            return View(requests);
        }

        [HttpPost]
        public async Task<IActionResult> CreateRenovation(int? propertyId, string title, string description, RenovationBiddingType biddingType)
        {
            var user = await _userManager.GetUserAsync(User);
            
            var request = new RenovationRequest
            {
                UserId = user.Id,
                PropertyId = propertyId, // Opsiyonel (Kullanıcı ev seçmeden de usta çağırabilir)
                Title = title,
                Description = description,
                BiddingType = biddingType,
                Status = RenovationStatus.Open,
                PhotoUrl = "", // TODO: Fotoğraf yükleme eklenebilir
                CreatedAt = DateTime.Now
            };

            _context.RenovationRequests.Add(request);
            await _context.SaveChangesAsync();

            return RedirectToAction(nameof(Renovations));
        }

        [HttpPost]
        public async Task<IActionResult> AddExternalOffer(int requestId, string providerName, decimal price, string notes)
        {
            var user = await _userManager.GetUserAsync(User);
            var request = await _context.RenovationRequests.FirstOrDefaultAsync(r => r.Id == requestId && r.UserId == user.Id);
            if (request == null) return NotFound();

            var offer = new RenovationOffer
            {
                RenovationRequestId = requestId,
                ExternalProviderName = providerName,
                Price = price,
                Notes = notes,
                CreatedAt = DateTime.Now
            };

            _context.RenovationOffers.Add(offer);
            await _context.SaveChangesAsync();

            return RedirectToAction("RenovationDetails", new { id = requestId });
        }
        
        public async Task<IActionResult> RenovationDetails(int id)
        {
            var user = await _userManager.GetUserAsync(User);
            
            var request = await _context.RenovationRequests
                .Include(r => r.Property)
                .Include(r => r.Offers)
                    .ThenInclude(o => o.ServiceProvider)
                .FirstOrDefaultAsync(r => r.Id == id && r.UserId == user.Id);
                
            if (request == null) return NotFound();
            
            return View(request);
        }

        // --- EVİM360 ORTAK DAİRE KİMLİĞİ: AI DEĞERLEME, EMLAKÇI BUL VE TEK TIKLA İLAN ---

        [HttpGet]
        public async Task<IActionResult> GetPropertyValuationAndComparables(int propertyId)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return Unauthorized();

            var prop = await _context.Properties
                .Include(p => p.Building).ThenInclude(b => b.City)
                .Include(p => p.Building).ThenInclude(b => b.District)
                .Include(p => p.Building).ThenInclude(b => b.Neighborhood)
                .FirstOrDefaultAsync(p => p.Id == propertyId && !p.IsDeleted && (p.UserId == user.Id || p.OwnerUserId == user.Id));
            if (prop == null) return NotFound();

            var gemini = HttpContext.RequestServices.GetService<GMK360.Core.Interfaces.IGeminiAiService>();
            var features = new List<string>();
            if (!string.IsNullOrWhiteSpace(prop.FurnitureDetails)) features.Add(prop.FurnitureDetails);
            var val = await GMK360.Web.Helpers.PropertyPortfolioHelper.BuildUnitValuationAsync(
                _context,
                gemini,
                prop.Building,
                $"{prop.Title} ({prop.RoomCount ?? "3+1"}, {prop.GrossArea} m²)",
                prop.RoomCount,
                prop.GrossArea,
                prop.NetArea,
                prop.FloorNumber ?? 1,
                prop.Facade,
                features);

            return Json(new
            {
                success = true,
                location = val.LocationLabel,
                unitSummary = val.UnitSummary,
                rentComparableCount = val.RentComparableCount,
                saleComparableCount = val.SaleComparableCount,
                avgRentPerSqm = val.AvgRentPerSqm,
                avgSalePerSqm = val.AvgSalePerSqm,
                estimatedMonthlyRent = val.EstimatedMonthlyRent,
                estimatedSaleValue = val.EstimatedSaleValue,
                reportHtml = val.AiValuationHtml
            });
        }

        [HttpGet]
        public async Task<IActionResult> GetPropertyRegionConsultants(int propertyId)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return Unauthorized();

            var prop = await _context.Properties
                .Include(p => p.Building)
                .FirstOrDefaultAsync(p => p.Id == propertyId && !p.IsDeleted && (p.UserId == user.Id || p.OwnerUserId == user.Id));
            if (prop == null) return NotFound();

            var consultants = await GMK360.Web.Helpers.PropertyPortfolioHelper.FindRegionConsultantsAsync(
                _context, prop.Building?.CityId, prop.Building?.DistrictId);
            return Json(new { success = true, consultants });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SendPropertyAgentRequest(int propertyId, string consultantUserId, string mandateType = "Kiralık", decimal? targetPrice = null, string? note = null)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return Unauthorized();

            var prop = await _context.Properties
                .Include(p => p.Building).ThenInclude(b => b.District)
                .FirstOrDefaultAsync(p => p.Id == propertyId && !p.IsDeleted && (p.UserId == user.Id || p.OwnerUserId == user.Id));
            if (prop == null) return NotFound();
            if (string.IsNullOrWhiteSpace(consultantUserId))
            {
                TempData["ErrorMessage"] = "Lütfen bir emlak danışmanı seçiniz.";
                return RedirectToAction(nameof(Index), new { tab = "properties" });
            }

            var senderName = GMK360.Web.Helpers.PropertyPortfolioHelper.GetPersonalFullName(user);
            var priceText = (targetPrice ?? prop.Price) > 0 ? $"{(targetPrice ?? prop.Price):N0} ₺" : "Belirtilmedi";

            string msgContent = $"[Dijital Evim - Mülk Sahibi {mandateType} Yetki Talebi] {senderName} ({user.PhoneNumber ?? user.Email}) → "
                + $"{prop.Title} ({prop.Building?.District?.Name ?? ""}, {prop.RoomCount ?? "-"}, {prop.GrossArea} m²) için "
                + $"hedef fiyat {priceText}.{(string.IsNullOrWhiteSpace(note) ? "" : " Not: " + note.Trim())}";

            _context.Messages.Add(new Message
            {
                SenderId = user.Id,
                ReceiverId = consultantUserId,
                PropertyId = prop.Id,
                Content = msgContent,
                IsRead = false,
                CreatedAt = DateTime.UtcNow
            });

            _context.UserNotifications.Add(new UserNotification
            {
                ApplicationUserId = consultantUserId,
                Title = $"Yeni {mandateType} Daire Danışmanlık Talebi",
                Message = msgContent,
                LinkUrl = $"/Property/Detail/{prop.Id}",
                CreatedAt = DateTime.UtcNow
            });

            await _context.SaveChangesAsync();
            TempData["SuccessMessage"] = $"🤝 '{prop.Title}' için seçtiğiniz emlak danışmanına '{mandateType}' çalışma talebi gönderildi!";
            return RedirectToAction(nameof(Index), new { tab = "properties" });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> PublishOwnHomeListing(int propertyId, string listingType = "Kiralık", decimal price = 0, string? title = null, string? description = null)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return Unauthorized();

            var prop = await _context.Properties.FirstOrDefaultAsync(p => p.Id == propertyId && !p.IsDeleted && (p.UserId == user.Id || p.OwnerUserId == user.Id));
            if (prop == null) return NotFound();

            bool isSale = string.Equals(listingType, "Satılık", StringComparison.OrdinalIgnoreCase);
            var statusKeyword = isSale ? "Satılık" : "Kiralık";
            var statusDef = await _context.DefinitionValues.FirstOrDefaultAsync(v => v.SystemCode == (isSale ? "SALE" : "RENT"))
                         ?? await _context.DefinitionValues.FirstOrDefaultAsync(v => v.Name.Contains(statusKeyword));
            if (statusDef != null) prop.StatusId = statusDef.Id;

            if (!string.IsNullOrWhiteSpace(title)) prop.Title = title.Trim();
            if (!string.IsNullOrWhiteSpace(description)) prop.Description = description.Trim();
            if (price > 0) prop.Price = price;
            prop.State = ListingState.Active;
            prop.UpdatedAt = DateTime.UtcNow;

            await _context.SaveChangesAsync();
            TempData["SuccessMessage"] = $"🎉 '{prop.Title}' GMK360 Emlak Portalında '{statusKeyword}' ilan olarak yayına alındı!";
            return RedirectToAction(nameof(Index), new { tab = "properties" });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> QuickSetupHomeProfile(
            string buildingName,
            int? cityId,
            int? districtId,
            string doorNumber,
            string roomLayout,
            int grossArea,
            int netArea,
            string? facade,
            decimal? estimatedPrice)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return Unauthorized();

            var (validCityId, validDistrictId, validNeighborhoodId) =
                await GMK360.Web.Helpers.PropertyPortfolioHelper.EnsureValidLocationAsync(_context, cityId, districtId, null);

            var cleanBuildingName = string.IsNullOrWhiteSpace(buildingName) ? "Apartmanım" : buildingName.Trim();
            var existingDup = await GMK360.Web.Helpers.PropertyPortfolioHelper.FindDuplicateBuildingAsync(
                _context, null, validNeighborhoodId, cleanBuildingName, "1", null);

            Building building;
            if (existingDup != null)
            {
                building = existingDup;
            }
            else
            {
                building = new Building
                {
                    Name = cleanBuildingName,
                    BlockName = "",
                    StreetName = "Adres Bilgisi",
                    BuildingNumber = "1",
                    TotalUnits = 1,
                    CityId = validCityId,
                    DistrictId = validDistrictId,
                    NeighborhoodId = validNeighborhoodId,
                    ManagerUserId = user.Id,
                    CreatedByUserId = user.Id,
                    CreatedAt = DateTime.UtcNow,
                    IsApproved = true
                };
                _context.Buildings.Add(building);
                await _context.SaveChangesAsync();
            }

            var statusDef = await _context.DefinitionValues.FirstOrDefaultAsync(v => v.SystemCode == "RENT")
                         ?? await _context.DefinitionValues.OrderBy(v => v.Id).FirstOrDefaultAsync();
            var typeDef = await _context.DefinitionValues.FirstOrDefaultAsync(v => v.SystemCode == "RESIDENTIAL")
                       ?? await _context.DefinitionValues.OrderBy(v => v.Id).FirstOrDefaultAsync();

            var prop = new Property
            {
                Title = $"{building.Name} - {doorNumber?.Trim() ?? "Dairem"}",
                Description = "Dijital Evim Daire Kimliği",
                Price = estimatedPrice ?? 0m,
                Currency = "TRY",
                GrossArea = grossArea > 0 ? grossArea : 110,
                NetArea = netArea > 0 ? netArea : 95,
                RoomCount = string.IsNullOrWhiteSpace(roomLayout) ? "3+1" : roomLayout.Trim(),
                DoorNumber = doorNumber?.Trim() ?? "Daire 1",
                Facade = facade?.Trim(),
                State = ListingState.PrivateTracking,
                ManagementRole = ManagementRole.Owner,
                IsResident = true,
                BuildingId = building.Id,
                UserId = user.Id,
                OwnerUserId = user.Id,
                StatusId = statusDef?.Id ?? 1,
                TypeId = typeDef?.Id ?? 1,
                CreatedAt = DateTime.UtcNow
            };
            _context.Properties.Add(prop);
            await _context.SaveChangesAsync();

            TempData["SuccessMessage"] = $"🏠 '{prop.Title}' daire profiliniz oluşturuldu!";
            return RedirectToAction(nameof(Index), new { tab = "properties" });
        }
    }
}






