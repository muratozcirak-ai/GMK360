using GMK360.Core.Entities;
using GMK360.Core.Entities.Enums;
using GMK360.Core.Entities.Identity;
using GMK360.Data.Contexts;
using GMK360.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace GMK360.Web.Controllers
{
    [Authorize]
    [Route("Landlord")]
    public class LandlordDashboardController : Controller
    {
        private readonly ApplicationDbContext _context;
        private readonly UserManager<ApplicationUser> _userManager;

        public LandlordDashboardController(ApplicationDbContext context, UserManager<ApplicationUser> userManager)
        {
            _context = context;
            _userManager = userManager;
        }

        private async Task<bool> CanOwnerAccessUnitAsync(BuildingUnit? unit, ApplicationUser user)
        {
            if (unit == null) return false;
            if (User.IsInRole("Admin") || User.IsInRole("SuperAdmin")) return true;
            if (unit.OwnerUserId == user.Id) return true;
            if (!string.IsNullOrWhiteSpace(user.Email) && string.Equals(unit.OwnerEmail, user.Email, StringComparison.OrdinalIgnoreCase)) return true;
            if (!string.IsNullOrWhiteSpace(user.PhoneNumber) && string.Equals(unit.OwnerPhone, user.PhoneNumber, StringComparison.OrdinalIgnoreCase)) return true;
            return await _context.Buildings.AnyAsync(b => b.Id == unit.BuildingId && (b.ManagerUserId == user.Id || b.CreatedByUserId == user.Id));
        }

        [HttpGet("Dashboard")]
        public async Task<IActionResult> Index(int? focusUnitId = null, int? fromPortal = null)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return Unauthorized();

            if (fromPortal == 1)
            {
                var currentMods = GMK360.Web.Helpers.RoleLandingHelper.ParseModules(user.ActiveModules);
                if (!currentMods.Contains("owner"))
                {
                    user.ActiveModules = string.IsNullOrWhiteSpace(user.ActiveModules)
                        ? "owner"
                        : $"{user.ActiveModules.Trim().TrimEnd(',')},owner";
                    await _userManager.UpdateAsync(user);
                }
            }

            var viewModel = new LandlordDashboardViewModel();

            // 1. Kullanıcının Emlak Mülkleri (Properties)
            var myProperties = await _context.Properties
                .Include(p => p.Building).ThenInclude(b => b.District)
                .Include(p => p.Images)
                .Where(p => !p.IsDeleted && (p.UserId == user.Id || p.OwnerUserId == user.Id))
                .ToListAsync();

            viewModel.Properties = myProperties;

            // 2. Kullanıcının Sahip Olduğu Bağımsız Bölümler (BuildingUnits)
            var myUnits = await _context.BuildingUnits
                .Include(u => u.Building).ThenInclude(b => b.District)
                .Include(u => u.Building).ThenInclude(b => b.Neighborhood)
                .Include(u => u.Debts).ThenInclude(d => d.BuildingExpense)
                .Include(u => u.Spaces).ThenInclude(s => s.Fixtures)
                .Where(u => u.OwnerUserId == user.Id
                            || (!string.IsNullOrEmpty(user.Email) && u.OwnerEmail == user.Email)
                            || (!string.IsNullOrEmpty(user.PhoneNumber) && u.OwnerPhone == user.PhoneNumber))
                .Where(u => !(u.Category ?? "").StartsWith("OrtakAlan"))
                .ToListAsync();

            viewModel.Units = myUnits;

            // Bağlı Property kayıtları, aktif kiracı sözleşmeleri ve bu ayki gerçek kira tahsilatları
            var allRelevantPropIds = myProperties.Select(p => p.Id)
                .Concat(myUnits.Where(u => u.PropertyId.HasValue).Select(u => u.PropertyId!.Value))
                .Distinct()
                .ToList();

            var linkedPropsMap = allRelevantPropIds.Any()
                ? await _context.Properties
                    .Include(p => p.Images)
                    .Where(p => !p.IsDeleted && allRelevantPropIds.Contains(p.Id))
                    .ToDictionaryAsync(p => p.Id)
                : new Dictionary<int, Property>();

            var activeContractsMap = allRelevantPropIds.Any()
                ? (await _context.TenancyContracts
                    .Where(c => !c.IsDeleted && allRelevantPropIds.Contains(c.PropertyId) && c.IsActive)
                    .OrderByDescending(c => c.Id)
                    .ToListAsync())
                    .GroupBy(c => c.PropertyId)
                    .ToDictionary(g => g.Key, g => g.First())
                : new Dictionary<int, TenancyContract>();

            var now = DateTime.Now;
            var today = now.Date;
            var startOfMonth = new DateTime(now.Year, now.Month, 1);
            var endOfMonth = startOfMonth.AddMonths(1).AddDays(-1);
            var rentPeriodTag = GMK360.Web.Helpers.PropertyPortfolioHelper.BuildRentPeriodTag(now.Year, now.Month);

            var rentReceiptsMap = allRelevantPropIds.Any()
                ? (await _context.PropertyFinancialRecords
                    .Where(r => !r.IsDeleted
                        && allRelevantPropIds.Contains(r.PropertyId)
                        && r.ExpenseCategory == "KiraTahsilat"
                        && r.IsCompleted
                        && (r.Description.Contains(rentPeriodTag) || (r.DueDate >= startOfMonth && r.DueDate <= endOfMonth)))
                    .OrderByDescending(r => r.Id)
                    .ToListAsync())
                    .GroupBy(r => r.PropertyId)
                    .ToDictionary(g => g.Key, g => g.First())
                : new Dictionary<int, PropertyFinancialRecord>();

            var unitIds = myUnits.Select(u => u.Id).ToList();
            var unitPhotoDocs = unitIds.Any()
                ? await _context.DocumentArchives
                    .Where(d => !d.IsDeleted && d.SourceModule == "LandlordUnitPhoto" && d.SourceRecordId.HasValue && unitIds.Contains(d.SourceRecordId.Value))
                    .OrderByDescending(d => d.Id)
                    .ToListAsync()
                : new List<DocumentArchive>();

            var managedBoardBuildingIds = await _context.BuildingManagers
                .Where(m => m.UserId == user.Id && m.IsActive)
                .Select(m => m.BuildingId)
                .ToListAsync();
            bool isGlobalAdmin = User.IsInRole("Admin") || User.IsInRole("SuperAdmin");

            var distinctBuildingIds = new HashSet<int>();

            // A) BuildingUnits'ten gelen kartlar
            foreach (var unit in myUnits)
            {
                distinctBuildingIds.Add(unit.BuildingId);
                var unitDebts = unit.Debts?.ToList() ?? new List<UnitDebt>();
                var unpaidDebts = unitDebts.Where(d => !d.IsPaid && !d.IsArchived).ToList();
                var paidCapEx = unitDebts.Where(d => d.IsPaid && !d.IsArchived && d.BuildingExpense?.ExpenseType == BuildingExpenseType.CapitalExpenditure).Sum(d => d.Amount);

                Property? linkedProp = unit.PropertyId.HasValue && linkedPropsMap.TryGetValue(unit.PropertyId.Value, out var lp) ? lp : null;
                TenancyContract? activeContract = linkedProp != null && activeContractsMap.TryGetValue(linkedProp.Id, out var tc) ? tc : null;
                PropertyFinancialRecord? paidReceipt = linkedProp != null && rentReceiptsMap.TryGetValue(linkedProp.Id, out var rr) ? rr : null;

                var tenantName = !string.IsNullOrWhiteSpace(activeContract?.TenantName) ? activeContract!.TenantName : unit.TenantName;
                bool hasTenant = (!unit.IsEmpty && !string.IsNullOrWhiteSpace(tenantName)) || activeContract != null;
                decimal rent = (activeContract != null && activeContract.MonthlyRentAmount > 0)
                    ? activeContract.MonthlyRentAmount
                    : (unit.ListPrice ?? linkedProp?.RentAmount ?? 0m);
                int dueDay = Math.Clamp(activeContract?.PaymentDay ?? 5, 1, 31);
                var dueDateThisMonth = GMK360.Web.Helpers.PropertyPortfolioHelper.ComputeDueDateForMonth(now.Year, now.Month, dueDay);

                bool isRentPaid = paidReceipt != null;
                int overdueDays = (hasTenant && !isRentPaid && today > dueDateThisMonth.Date)
                    ? (today - dueDateThisMonth.Date).Days
                    : 0;

                var allUnitFixtures = unit.Spaces?
                    .SelectMany(s => s.Fixtures ?? new List<SpaceFixture>())
                    .Where(f => !f.IsDeleted)
                    .OrderByDescending(f => f.Id)
                    .ToList() ?? new List<SpaceFixture>();

                var conditionFixtures = allUnitFixtures.Where(f => f.Category == "TeslimDurumu").ToList();
                var meterFixtures = allUnitFixtures.Where(f => f.Category == "Sayac").ToList();
                var fixtures = allUnitFixtures.Where(f => f.Category != "TeslimDurumu").ToList();

                var unitDocPhotos = unitPhotoDocs
                    .Where(d => d.SourceRecordId == unit.Id && !string.IsNullOrWhiteSpace(d.DocumentUrl))
                    .Select(d => new UnitPhotoItem
                    {
                        Id = d.Id,
                        Url = d.DocumentUrl,
                        RoomTag = string.IsNullOrWhiteSpace(d.Category) || d.Category == "DaireFoto" ? "Genel" : d.Category
                    })
                    .ToList();

                var photoList = unitDocPhotos.Select(x => x.Url).ToList();
                if (linkedProp?.Images != null)
                {
                    foreach (var img in linkedProp.Images.Where(i => !i.IsDeleted && !string.IsNullOrWhiteSpace(i.ImageUrl)))
                    {
                        if (!photoList.Contains(img.ImageUrl))
                        {
                            photoList.Add(img.ImageUrl);
                            unitDocPhotos.Add(new UnitPhotoItem { Id = 0, Url = img.ImageUrl, RoomTag = img.RoomTag ?? "İlan Görseli" });
                        }
                    }
                }

                int rootBid = unit.Building?.ParentBuildingId ?? unit.BuildingId;
                bool canManage = isGlobalAdmin
                    || unit.Building?.ManagerUserId == user.Id
                    || unit.Building?.CreatedByUserId == user.Id
                    || managedBoardBuildingIds.Contains(rootBid);

                var meterElecFx = meterFixtures.FirstOrDefault(f => f.ItemName.Contains("Elektrik", StringComparison.OrdinalIgnoreCase) || f.ItemName.Contains("Elk", StringComparison.OrdinalIgnoreCase));
                var meterWaterFx = meterFixtures.FirstOrDefault(f => f.ItemName.Contains("Su", StringComparison.OrdinalIgnoreCase));
                var meterGasFx = meterFixtures.FirstOrDefault(f => f.ItemName.Contains("Gaz", StringComparison.OrdinalIgnoreCase) || f.ItemName.Contains("Doğalgaz", StringComparison.OrdinalIgnoreCase));
                var paintFx = conditionFixtures.FirstOrDefault(f => f.ItemName.Contains("Boya", StringComparison.OrdinalIgnoreCase));

                var card = new LandlordUnitCardViewModel
                {
                    UnitId = unit.Id,
                    PropertyId = linkedProp?.Id ?? unit.PropertyId,
                    BuildingId = unit.BuildingId,
                    Title = $"{unit.Building?.Name ?? "Bina"} - {unit.DoorNumber}",
                    BuildingName = unit.Building?.Name ?? "Bina / Site",
                    BuildingAddress = unit.Building?.Address ?? "-",
                    BlockAndDoor = $"{(!string.IsNullOrWhiteSpace(unit.Building?.BlockName) ? unit.Building.BlockName + " • " : "")}{unit.DoorNumber}",
                    Category = unit.Category ?? "Daire",
                    Layout = !string.IsNullOrWhiteSpace(unit.RoomLayout) ? unit.RoomLayout : "Belirtilmedi",
                    SquareMeters = unit.GrossSquareMeters ?? 0,
                    NetSquareMeters = unit.NetSquareMeters ?? 0,
                    FacadeDirection = unit.FacadeDirection,
                    FloorName = unit.FloorName,
                    DistrictName = unit.Building?.District?.Name,
                    NeighborhoodName = unit.Building?.Neighborhood?.Name,
                    CanManageBuilding = canManage,
                    PhotoUrls = photoList,
                    PhotoItems = unitDocPhotos,
                    IsRented = hasTenant,
                    ActiveContractId = activeContract?.Id,
                    TenantName = tenantName,
                    TenantPhone = unit.TenantPhone ?? linkedProp?.TenantPhone,
                    TenantEmail = unit.TenantEmail ?? linkedProp?.TenantEmail,
                    PayeeIban = activeContract?.PayeeIban,
                    MonthlyRent = rent,
                    CollectedRentThisMonth = paidReceipt?.PaidAmount ?? 0m,
                    LastRentPaidDate = paidReceipt?.DueDate,
                    RentDueDay = dueDay,
                    IsRentPaidThisMonth = isRentPaid,
                    OverdueDays = overdueDays,
                    ContractStartDate = activeContract?.StartDate ?? linkedProp?.ContractStartDate,
                    ContractEndDate = activeContract?.EndDate ?? linkedProp?.ContractEndDate,
                    IsNotaryApproved = activeContract?.IsNotaryApproved ?? false,
                    BuildingDebtAmount = unpaidDebts.Sum(d => d.Amount),
                    BuildingDebtDescription = unpaidDebts.Any()
                        ? string.Join(", ", unpaidDebts.Select(d => d.BuildingExpense?.Description ?? "Aidat"))
                        : (paidCapEx > 0 ? $"Ödenen Demirbaş/Yatırım Payı: {paidCapEx:N0} ₺ (GMSİ indirimi)" : "Yönetime bekleyen borç bulunmuyor."),
                    PaidCapExAmount = paidCapEx,
                    PrivateFixtures = fixtures,
                    ConditionFixtures = conditionFixtures,
                    MeterFixtures = meterFixtures,
                    MeterElectric = meterElecFx != null ? $"{meterElecFx.StandardBrand ?? "-"} ({meterElecFx.StandardModel ?? "Endeks Yok"})" : "Girilmedi",
                    MeterWater = meterWaterFx != null ? $"{meterWaterFx.StandardBrand ?? "-"} ({meterWaterFx.StandardModel ?? "Endeks Yok"})" : "Girilmedi",
                    MeterGas = meterGasFx != null ? $"{meterGasFx.StandardBrand ?? "-"} ({meterGasFx.StandardModel ?? "Endeks Yok"})" : "Girilmedi",
                    PaintConditionSummary = paintFx?.StandardModel,
                    HasActiveListing = linkedProp != null && linkedProp.State == ListingState.Active,
                    LinkedPropertyId = linkedProp?.Id ?? unit.PropertyId,
                    LinkedListingState = linkedProp?.State,
                    LinkedListingTitle = linkedProp?.Title
                };

                viewModel.UnitCards.Add(card);
            }

            // B) Sadece bağımsız Property olan (Unit'e bağlı olmayan ve Evim360 kişisel konut kaydı olmayan) mülkler
            viewModel.Properties = myProperties
                .Where(p => !GMK360.Web.Helpers.PropertyPortfolioHelper.IsPersonalHouseholdOnlyProperty(p, activeContractsMap.ContainsKey(p.Id)))
                .ToList();

            foreach (var prop in myProperties)
            {
                if (viewModel.UnitCards.Any(c => c.LinkedPropertyId == prop.Id || c.PropertyId == prop.Id)) continue;
                if (GMK360.Web.Helpers.PropertyPortfolioHelper.IsPersonalHouseholdOnlyProperty(prop, activeContractsMap.ContainsKey(prop.Id))) continue;
                if (prop.BuildingId > 0) distinctBuildingIds.Add(prop.BuildingId);

                activeContractsMap.TryGetValue(prop.Id, out var activeContract);
                rentReceiptsMap.TryGetValue(prop.Id, out var paidReceipt);

                var tenantName = !string.IsNullOrWhiteSpace(activeContract?.TenantName) ? activeContract!.TenantName : prop.TenantName;
                bool hasTenant = !string.IsNullOrWhiteSpace(tenantName) || activeContract != null;
                decimal rent = (activeContract != null && activeContract.MonthlyRentAmount > 0)
                    ? activeContract.MonthlyRentAmount
                    : (prop.RentAmount ?? prop.Price);
                int dueDay = Math.Clamp(activeContract?.PaymentDay ?? 5, 1, 31);
                var dueDateThisMonth = GMK360.Web.Helpers.PropertyPortfolioHelper.ComputeDueDateForMonth(now.Year, now.Month, dueDay);
                bool isRentPaid = paidReceipt != null;
                int overdueDays = (hasTenant && !isRentPaid && today > dueDateThisMonth.Date)
                    ? (today - dueDateThisMonth.Date).Days
                    : 0;

                viewModel.UnitCards.Add(new LandlordUnitCardViewModel
                {
                    PropertyId = prop.Id,
                    BuildingId = prop.BuildingId,
                    Title = prop.Title,
                    BuildingName = prop.Building?.Name ?? "Bağımsız Mülk",
                    BuildingAddress = prop.Building?.Address ?? prop.Description ?? "-",
                    BlockAndDoor = !string.IsNullOrWhiteSpace(prop.DoorNumber) ? prop.DoorNumber : (prop.BuildingNumber ?? "No: 1"),
                    Category = "Daire",
                    Layout = prop.RoomCount ?? "3+1",
                    SquareMeters = prop.GrossArea > 0 ? prop.GrossArea : 110,
                    NetSquareMeters = prop.NetArea > 0 ? prop.NetArea : 90,
                    DistrictName = prop.Building?.District?.Name,
                    PhotoUrls = prop.Images?.Where(i => !i.IsDeleted && !string.IsNullOrWhiteSpace(i.ImageUrl)).Select(i => i.ImageUrl).ToList() ?? new List<string>(),
                    IsRented = hasTenant,
                    ActiveContractId = activeContract?.Id,
                    TenantName = tenantName,
                    TenantPhone = prop.TenantPhone,
                    TenantEmail = prop.TenantEmail,
                    PayeeIban = activeContract?.PayeeIban,
                    MonthlyRent = rent,
                    CollectedRentThisMonth = paidReceipt?.PaidAmount ?? 0m,
                    LastRentPaidDate = paidReceipt?.DueDate,
                    RentDueDay = dueDay,
                    IsRentPaidThisMonth = isRentPaid,
                    OverdueDays = overdueDays,
                    ContractStartDate = activeContract?.StartDate ?? prop.ContractStartDate,
                    ContractEndDate = activeContract?.EndDate ?? prop.ContractEndDate,
                    IsNotaryApproved = activeContract?.IsNotaryApproved ?? false,
                    BuildingDebtDescription = "Bağımsız mülk kaydı (bina carisi bağlanmadı).",
                    HasActiveListing = prop.State == ListingState.Active,
                    LinkedPropertyId = prop.Id,
                    LinkedListingState = prop.State,
                    LinkedListingTitle = prop.Title
                });
            }

            // Kullanıcının mevcut binaları (Yeni daire eklerken mevcut binayı seçebilsin veya yeni bina açsın)
            var ownBuildingIds = distinctBuildingIds.Concat(
                await _context.Buildings
                    .Where(b => b.ManagerUserId == user.Id || b.CreatedByUserId == user.Id)
                    .Select(b => b.Id)
                    .ToListAsync())
                .Distinct()
                .ToList();

            viewModel.AvailableBuildings = ownBuildingIds.Any()
                ? await _context.Buildings
                    .Include(b => b.District)
                    .Where(b => ownBuildingIds.Contains(b.Id))
                    .OrderBy(b => b.Name)
                    .Select(b => new BuildingSelectOption
                    {
                        BuildingId = b.Id,
                        DisplayName = $"{b.Name}{(string.IsNullOrWhiteSpace(b.BlockName) ? "" : " (" + b.BlockName + ")")} — {(b.District != null ? b.District.Name : b.StreetName)}"
                    })
                    .ToListAsync()
                : new List<BuildingSelectOption>();

            // İstatistikleri Hesapla
            viewModel.DistinctBuildingsCount = distinctBuildingIds.Count;
            viewModel.RentedUnitsCount = viewModel.UnitCards.Count(c => c.IsRented);
            viewModel.VacantUnitsCount = viewModel.UnitCards.Count(c => !c.IsRented);
            viewModel.TotalExpectedRent = viewModel.UnitCards.Where(c => c.IsRented).Sum(c => c.MonthlyRent);
            viewModel.TotalCollectedRent = viewModel.UnitCards.Where(c => c.IsRented && c.IsRentPaidThisMonth).Sum(c => c.CollectedRentThisMonth > 0 ? c.CollectedRentThisMonth : c.MonthlyRent);
            viewModel.TotalPendingRent = viewModel.UnitCards.Where(c => c.IsRented && !c.IsRentPaidThisMonth).Sum(c => c.MonthlyRent);
            viewModel.TotalBuildingDebts = viewModel.UnitCards.Sum(c => c.BuildingDebtAmount);
            viewModel.TotalCapExPaidForTaxDeduction = viewModel.UnitCards.Sum(c => c.PaidCapExAmount);

            ViewBag.Cities = await _context.Cities.OrderBy(c => c.Name).ToListAsync();
            ViewBag.FocusUnitId = focusUnitId;
            ViewBag.IncomingOwnerClaims = await GMK360.Web.Helpers.PropertyPortfolioHelper.GetPendingUnitOwnershipClaimsForOwnerAsync(_context, user.Id);
            ViewBag.OutgoingOwnerClaims = await GMK360.Web.Helpers.PropertyPortfolioHelper.GetOutgoingUnitOwnershipClaimsAsync(_context, user.Id);

            var quotaSvc = HttpContext.RequestServices.GetService<GMK360.Web.Services.SaasSubscriptionService>();
            if (quotaSvc != null)
            {
                ViewBag.QuotaSummary = await quotaSvc.GetLandlordFreeQuotaSummaryAsync(user);
            }

            return View(viewModel);
        }

        [HttpGet("FindBuildingsByLocation")]
        public async Task<IActionResult> FindBuildingsByLocation(int? cityId, int? districtId, int? neighborhoodId, string? query = null)
        {
            var q = _context.Buildings.AsNoTracking()
                .Include(b => b.District)
                .Include(b => b.Neighborhood)
                .AsQueryable();

            if (neighborhoodId.HasValue && neighborhoodId.Value > 0)
            {
                q = q.Where(b => b.NeighborhoodId == neighborhoodId.Value);
            }
            else if (districtId.HasValue && districtId.Value > 0)
            {
                q = q.Where(b => b.DistrictId == districtId.Value);
            }
            else if (cityId.HasValue && cityId.Value > 0)
            {
                q = q.Where(b => b.CityId == cityId.Value);
            }
            else if (string.IsNullOrWhiteSpace(query) || query.Trim().Length < 2)
            {
                return Json(Array.Empty<object>());
            }

            if (!string.IsNullOrWhiteSpace(query))
            {
                var term = query.Trim();
                q = q.Where(b => b.Name.Contains(term) || (b.StreetName != null && b.StreetName.Contains(term)));
            }

            var list = await q
                .OrderBy(b => b.Name)
                .Take(25)
                .Select(b => new
                {
                    id = b.Id,
                    label = GMK360.Web.Helpers.PropertyPortfolioHelper.FormatBuildingChoiceLabel(b)
                        + (b.Neighborhood != null ? $" — {b.Neighborhood.Name}" : ""),
                    hasComplex = b.HousingComplexId.HasValue
                })
                .ToListAsync();

            return Json(list);
        }

        [HttpGet("GetClaimableUnits")]
        public async Task<IActionResult> GetClaimableUnits(int buildingId)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null || buildingId <= 0) return Json(Array.Empty<object>());

            var units = await _context.BuildingUnits.AsNoTracking()
                .Include(u => u.Building)
                .Where(u => u.BuildingId == buildingId && !(u.Category ?? "").StartsWith("OrtakAlan"))
                .OrderBy(u => u.FloorLevel)
                .ThenBy(u => u.DoorNumber)
                .Select(u => new
                {
                    id = u.Id,
                    doorNumber = u.DoorNumber,
                    floorName = u.FloorName ?? "",
                    category = u.Category ?? "Daire",
                    blockName = u.Building != null ? (u.Building.BlockName ?? "") : "",
                    hasExistingOwner = !string.IsNullOrEmpty(u.OwnerUserId) && u.OwnerUserId != user.Id,
                    isMine = u.OwnerUserId == user.Id
                        || (!string.IsNullOrEmpty(user.Email) && u.OwnerEmail == user.Email)
                        || (!string.IsNullOrEmpty(user.PhoneNumber) && u.OwnerPhone == user.PhoneNumber)
                })
                .ToListAsync();

            return Json(units);
        }

        [HttpPost("DecideUnitOwnershipClaim")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DecideUnitOwnershipClaim(int requestId, bool approve)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return Unauthorized();

            bool isAdmin = User.IsInRole("Admin") || User.IsInRole("SuperAdmin");
            var (success, message) = await GMK360.Web.Helpers.PropertyPortfolioHelper.DecideUnitOwnershipClaimAsync(
                _context, requestId, user.Id, isAdmin, approve);
            TempData[success ? "SuccessMessage" : "ErrorMessage"] = message;
            return RedirectToAction(nameof(Index));
        }

        // Gerçek Çoklu Bina & Daire / Dükkan Ekleme
        [HttpPost("AddUnitOrBuilding")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AddUnitOrBuilding(
            int existingBuildingId,
            int matchedBuildingId,
            int claimUnitId,
            string? buildingName,
            string? blockName,
            int? cityId,
            int? districtId,
            int? neighborhoodId,
            string? streetName,
            string? buildingNumber,
            string doorNumber,
            string? floorName,
            string category,
            string? roomLayout,
            double? grossSquareMeters,
            double? netSquareMeters,
            string? facadeDirection,
            decimal? listPrice)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return Unauthorized();

            if (!await CheckPropertyWriteAccessAsync(user))
            {
                TempData["ErrorMessage"] = "Yeni bina/daire eklemek için önce '15 Gün Ücretsiz Demo Başlat' butonundan deneme sürenizi başlatın veya paketinizi aktifleştirin.";
                return RedirectToAction(nameof(Index));
            }

            if (string.IsNullOrWhiteSpace(doorNumber))
            {
                TempData["ErrorMessage"] = "Lütfen daire / kapı numarasını giriniz.";
                return RedirectToAction(nameof(Index));
            }

            Building? targetBuilding = null;
            int resolvedBid = existingBuildingId > 0 ? existingBuildingId : matchedBuildingId;
            if (resolvedBid > 0)
            {
                targetBuilding = await _context.Buildings.FirstOrDefaultAsync(b => b.Id == resolvedBid);
                if (targetBuilding == null)
                {
                    TempData["ErrorMessage"] = "Seçilen bina bulunamadı.";
                    return RedirectToAction(nameof(Index));
                }
            }
            else
            {
                if (string.IsNullOrWhiteSpace(buildingName))
                {
                    TempData["ErrorMessage"] = "Yeni bina eklemek için bina/apartman adını yazınız.";
                    return RedirectToAction(nameof(Index));
                }

                var (validCityId, validDistrictId, validNeighborhoodId) =
                    await GMK360.Web.Helpers.PropertyPortfolioHelper.EnsureValidLocationAsync(_context, cityId, districtId, neighborhoodId);

                var cleanBldNo = string.IsNullOrWhiteSpace(buildingNumber) ? "1" : buildingNumber.Trim();
                var existingDup = await GMK360.Web.Helpers.PropertyPortfolioHelper.FindDuplicateBuildingAsync(
                    _context, null, validNeighborhoodId, buildingName, cleanBldNo, blockName);

                if (existingDup != null)
                {
                    targetBuilding = existingDup;
                }
                else
                {
                    targetBuilding = new Building
                    {
                        Name = buildingName.Trim(),
                        BlockName = string.IsNullOrWhiteSpace(blockName) ? "" : blockName.Trim(),
                        HasBlock = !string.IsNullOrWhiteSpace(blockName),
                        CityId = validCityId,
                        DistrictId = validDistrictId,
                        NeighborhoodId = validNeighborhoodId,
                        StreetName = string.IsNullOrWhiteSpace(streetName) ? "Merkez Sokak" : streetName.Trim(),
                        BuildingNumber = cleanBldNo,
                        TotalUnits = 1,
                        TotalFloors = 4,
                        ManagerUserId = user.Id,
                        CreatedByUserId = user.Id,
                        CreatedAt = DateTime.UtcNow,
                        IsApproved = true
                    };
                    _context.Buildings.Add(targetBuilding);
                    await _context.SaveChangesAsync();
                }
            }

            bool canManageTarget = await GMK360.Web.Helpers.PropertyPortfolioHelper.CanUserManageBuildingDirectlyAsync(
                _context, targetBuilding, user.Id, User);
            string cleanDoor = doorNumber.Trim();
            string normDoor = GMK360.Web.Helpers.PropertyPortfolioHelper.NormalizeDoorNoToken(cleanDoor);

            var buildingUnits = await _context.BuildingUnits
                .Where(u => u.BuildingId == targetBuilding.Id && !(u.Category ?? "").StartsWith("OrtakAlan"))
                .ToListAsync();

            var matchedUnit = (claimUnitId > 0 ? buildingUnits.FirstOrDefault(u => u.Id == claimUnitId) : null)
                ?? buildingUnits.FirstOrDefault(u =>
                    !string.IsNullOrEmpty(normDoor)
                    && GMK360.Web.Helpers.PropertyPortfolioHelper.NormalizeDoorNoToken(u.DoorNumber) == normDoor);

            if (!canManageTarget)
            {
                if (matchedUnit != null)
                {
                    bool alreadyOwnedByUser = matchedUnit.OwnerUserId == user.Id
                        || (!string.IsNullOrEmpty(user.Email) && string.Equals(matchedUnit.OwnerEmail, user.Email, StringComparison.OrdinalIgnoreCase))
                        || (!string.IsNullOrEmpty(user.PhoneNumber) && string.Equals(matchedUnit.OwnerPhone, user.PhoneNumber, StringComparison.OrdinalIgnoreCase));

                    if (alreadyOwnedByUser)
                    {
                        if (string.IsNullOrWhiteSpace(matchedUnit.OwnerUserId))
                        {
                            matchedUnit.OwnerUserId = user.Id;
                            await _context.SaveChangesAsync();
                        }
                        await GMK360.Web.Helpers.PropertyPortfolioHelper.EnsureLinkedPrivatePropertyForUnitAsync(_context, matchedUnit, user.Id);
                        TempData["SuccessMessage"] = $"'{targetBuilding.Name} - {matchedUnit.DoorNumber}' zaten adınıza tanımlı olduğu için doğrudan portföyünüze bağlandı.";
                        return RedirectToAction(nameof(Index));
                    }

                    if (!string.IsNullOrWhiteSpace(matchedUnit.OwnerUserId))
                    {
                        var claimResult = await GMK360.Web.Helpers.PropertyPortfolioHelper.CreateOrFindUnitOwnershipClaimAsync(
                            _context, matchedUnit, targetBuilding, user);
                        TempData["SuccessMessage"] = claimResult.message;
                        return RedirectToAction(nameof(Index));
                    }
                }

                // Başka site/yönetim binasının mevcut daire listesini şişirmeden yalnızca kullanıcının özel mülk kaydını aç
                var statusDef = await _context.DefinitionValues.FirstOrDefaultAsync(v => v.SystemCode == "RENT")
                    ?? await _context.DefinitionValues.OrderBy(v => v.Id).FirstOrDefaultAsync();
                var typeDef = await _context.DefinitionValues.FirstOrDefaultAsync(v => v.SystemCode == "RESIDENTIAL")
                    ?? await _context.DefinitionValues.OrderBy(v => v.Id).FirstOrDefaultAsync();

                var privateProp = new Property
                {
                    Title = $"{targetBuilding.Name} - {(matchedUnit?.DoorNumber ?? cleanDoor)}",
                    Description = "Mevcut bina adresiyle eşleşen bağımsız mülk ve kiracı takibi kaydı",
                    Price = listPrice ?? matchedUnit?.ListPrice ?? 0m,
                    RentAmount = listPrice ?? matchedUnit?.ListPrice,
                    Currency = "TRY",
                    GrossArea = (int)Math.Round(grossSquareMeters ?? matchedUnit?.GrossSquareMeters ?? 0),
                    NetArea = (int)Math.Round(netSquareMeters ?? matchedUnit?.NetSquareMeters ?? 0),
                    RoomCount = string.IsNullOrWhiteSpace(roomLayout) ? (matchedUnit?.RoomLayout ?? "3+1") : roomLayout.Trim(),
                    DoorNumber = matchedUnit?.DoorNumber ?? cleanDoor,
                    FloorNumber = int.TryParse(new string((floorName ?? matchedUnit?.FloorName ?? "").Where(c => char.IsDigit(c) || c == '-').ToArray()), out var flPriv) ? flPriv : (matchedUnit?.FloorLevel ?? 1),
                    Facade = string.IsNullOrWhiteSpace(facadeDirection) ? (matchedUnit?.FacadeDirection ?? "") : facadeDirection.Trim(),
                    State = ListingState.PrivateTracking,
                    ManagementRole = ManagementRole.Owner,
                    BuildingId = targetBuilding.Id,
                    UserId = user.Id,
                    OwnerUserId = user.Id,
                    StatusId = statusDef?.Id ?? 1,
                    TypeId = typeDef?.Id ?? 1,
                    CreatedAt = DateTime.UtcNow
                };
                _context.Properties.Add(privateProp);
                await _context.SaveChangesAsync();

                TempData["SuccessMessage"] = $"'{targetBuilding.Name} - {privateProp.DoorNumber}' mevcut bina adresiyle kişisel Mülk & Kiracı Takibinize eklendi (site yönetiminin daire listesi etkilenmedi).";
                return RedirectToAction(nameof(Index));
            }

            if (matchedUnit != null)
            {
                if (string.IsNullOrWhiteSpace(matchedUnit.OwnerUserId))
                {
                    matchedUnit.OwnerUserId = user.Id;
                    matchedUnit.OwnerName = GMK360.Web.Helpers.PropertyPortfolioHelper.GetPersonalFullName(user);
                    matchedUnit.OwnerEmail = user.Email;
                    matchedUnit.OwnerPhone = user.PhoneNumber;
                    await _context.SaveChangesAsync();
                }
                await GMK360.Web.Helpers.PropertyPortfolioHelper.EnsureLinkedPrivatePropertyForUnitAsync(_context, matchedUnit, user.Id);
                TempData["SuccessMessage"] = $"'{targetBuilding.Name} - {matchedUnit.DoorNumber}' mevcut daire kaydınızla eşleştirildi.";
                return RedirectToAction(nameof(Index));
            }

            var unit = new BuildingUnit
            {
                BuildingId = targetBuilding.Id,
                DoorNumber = cleanDoor,
                FloorName = string.IsNullOrWhiteSpace(floorName) ? "Normal Kat" : floorName.Trim(),
                FloorLevel = int.TryParse(new string((floorName ?? "").Where(c => char.IsDigit(c) || c == '-').ToArray()), out var fl) ? fl : 1,
                Category = string.IsNullOrWhiteSpace(category) ? "Daire" : category.Trim(),
                RoomLayout = string.IsNullOrWhiteSpace(roomLayout) ? "3+1" : roomLayout.Trim(),
                GrossSquareMeters = grossSquareMeters,
                NetSquareMeters = netSquareMeters,
                FacadeDirection = facadeDirection?.Trim() ?? "",
                ListPrice = listPrice,
                OwnerUserId = user.Id,
                OwnerName = GMK360.Web.Helpers.PropertyPortfolioHelper.GetPersonalFullName(user),
                OwnerEmail = user.Email,
                OwnerPhone = user.PhoneNumber,
                IsEmpty = true
            };

            _context.BuildingUnits.Add(unit);
            await _context.SaveChangesAsync();

            unit.Building = targetBuilding;
            await GMK360.Web.Helpers.PropertyPortfolioHelper.EnsureLinkedPrivatePropertyForUnitAsync(_context, unit, user.Id);

            TempData["SuccessMessage"] = $"'{targetBuilding.Name} - {unit.DoorNumber}' portföyünüze eklendi!";
            return RedirectToAction(nameof(Index));
        }

        private async Task<bool> CheckPropertyWriteAccessAsync(ApplicationUser user)
        {
            if (User.IsInRole("Admin") || User.IsInRole("SuperAdmin")) return true;
            var quotaSvc = HttpContext.RequestServices.GetService<GMK360.Web.Services.SaasSubscriptionService>();
            if (quotaSvc == null) return true;
            var q = await quotaSvc.GetLandlordFreeQuotaSummaryAsync(user);
            return q.CanWritePropertyData;
        }

        [HttpPost("StartMultiUnitTrial")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> StartMultiUnitTrial()
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return Unauthorized();

            var quotaSvc = HttpContext.RequestServices.GetService<GMK360.Web.Services.SaasSubscriptionService>();
            if (quotaSvc != null)
            {
                var res = await quotaSvc.StartOnDemandPropertyDemoAsync(user, isMultiUnit: true);
                TempData[res.Success ? "SuccessMessage" : "ErrorMessage"] = res.Message;
            }

            return RedirectToAction(nameof(Index));
        }

        // Tek Tıkla Örnek Yatırımcı Portföyü Yükle (3 Farklı Binada Daireler + Cadde Dükkan)
        [HttpPost("AddSamplePortfolio")]
        public async Task<IActionResult> AddSamplePortfolio()
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return Unauthorized();
            var userFullName = user.FullName;

            // 1. Zaten Kardelen Konutları var mı bul veya oluştur
            var kardelen = await _context.Buildings.Include(b => b.Units).FirstOrDefaultAsync(b => b.Name.Contains("Kardelen Konutları"));
            if (kardelen == null)
            {
                kardelen = new Building
                {
                    Name = "Kardelen Konutları - A Blok",
                    BlockName = "A Blok",
                    HasBlock = true,
                    CityId = 34,
                    DistrictId = 1,
                    NeighborhoodId = 1,
                    StreetName = "Bağdat Caddesi",
                    BuildingNumber = "44/A",
                    TotalUnits = 12,
                    TotalFloors = 6,
                    ManagerUserId = user.Id,
                    CreatedByUserId = user.Id,
                    CreatedAt = DateTime.Now,
                    OnboardingStep = 5,
                    IsApproved = true
                };
                _context.Buildings.Add(kardelen);
                await _context.SaveChangesAsync();
            }

            // 2. İkinci Bir Bina: Güneş Park Rezidans
            var gunes = await _context.Buildings.Include(b => b.Units).FirstOrDefaultAsync(b => b.Name.Contains("Güneş Park"));
            if (gunes == null)
            {
                gunes = new Building
                {
                    Name = "Güneş Park Rezidans",
                    BlockName = "B Blok",
                    HasBlock = true,
                    CityId = 34,
                    DistrictId = 2,
                    NeighborhoodId = 1,
                    StreetName = "Fahrettin Kerim Gökay Cad.",
                    BuildingNumber = "102",
                    TotalUnits = 20,
                    TotalFloors = 10,
                    ManagerUserId = user.Id,
                    CreatedByUserId = user.Id,
                    CreatedAt = DateTime.Now,
                    OnboardingStep = 5,
                    IsApproved = true
                };
                _context.Buildings.Add(gunes);
                await _context.SaveChangesAsync();
            }

            // Bu binalara kullanıcıya ait daireleri ekle veya güncelle
            var existingUnits = await _context.BuildingUnits.Where(u => u.OwnerUserId == user.Id).ToListAsync();
            if (!existingUnits.Any())
            {
                // Kardelen Daire 5
                var u1 = new BuildingUnit
                {
                    BuildingId = kardelen.Id,
                    DoorNumber = "Daire 5",
                    FloorLevel = 3,
                    FloorName = "3. Kat",
                    Category = "Daire",
                    RoomLayout = "3+1",
                    OwnerName = userFullName ?? "Murat Akın",
                    OwnerPhone = user.PhoneNumber ?? "0533 100 2002",
                    OwnerUserId = user.Id,
                    TenantName = "Oğuz Şen (Mühendis)",
                    TenantPhone = "0542 999 0005",
                    IsEmpty = false,
                    GrossSquareMeters = 125,
                    NetSquareMeters = 108,
                    ListPrice = 25000m
                };

                // Kardelen Daire 6
                var u2 = new BuildingUnit
                {
                    BuildingId = kardelen.Id,
                    DoorNumber = "Daire 6",
                    FloorLevel = 3,
                    FloorName = "3. Kat",
                    Category = "Daire",
                    RoomLayout = "3+1",
                    OwnerName = userFullName ?? "Murat Akın",
                    OwnerPhone = user.PhoneNumber ?? "0533 100 2002",
                    OwnerUserId = user.Id,
                    TenantName = "Emre Kurt (Avukat)",
                    TenantPhone = "0542 999 0006",
                    IsEmpty = false,
                    GrossSquareMeters = 125,
                    NetSquareMeters = 108,
                    ListPrice = 28000m
                };

                // Kardelen Cadde Dükkan 2
                var u3 = new BuildingUnit
                {
                    BuildingId = kardelen.Id,
                    DoorNumber = "Dükkan 2",
                    FloorLevel = 0,
                    FloorName = "Zemin Kat",
                    Category = "Dukkan",
                    RoomLayout = "Ticari / Mağaza",
                    OwnerName = userFullName ?? "Murat Akın",
                    OwnerPhone = user.PhoneNumber ?? "0533 100 2002",
                    OwnerUserId = user.Id,
                    TenantName = "Kardelen Fırın & Kafe",
                    TenantPhone = "0533 555 1002",
                    IsEmpty = false,
                    GrossSquareMeters = 140,
                    NetSquareMeters = 120,
                    ListPrice = 60000m
                };

                // Güneş Park Daire 8
                var u4 = new BuildingUnit
                {
                    BuildingId = gunes.Id,
                    DoorNumber = "Daire 8",
                    FloorLevel = 4,
                    FloorName = "4. Kat",
                    Category = "Daire",
                    RoomLayout = "2+1",
                    OwnerName = userFullName ?? "Murat Akın",
                    OwnerPhone = user.PhoneNumber ?? "0533 100 2002",
                    OwnerUserId = user.Id,
                    TenantName = "Zeynep Çelik (Doktor)",
                    TenantPhone = "0542 111 0007",
                    IsEmpty = false,
                    GrossSquareMeters = 95,
                    NetSquareMeters = 82,
                    ListPrice = 32000m
                };

                _context.BuildingUnits.AddRange(u1, u2, u3, u4);
                await _context.SaveChangesAsync();

                // Daire İçi Özel Demirbaş Zimmetleri (Kombi, Klima, Ankastre)
                var space1 = new UnitSpace { BuildingUnitId = u1.Id, Name = "Daire İçi Mahrem Alan", Type = "Konut İçi" };
                _context.UnitSpaces.Add(space1);
                await _context.SaveChangesAsync();

                var fix1 = new SpaceFixture { UnitSpaceId = space1.Id, Category = "Isıtma", ItemName = "Yoğuşmalı Kombi", StandardBrand = "Demirdöküm", StandardModel = "Nitromix P24 (Seri No: 99182)", MaintenanceNotes = "Yıllık bakımı Eylül 2026'da yapıldı. Çalışır teslim edildi." };
                var fix2 = new SpaceFixture { UnitSpaceId = space1.Id, Category = "İklimlendirme", ItemName = "Inverter Klima", StandardBrand = "Daikin", StandardModel = "12.000 BTU Sensira", MaintenanceNotes = "Kumandası ve filtreleri temiz teslim edildi." };
                var fix3 = new SpaceFixture { UnitSpaceId = space1.Id, Category = "Mutfak", ItemName = "3'lü Ankastre Set (Ocak, Fırın, Davlumbaz)", StandardBrand = "Siemens", StandardModel = "iQ300 Serisi", MaintenanceNotes = "Tüm gözleri ve rezistansları faal durumda." };
                _context.SpaceFixtures.AddRange(fix1, fix2, fix3);
                await _context.SaveChangesAsync();
            }

            TempData["SuccessMessage"] = "🎉 Harika! 2 Farklı Binada (Kardelen Konutları & Güneş Park) toplam 4 adet mülkünüz (3 Daire + 1 Zemin Dükkan) kiracıları, kira takibi ve kombi/klima zimmetleriyle kokpite başarıyla yüklendi!";
            return RedirectToAction(nameof(Index));
        }

        // Mal Sahibi Daire Özellikleri & Fotoğraf Güncelleme
        [HttpPost("UpdateUnitDetails")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> UpdateUnitDetails(
            int unitId,
            string? roomLayout,
            double? grossSquareMeters,
            double? netSquareMeters,
            string? facadeDirection,
            decimal? listPrice,
            string? photoRoomTag,
            List<IFormFile>? unitPhotos)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return Unauthorized();

            var unit = await _context.BuildingUnits.Include(u => u.Building).FirstOrDefaultAsync(u => u.Id == unitId);
            if (!await CanOwnerAccessUnitAsync(unit, user)) return Forbid();
            if (!await CheckPropertyWriteAccessAsync(user))
            {
                TempData["ErrorMessage"] = "Daire bilgisi ve fotoğraf yüklemek için yukarıdaki '15 Gün Ücretsiz Demo Başlat' butonundan deneme sürenizi başlatın veya paketinizi aktifleştirin.";
                return RedirectToAction(nameof(Index));
            }

            if (!string.IsNullOrWhiteSpace(roomLayout)) unit!.RoomLayout = roomLayout.Trim();
            if (grossSquareMeters.HasValue && grossSquareMeters.Value >= 0) unit!.GrossSquareMeters = grossSquareMeters.Value;
            if (netSquareMeters.HasValue && netSquareMeters.Value >= 0) unit!.NetSquareMeters = netSquareMeters.Value;
            if (facadeDirection != null) unit!.FacadeDirection = facadeDirection.Trim();
            if (listPrice.HasValue && listPrice.Value >= 0) unit!.ListPrice = listPrice.Value;

            var roomTagClean = string.IsNullOrWhiteSpace(photoRoomTag) ? "Genel" : photoRoomTag.Trim();
            int uploadedCount = 0;
            if (unitPhotos != null && unitPhotos.Any())
            {
                var relDir = Path.Combine("uploads", "landlord-units", unit!.Id.ToString());
                var absDir = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot", relDir);
                Directory.CreateDirectory(absDir);

                foreach (var file in unitPhotos.Take(10))
                {
                    if (file == null || file.Length <= 0 || file.Length > 10 * 1024 * 1024) continue;
                    var ext = Path.GetExtension(file.FileName)?.ToLowerInvariant();
                    if (ext != ".jpg" && ext != ".jpeg" && ext != ".png" && ext != ".webp") continue;

                    var safeName = $"{Guid.NewGuid():N}{ext}";
                    var absPath = Path.Combine(absDir, safeName);
                    using (var fs = new FileStream(absPath, FileMode.Create))
                    {
                        await file.CopyToAsync(fs);
                    }

                    var url = $"/uploads/landlord-units/{unit.Id}/{safeName}";
                    _context.DocumentArchives.Add(new DocumentArchive
                    {
                        BuildingId = unit.BuildingId,
                        Title = $"{unit.Building?.Name ?? "Daire"} No:{unit.DoorNumber} ({roomTagClean})",
                        DocumentUrl = url,
                        UploadDate = DateTime.UtcNow,
                        FileName = file.FileName ?? safeName,
                        FileExtension = ext,
                        Category = roomTagClean,
                        Year = DateTime.UtcNow.Year,
                        SourceModule = "LandlordUnitPhoto",
                        SourceRecordId = unit.Id,
                        Status = "Tamamlandı",
                        CreatedAt = DateTime.UtcNow
                    });
                    uploadedCount++;
                }
            }

            await _context.SaveChangesAsync();
            TempData["SuccessMessage"] = $"Daire {unit!.DoorNumber} bilgileri güncellendi" + (uploadedCount > 0 ? $" ve {uploadedCount} ({roomTagClean}) fotoğrafı eklendi." : ".");
            return RedirectToAction(nameof(Index));
        }

        [HttpPost("DeleteUnitPhoto")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteUnitPhoto(int photoId, int unitId)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return Unauthorized();

            var unit = await _context.BuildingUnits.FirstOrDefaultAsync(u => u.Id == unitId);
            if (!await CanOwnerAccessUnitAsync(unit, user)) return Forbid();

            var doc = await _context.DocumentArchives.FirstOrDefaultAsync(d =>
                d.Id == photoId && d.SourceModule == "LandlordUnitPhoto" && d.SourceRecordId == unitId && !d.IsDeleted);
            if (doc != null)
            {
                doc.IsDeleted = true;
                doc.UpdatedAt = DateTime.UtcNow;
                await _context.SaveChangesAsync();
                TempData["SuccessMessage"] = "Fotoğraf daire albümünden kaldırıldı.";
            }
            return RedirectToAction(nameof(Index));
        }

        // Fiziki Teslim Durumu (Boya, Parke, Tesisat, Anahtar) & Sayaç İlk Endeks Kaydı
        [HttpPost("SaveUnitConditionAndMeters")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SaveUnitConditionAndMeters(
            int unitId,
            string paintStatus,
            string floorStatus,
            string windowDoorStatus,
            string plumbingElectricStatus,
            string keysSummary,
            string? generalConditionNote,
            string? meterElecNo,
            string? meterElecIndex,
            string? meterWaterNo,
            string? meterWaterIndex,
            string? meterGasNo,
            string? meterGasIndex)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return Unauthorized();

            var unit = await _context.BuildingUnits.FirstOrDefaultAsync(u => u.Id == unitId);
            if (!await CanOwnerAccessUnitAsync(unit, user)) return Forbid();
            if (!await CheckPropertyWriteAccessAsync(user))
            {
                TempData["ErrorMessage"] = "Teslim durumu ve sayaç kaydı için önce 15 günlük ücretsiz demonuzu başlatın.";
                return RedirectToAction(nameof(Index));
            }

            var space = await GMK360.Web.Helpers.PropertyPortfolioHelper.EnsureUnitPrimarySpaceAsync(_context, unit!);

            await GMK360.Web.Helpers.PropertyPortfolioHelper.UpsertUnitFixtureByCategoryAsync(_context, space.Id, "TeslimDurumu", "Boya & Badana Durumu", "Duvar / Tavan", paintStatus, generalConditionNote);
            await GMK360.Web.Helpers.PropertyPortfolioHelper.UpsertUnitFixtureByCategoryAsync(_context, space.Id, "TeslimDurumu", "Zemin, Parke & Seramik", "Yüzey", floorStatus, null);
            await GMK360.Web.Helpers.PropertyPortfolioHelper.UpsertUnitFixtureByCategoryAsync(_context, space.Id, "TeslimDurumu", "Kapı, Pencere & Kilitler", "Doğrama", windowDoorStatus, null);
            await GMK360.Web.Helpers.PropertyPortfolioHelper.UpsertUnitFixtureByCategoryAsync(_context, space.Id, "TeslimDurumu", "Elektrik, Priz & Sıhhi Tesisat", "Tesisat", plumbingElectricStatus, null);
            await GMK360.Web.Helpers.PropertyPortfolioHelper.UpsertUnitFixtureByCategoryAsync(_context, space.Id, "TeslimDurumu", "Anahtar & Kumanda Teslimi", "Teslim Takımı", keysSummary, null);

            if (!string.IsNullOrWhiteSpace(meterElecNo) || !string.IsNullOrWhiteSpace(meterElecIndex))
                await GMK360.Web.Helpers.PropertyPortfolioHelper.UpsertUnitFixtureByCategoryAsync(_context, space.Id, "Sayac", "Elektrik Sayacı", meterElecNo, meterElecIndex, "Mühürlü & Çalışır");
            if (!string.IsNullOrWhiteSpace(meterWaterNo) || !string.IsNullOrWhiteSpace(meterWaterIndex))
                await GMK360.Web.Helpers.PropertyPortfolioHelper.UpsertUnitFixtureByCategoryAsync(_context, space.Id, "Sayac", "Su Sayacı", meterWaterNo, meterWaterIndex, "Sayaç Faal");
            if (!string.IsNullOrWhiteSpace(meterGasNo) || !string.IsNullOrWhiteSpace(meterGasIndex))
                await GMK360.Web.Helpers.PropertyPortfolioHelper.UpsertUnitFixtureByCategoryAsync(_context, space.Id, "Sayac", "Doğalgaz Sayacı", meterGasNo, meterGasIndex, "Güvenli & Açık");

            await _context.SaveChangesAsync();
            TempData["SuccessMessage"] = $"🛡️ '{unit!.DoorNumber}' fiziki teslim hali ve sayaç endeksleri kaydedildi (Tutanağa otomatik işlenir).";
            return RedirectToAction(nameof(Index));
        }

        // Daire İçi Demirbaş / Eşya / Sayaç Ekle
        [HttpPost("AddUnitFixture")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AddUnitFixture(
            int unitId,
            string category,
            string itemName,
            string? standardBrand,
            string? standardModel,
            double quantity = 1,
            string? maintenanceNotes = null)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return Unauthorized();

            var unit = await _context.BuildingUnits
                .Include(u => u.Spaces)
                .FirstOrDefaultAsync(u => u.Id == unitId);
            if (!await CanOwnerAccessUnitAsync(unit, user)) return Forbid();
            if (!await CheckPropertyWriteAccessAsync(user))
            {
                TempData["ErrorMessage"] = "Demirbaş/eşya kaydı için önce '15 Gün Ücretsiz Demo Başlat' butonundan deneme sürenizi başlatın.";
                return RedirectToAction(nameof(Index));
            }
            if (string.IsNullOrWhiteSpace(itemName))
            {
                TempData["ErrorMessage"] = "Lütfen eşya/demirbaş adını yazınız.";
                return RedirectToAction(nameof(Index));
            }

            var space = unit!.Spaces.FirstOrDefault(s => s.Name == "Daire İçi Alan") ?? unit.Spaces.FirstOrDefault();
            if (space == null)
            {
                space = new UnitSpace
                {
                    BuildingUnitId = unit.Id,
                    Name = "Daire İçi Alan",
                    Type = "Konut İçi"
                };
                _context.UnitSpaces.Add(space);
                await _context.SaveChangesAsync();
            }

            _context.SpaceFixtures.Add(new SpaceFixture
            {
                UnitSpaceId = space.Id,
                Category = string.IsNullOrWhiteSpace(category) ? "Genel" : category.Trim(),
                ItemName = itemName.Trim(),
                Quantity = quantity > 0 ? quantity : 1,
                Unit = "Adet",
                StandardBrand = string.IsNullOrWhiteSpace(standardBrand) ? null : standardBrand.Trim(),
                StandardModel = string.IsNullOrWhiteSpace(standardModel) ? null : standardModel.Trim(),
                MaintenanceNotes = string.IsNullOrWhiteSpace(maintenanceNotes) ? null : maintenanceNotes.Trim(),
                IsCustomizable = true,
                CreatedAt = DateTime.UtcNow
            });

            await _context.SaveChangesAsync();
            TempData["SuccessMessage"] = $"'{itemName.Trim()}' Daire {unit.DoorNumber} zimmet/demirbaş listesine eklendi.";
            return RedirectToAction(nameof(Index));
        }

        [HttpPost("DeleteUnitFixture")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteUnitFixture(int fixtureId, int unitId)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return Unauthorized();

            var unit = await _context.BuildingUnits.FirstOrDefaultAsync(u => u.Id == unitId);
            if (!await CanOwnerAccessUnitAsync(unit, user)) return Forbid();

            var fixture = await _context.SpaceFixtures
                .Include(f => f.UnitSpace)
                .FirstOrDefaultAsync(f => f.Id == fixtureId && f.UnitSpace != null && f.UnitSpace.BuildingUnitId == unitId && !f.IsDeleted);
            if (fixture != null)
            {
                fixture.IsDeleted = true;
                fixture.UpdatedAt = DateTime.UtcNow;
                await _context.SaveChangesAsync();
                TempData["SuccessMessage"] = $"'{fixture.ItemName}' listeden kaldırıldı.";
            }
            return RedirectToAction(nameof(Index));
        }

        // Yapay Zekâ Bölge Emsal + m² Kira & Satış Değerleme Analizi
        [HttpGet("GetUnitNeighborhoodAnalysis")]
        public async Task<IActionResult> GetUnitNeighborhoodAnalysis(int unitId)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return Unauthorized();

            var unit = await _context.BuildingUnits
                .Include(u => u.Building).ThenInclude(b => b.District)
                .Include(u => u.Building).ThenInclude(b => b.Neighborhood)
                .Include(u => u.Building).ThenInclude(b => b.City)
                .Include(u => u.Spaces).ThenInclude(s => s.Fixtures)
                .FirstOrDefaultAsync(u => u.Id == unitId);
            if (!await CanOwnerAccessUnitAsync(unit, user)) return Forbid();

            var b = unit!.Building;
            var gemini = HttpContext.RequestServices.GetService<GMK360.Core.Interfaces.IGeminiAiService>();
            var features = unit.Spaces?
                .SelectMany(s => s.Fixtures ?? new List<SpaceFixture>())
                .Where(f => !f.IsDeleted)
                .Select(f => string.IsNullOrWhiteSpace(f.StandardModel) ? f.ItemName : $"{f.ItemName}: {f.StandardModel}")
                .ToList() ?? new List<string>();

            var val = await GMK360.Web.Helpers.PropertyPortfolioHelper.BuildUnitValuationAsync(
                _context,
                gemini,
                b,
                $"{b?.Name} • No:{unit.DoorNumber} ({unit.RoomLayout ?? "Belirtilmedi"}, {unit.GrossSquareMeters ?? 0} m²)",
                unit.RoomLayout,
                unit.GrossSquareMeters ?? 0,
                unit.NetSquareMeters ?? 0,
                unit.FloorLevel,
                unit.FacadeDirection,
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

        // Bölgedeki Emlak Ofisleri & Danışmanları Bul
        [HttpGet("GetRegionConsultants")]
        public async Task<IActionResult> GetRegionConsultants(int unitId)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return Unauthorized();

            var unit = await _context.BuildingUnits.Include(u => u.Building).FirstOrDefaultAsync(u => u.Id == unitId);
            if (!await CanOwnerAccessUnitAsync(unit, user)) return Forbid();

            var consultants = await GMK360.Web.Helpers.PropertyPortfolioHelper.FindRegionConsultantsAsync(
                _context, unit!.Building?.CityId, unit.Building?.DistrictId);
            return Json(new { success = true, consultants });
        }

        // Seçilen Emlakçı / Danışmana Tek Tıkla Kiracı veya Satış Yetki Talebi Gönder
        [HttpPost("RequestAgentMandate")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> RequestAgentMandate(int unitId, string consultantUserId, string mandateType = "Kiralık", decimal? targetPrice = null, string? note = null)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return Unauthorized();

            var unit = await _context.BuildingUnits
                .Include(u => u.Building).ThenInclude(b => b.District)
                .Include(u => u.Spaces).ThenInclude(s => s.Fixtures)
                .FirstOrDefaultAsync(u => u.Id == unitId);
            if (!await CanOwnerAccessUnitAsync(unit, user)) return Forbid();
            if (string.IsNullOrWhiteSpace(consultantUserId))
            {
                TempData["ErrorMessage"] = "Lütfen bir emlak danışmanı seçiniz.";
                return RedirectToAction(nameof(Index));
            }

            var prop = await GMK360.Web.Helpers.PropertyPortfolioHelper.EnsureLinkedPrivatePropertyForUnitAsync(_context, unit!, user.Id);
            var interiorSummary = unit!.Spaces != null && unit.Spaces.Any()
                ? " | İç Hacimler: " + string.Join(", ", unit.Spaces.Select(s => s.SquareMeters.HasValue && s.SquareMeters.Value > 0 ? $"{s.Name} ({s.SquareMeters.Value:N0} m²)" : s.Name).Take(8))
                : string.Empty;
            if (!string.IsNullOrEmpty(interiorSummary) && (string.IsNullOrWhiteSpace(prop.Description) || prop.Description.Contains("özel takip ve sözleşme")))
            {
                prop.Description = $"{unit.Building?.Name} {unit.DoorNumber} • {unit.RoomLayout ?? "-"} • Net {unit.NetSquareMeters ?? 0:N0} m² / Brüt {unit.GrossSquareMeters ?? 0:N0} m²{interiorSummary}";
            }
            var senderName = GMK360.Web.Helpers.PropertyPortfolioHelper.GetPersonalFullName(user);
            var priceText = (targetPrice ?? unit!.ListPrice ?? 0m) > 0 ? $"{(targetPrice ?? unit!.ListPrice ?? 0m):N0} ₺" : "Belirtilmedi";

            string msgContent = $"[Mülk Sahibi {mandateType} Yetki / Danışmanlık Talebi] {senderName} ({user.PhoneNumber ?? user.Email}) → "
                + $"{unit!.Building?.Name} {unit.DoorNumber} ({unit.Building?.District?.Name ?? ""}, {unit.RoomLayout ?? "-"}, {unit.GrossSquareMeters ?? 0} m²) için "
                + $"hedef fiyat {priceText}.{interiorSummary}{(string.IsNullOrWhiteSpace(note) ? "" : " Not: " + note.Trim())}";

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
                Title = $"Yeni {mandateType} Mülk Portföy Talebi",
                Message = msgContent,
                LinkUrl = $"/Property/Detail/{prop.Id}",
                CreatedAt = DateTime.UtcNow
            });

            await _context.SaveChangesAsync();
            TempData["SuccessMessage"] = $"🤝 {unit.Building?.Name} - {unit.DoorNumber} için seçtiğiniz emlak danışmanına '{mandateType}' çalışma talebiniz iletildi!";
            return RedirectToAction(nameof(Index));
        }

        // Daire İçi & Fotoğraf Hazırlığı Sonrası Kontrollü Emlak Portalı İlanı Yayınlama (veya Mevcut Takip Kaydını İlana Açma)
        [HttpPost("ConvertToPropertyListing")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ConvertToPropertyListing(
            int unitId,
            string? title = null,
            string? description = null,
            decimal? price = null,
            string? listingType = "Kiralık",
            string? roomCount = null,
            int? grossArea = null,
            int? netArea = null)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return Unauthorized();

            var unit = await _context.BuildingUnits
                .Include(u => u.Building)
                .Include(u => u.Spaces).ThenInclude(s => s.Fixtures)
                .FirstOrDefaultAsync(u => u.Id == unitId);
            if (!await CanOwnerAccessUnitAsync(unit, user)) return Forbid();
            if (!await CheckPropertyWriteAccessAsync(user))
            {
                TempData["ErrorMessage"] = "İlan yayınlamak için önce 15 günlük demo başlatmalı veya Tek/Çoklu Mülk paketinizi aktifleştirmelisiniz.";
                return RedirectToAction(nameof(Index));
            }

            bool isSale = string.Equals(listingType, "Satılık", StringComparison.OrdinalIgnoreCase);
            var statusKeyword = isSale ? "Satılık" : "Kiralık";
            var rentStatus = await _context.DefinitionValues.FirstOrDefaultAsync(v => v.SystemCode == (isSale ? "SALE" : "RENT"))
                          ?? await _context.DefinitionValues.FirstOrDefaultAsync(v => v.Name.Contains(statusKeyword));
            var resType = await _context.DefinitionValues.FirstOrDefaultAsync(v => v.SystemCode == "RESIDENTIAL")
                       ?? await _context.DefinitionValues.FirstOrDefaultAsync(v => v.Name.Contains("Konut"));

            var effectiveRoom = !string.IsNullOrWhiteSpace(roomCount) ? roomCount.Trim() : (unit!.RoomLayout ?? "3+1");
            var effectiveGross = grossArea.HasValue && grossArea.Value > 0 ? grossArea.Value : (int)(unit!.GrossSquareMeters ?? 110);
            var effectiveNet = netArea.HasValue && netArea.Value > 0 ? netArea.Value : (int)(unit!.NetSquareMeters ?? Math.Round(effectiveGross * 0.85));
            var effectivePrice = price.HasValue && price.Value > 0 ? price.Value : (unit!.ListPrice ?? 25000m);

            var fixtureText = string.Join(", ", (unit!.Spaces ?? new List<UnitSpace>())
                .SelectMany(s => s.Fixtures ?? new List<SpaceFixture>())
                .Where(f => !f.IsDeleted && f.Category != "Sayac")
                .Select(f => string.IsNullOrWhiteSpace(f.StandardBrand) ? f.ItemName : $"{f.StandardBrand} {f.ItemName}"));

            var defaultDesc = $"{unit.Building?.Name ?? "Sitede"} {statusKeyword.ToLower()} {effectiveRoom} ({effectiveGross} m²). "
                + (!string.IsNullOrWhiteSpace(fixtureText) ? $"Daire içi demirbaşlar: {fixtureText}." : "");

            Property? prop = unit.PropertyId.HasValue
                ? await _context.Properties.Include(p => p.Images).FirstOrDefaultAsync(p => p.Id == unit.PropertyId.Value && !p.IsDeleted)
                : null;

            if (prop == null)
            {
                prop = new Property
                {
                    Currency = "TRY",
                    BuildingId = unit.BuildingId,
                    UserId = user.Id,
                    OwnerUserId = user.Id,
                    CreatedAt = DateTime.UtcNow
                };
                _context.Properties.Add(prop);
            }

            prop.Title = !string.IsNullOrWhiteSpace(title) ? title.Trim() : $"{unit.Building?.Name ?? "Merkezi"} - {statusKeyword} {effectiveRoom} ({unit.DoorNumber})";
            prop.Description = !string.IsNullOrWhiteSpace(description) ? description.Trim() : defaultDesc;
            prop.Price = effectivePrice;
            prop.GrossArea = effectiveGross;
            prop.NetArea = effectiveNet;
            prop.RoomCount = effectiveRoom;
            prop.DoorNumber = unit.DoorNumber;
            prop.FloorNumber = unit.FloorLevel;
            prop.Facade = unit.FacadeDirection;
            prop.State = ListingState.Active;
            prop.StatusId = rentStatus?.Id ?? (prop.StatusId > 0 ? prop.StatusId : 1);
            prop.TypeId = resType?.Id ?? (prop.TypeId > 0 ? prop.TypeId : 1);
            prop.UpdatedAt = DateTime.UtcNow;

            await _context.SaveChangesAsync();

            var photos = await _context.DocumentArchives
                .Where(d => !d.IsDeleted && d.SourceModule == "LandlordUnitPhoto" && d.SourceRecordId == unit.Id && !string.IsNullOrWhiteSpace(d.DocumentUrl))
                .OrderBy(d => d.Id)
                .ToListAsync();
            var existingImageUrls = prop.Images?.Where(i => !i.IsDeleted).Select(i => i.ImageUrl).ToHashSet() ?? new HashSet<string>();
            int order = existingImageUrls.Count;
            foreach (var ph in photos)
            {
                if (existingImageUrls.Contains(ph.DocumentUrl)) continue;
                _context.PropertyImages.Add(new PropertyImage
                {
                    PropertyId = prop.Id,
                    ImageUrl = ph.DocumentUrl,
                    IsCover = order == 0,
                    SortOrder = order++,
                    CreatedAt = DateTime.UtcNow
                });
            }

            unit.PropertyId = prop.Id;
            unit.ListingType = statusKeyword;
            unit.RoomLayout = effectiveRoom;
            unit.GrossSquareMeters = effectiveGross;
            unit.NetSquareMeters = effectiveNet;
            unit.ListPrice = effectivePrice;
            await _context.SaveChangesAsync();

            TempData["SuccessMessage"] = $"🎉 '{unit.DoorNumber}' için Emlak Portalı {statusKeyword} ilanı ({photos.Count} fotoğrafla) yayına alındı!";
            return RedirectToAction(nameof(Index));
        }

        // Çift Yönlü İlan Yönetimi: Yayındaki İlanı Tek Tıkla Yayından Kaldır / Pasife Al
        [HttpPost("UnpublishPropertyListing")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> UnpublishPropertyListing(int propertyId, int? unitId = null)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return Unauthorized();

            var prop = await _context.Properties.FirstOrDefaultAsync(p => p.Id == propertyId && !p.IsDeleted);
            if (prop == null) return NotFound();

            bool canAccess = User.IsInRole("Admin") || User.IsInRole("SuperAdmin") || prop.UserId == user.Id || prop.OwnerUserId == user.Id;
            if (!canAccess && unitId.HasValue)
            {
                var u = await _context.BuildingUnits.FirstOrDefaultAsync(x => x.Id == unitId.Value);
                canAccess = await CanOwnerAccessUnitAsync(u, user);
            }
            if (!canAccess) return Forbid();

            prop.State = ListingState.Passive;
            prop.UpdatedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync();

            TempData["SuccessMessage"] = "İlan yayından kaldırıldı (verileriniz ve fotoğraflarınız korundu, dilediğiniz zaman tek tıkla tekrar yayınlayabilirsiniz).";
            return RedirectToAction(nameof(Index));
        }

        // Daire İçi Eşya, Fiziki Durum, Fotoğraflı Kanıt & Sayaç Teslim-Tesellüm Tutanağı (A4 Baskı)
        [HttpGet("PrintDeliveryProtocol")]
        public async Task<IActionResult> PrintDeliveryProtocol(int unitId, string mode = "entry")
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return Unauthorized();

            var unit = await _context.BuildingUnits
                .Include(u => u.Building).ThenInclude(b => b.City)
                .Include(u => u.Building).ThenInclude(b => b.District)
                .Include(u => u.Building).ThenInclude(b => b.Neighborhood)
                .Include(u => u.Spaces)
                    .ThenInclude(s => s.Fixtures)
                .FirstOrDefaultAsync(u => u.Id == unitId);

            if (!await CanOwnerAccessUnitAsync(unit, user)) return Forbid();

            TenancyContract? activeContract = unit!.PropertyId.HasValue
                ? await _context.TenancyContracts
                    .Where(c => !c.IsDeleted && c.PropertyId == unit.PropertyId.Value && c.IsActive)
                    .OrderByDescending(c => c.Id)
                    .FirstOrDefaultAsync()
                : null;

            var unitPhotos = await _context.DocumentArchives
                .Where(d => !d.IsDeleted && d.SourceModule == "LandlordUnitPhoto" && d.SourceRecordId == unit.Id && !string.IsNullOrWhiteSpace(d.DocumentUrl))
                .OrderBy(d => d.Id)
                .ToListAsync();

            ViewBag.OwnerDisplayName = GMK360.Web.Helpers.PropertyPortfolioHelper.GetPersonalFullName(user, unit.OwnerName ?? "Mülk Sahibi");
            ViewBag.OwnerPhone = !string.IsNullOrWhiteSpace(unit.OwnerPhone) ? unit.OwnerPhone : (user.PhoneNumber ?? "-");
            ViewBag.ActiveContract = activeContract;
            ViewBag.UnitPhotos = unitPhotos;
            ViewBag.ProtocolMode = string.Equals(mode, "exit", StringComparison.OrdinalIgnoreCase) ? "exit" : "entry";
            return View(unit);
        }

        // 6098 TBK Konut / Çatılı İşyeri Kira Sözleşmesi (A4 Baskı)
        [HttpGet("PrintLeaseContract")]
        public async Task<IActionResult> PrintLeaseContract(int unitId)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return Unauthorized();

            var unit = await _context.BuildingUnits
                .Include(u => u.Building).ThenInclude(b => b.City)
                .Include(u => u.Building).ThenInclude(b => b.District)
                .Include(u => u.Building).ThenInclude(b => b.Neighborhood)
                .Include(u => u.Spaces).ThenInclude(s => s.Fixtures)
                .FirstOrDefaultAsync(u => u.Id == unitId);

            if (!await CanOwnerAccessUnitAsync(unit, user)) return Forbid();

            TenancyContract? activeContract = unit!.PropertyId.HasValue
                ? await _context.TenancyContracts
                    .Where(c => !c.IsDeleted && c.PropertyId == unit.PropertyId.Value && c.IsActive)
                    .OrderByDescending(c => c.Id)
                    .FirstOrDefaultAsync()
                : null;

            ViewBag.OwnerUser = user;
            ViewBag.OwnerDisplayName = GMK360.Web.Helpers.PropertyPortfolioHelper.GetPersonalFullName(user, unit.OwnerName ?? "Kiraya Veren");
            ViewBag.OwnerTcMasked = GMK360.Web.Helpers.TcknHelper.IsValidTcIdentity(user.TcIdentityNo)
                ? GMK360.Web.Helpers.TcknHelper.Mask(user.TcIdentityNo)
                : ".......................";
            ViewBag.ActiveContract = activeContract;
            return View(unit);
        }

        // Mart Ayı Konsolide GMSİ Yıllık Kira Gelir Vergisi Beyannamesi Gerçek Gider Raporu
        [HttpGet("PrintLandlordGmsiTaxReport")]
        public async Task<IActionResult> PrintLandlordGmsiTaxReport(int? year = null)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return Unauthorized();

            int taxYear = year ?? DateTime.Now.Year;
            var units = await _context.BuildingUnits
                .Include(u => u.Building)
                .Include(u => u.Debts)
                    .ThenInclude(d => d.BuildingExpense)
                .Where(u => u.OwnerUserId == user.Id
                    || (!string.IsNullOrEmpty(user.Email) && u.OwnerEmail == user.Email)
                    || (!string.IsNullOrEmpty(user.PhoneNumber) && u.OwnerPhone == user.PhoneNumber))
                .Where(u => !(u.Category ?? "").StartsWith("OrtakAlan"))
                .ToListAsync();

            var unitPropIds = units.Where(u => u.PropertyId.HasValue).Select(u => u.PropertyId!.Value).ToList();
            var rawOwnProps = await _context.Properties.AsNoTracking()
                .Where(p => !p.IsDeleted && (p.UserId == user.Id || p.OwnerUserId == user.Id))
                .Select(p => new { p.Id, p.Title, p.ManagementRole, p.IsResident, p.TenantName })
                .ToListAsync();
            var rawOwnPropIds = rawOwnProps.Select(p => p.Id).ToList();
            var activeContractPropSet = rawOwnPropIds.Any()
                ? (await _context.TenancyContracts.AsNoTracking()
                    .Where(c => !c.IsDeleted && rawOwnPropIds.Contains(c.PropertyId) && c.IsActive)
                    .Select(c => c.PropertyId)
                    .Distinct()
                    .ToListAsync()).ToHashSet()
                : new HashSet<int>();
            var ownPropIds = rawOwnProps
                .Where(p => !GMK360.Web.Helpers.PropertyPortfolioHelper.IsPersonalHouseholdOnlyProperty(
                    p.Title, p.ManagementRole, p.IsResident, p.TenantName, activeContractPropSet.Contains(p.Id)))
                .Select(p => p.Id)
                .ToList();
            var allPropIds = unitPropIds.Concat(ownPropIds).Distinct().ToList();

            decimal collectedRentInYear = allPropIds.Any()
                ? await _context.PropertyFinancialRecords
                    .Where(r => !r.IsDeleted
                        && allPropIds.Contains(r.PropertyId)
                        && r.ExpenseCategory == "KiraTahsilat"
                        && r.IsCompleted
                        && r.DueDate.Year == taxYear)
                    .SumAsync(r => r.PaidAmount)
                : 0m;

            decimal recordedPropertyExpensesInYear = allPropIds.Any()
                ? await _context.PropertyExpenses
                    .Where(e => !e.IsDeleted && allPropIds.Contains(e.PropertyId) && e.TaxYear == taxYear && e.IsTaxDeductible)
                    .SumAsync(e => e.Amount)
                : 0m;

            decimal recordedFinancialExpensesInYear = allPropIds.Any()
                ? await _context.PropertyFinancialRecords
                    .Where(r => !r.IsDeleted
                        && allPropIds.Contains(r.PropertyId)
                        && r.ExpenseCategory != "KiraTahsilat"
                        && r.ExpenseCategory != "HaneOdeme"
                        && r.IsCompleted
                        && r.DueDate.Year == taxYear)
                    .SumAsync(r => r.PaidAmount > 0 ? r.PaidAmount : r.TotalAmount)
                : 0m;

            var activeContractsByProp = allPropIds.Any()
                ? (await _context.TenancyContracts
                    .Where(c => !c.IsDeleted && allPropIds.Contains(c.PropertyId) && c.IsActive)
                    .ToListAsync())
                    .GroupBy(c => c.PropertyId)
                    .ToDictionary(g => g.Key, g => g.First())
                : new Dictionary<int, TenancyContract>();

            ViewBag.User = user;
            ViewBag.TaxYear = taxYear;
            ViewBag.CollectedRentInYear = collectedRentInYear;
            ViewBag.ExtraDeductibleExpensesInYear = recordedPropertyExpensesInYear + recordedFinancialExpensesInYear;
            ViewBag.ActiveContractsByProp = activeContractsByProp;
            return View(units);
        }

        // Kiracı & Sözleşme Kaydet / Güncelle (BuildingUnit + Property + TenancyContract Senkron)
        [HttpPost("SaveUnitTenantContract")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SaveUnitTenantContract(
            int unitId,
            int? propertyId,
            string tenantName,
            string? tenantPhone,
            string? tenantEmail,
            decimal rentAmount,
            int paymentDay,
            DateTime startDate,
            DateTime endDate,
            string? payeeIban = null,
            bool isNotaryApproved = false,
            string? notaryName = null,
            string? notaryNumber = null)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return Unauthorized();

            if (string.IsNullOrWhiteSpace(tenantName))
            {
                TempData["ErrorMessage"] = "Lütfen kiracı adını ve soyadını giriniz.";
                return RedirectToAction(nameof(Index));
            }

            BuildingUnit? unit = null;
            Property? property = null;

            if (unitId > 0)
            {
                unit = await _context.BuildingUnits.Include(u => u.Building).FirstOrDefaultAsync(u => u.Id == unitId);
                if (!await CanOwnerAccessUnitAsync(unit, user)) return Forbid();
                property = await GMK360.Web.Helpers.PropertyPortfolioHelper.EnsureLinkedPrivatePropertyForUnitAsync(_context, unit!, user.Id);
            }
            else if (propertyId.HasValue && propertyId.Value > 0)
            {
                property = await _context.Properties.FirstOrDefaultAsync(p => p.Id == propertyId.Value && !p.IsDeleted && (p.UserId == user.Id || p.OwnerUserId == user.Id));
                if (property == null) return NotFound("Mülk bulunamadı veya yetkiniz yok.");
            }
            else
            {
                return BadRequest();
            }

            int safePayDay = Math.Clamp(paymentDay <= 0 ? 5 : paymentDay, 1, 31);
            var cleanTenant = tenantName.Trim();
            var cleanPhone = tenantPhone?.Trim();
            var cleanEmail = tenantEmail?.Trim();

            // Önceki aktif sözleşmeleri kapat
            var prevContracts = await _context.TenancyContracts
                .Where(c => c.PropertyId == property.Id && c.IsActive)
                .ToListAsync();
            foreach (var oldC in prevContracts)
            {
                oldC.IsActive = false;
                oldC.UpdatedAt = DateTime.UtcNow;
            }

            // Yeni aktif sözleşme oluştur
            _context.TenancyContracts.Add(new TenancyContract
            {
                PropertyId = property.Id,
                TenantName = cleanTenant,
                StartDate = startDate == default ? DateTime.Today : startDate,
                EndDate = endDate == default ? DateTime.Today.AddYears(1) : endDate,
                MonthlyRentAmount = rentAmount,
                PaymentDay = safePayDay,
                PayeeName = GMK360.Web.Helpers.PropertyPortfolioHelper.GetPersonalFullName(user),
                PayeeIban = payeeIban?.Trim(),
                IsNotaryApproved = isNotaryApproved,
                NotaryName = notaryName?.Trim(),
                NotaryNumber = notaryNumber?.Trim(),
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            });

            bool listingWasAutoClosed = false;
            if (property.State == ListingState.Active)
            {
                property.State = ListingState.Rented;
                listingWasAutoClosed = true;
            }

            property.TenantName = cleanTenant;
            property.TenantPhone = cleanPhone;
            property.TenantEmail = cleanEmail;
            property.RentAmount = rentAmount;
            property.Price = rentAmount > 0 ? rentAmount : property.Price;
            property.ContractStartDate = startDate == default ? DateTime.Today : startDate;
            property.ContractEndDate = endDate == default ? DateTime.Today.AddYears(1) : endDate;
            property.UpdatedAt = DateTime.UtcNow;

            if (unit != null)
            {
                unit.TenantName = cleanTenant;
                unit.TenantPhone = cleanPhone;
                unit.TenantEmail = cleanEmail;
                unit.IsEmpty = false;
                unit.ListPrice = rentAmount;
            }

            await _context.SaveChangesAsync();

            TempData["SuccessMessage"] = listingWasAutoClosed
                ? $"✅ '{cleanTenant}' için kira sözleşmesi kaydedildi ve yayındaki kiralık ilan otomatik olarak 'Kiralandı' durumuna çekilip yayından kaldırıldı!"
                : $"✅ '{cleanTenant}' için kira sözleşmesi (her ayın {safePayDay}. günü, {rentAmount:N0} ₺) kaydedildi.";
            return RedirectToAction(nameof(Index));
        }

        // Kiracı Çıkışı / Sözleşmeyi Sonlandır
        [HttpPost("EndUnitTenancy")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> EndUnitTenancy(int unitId, int? propertyId = null)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return Unauthorized();

            BuildingUnit? unit = unitId > 0
                ? await _context.BuildingUnits.FirstOrDefaultAsync(u => u.Id == unitId)
                : null;
            if (unit != null && !await CanOwnerAccessUnitAsync(unit, user)) return Forbid();

            int? targetPropId = unit?.PropertyId ?? propertyId;
            if (targetPropId.HasValue)
            {
                var prop = await _context.Properties.FirstOrDefaultAsync(p => p.Id == targetPropId.Value && !p.IsDeleted);
                if (prop != null)
                {
                    if (unit == null && prop.UserId != user.Id && prop.OwnerUserId != user.Id && !User.IsInRole("Admin") && !User.IsInRole("SuperAdmin"))
                        return Forbid();

                    var contracts = await _context.TenancyContracts.Where(c => c.PropertyId == prop.Id && c.IsActive).ToListAsync();
                    foreach (var c in contracts)
                    {
                        c.IsActive = false;
                        c.UpdatedAt = DateTime.UtcNow;
                    }

                    prop.TenantName = null;
                    prop.TenantPhone = null;
                    prop.TenantEmail = null;
                    if (prop.State == ListingState.Rented) prop.State = ListingState.Passive;
                    prop.UpdatedAt = DateTime.UtcNow;
                }
            }

            if (unit != null)
            {
                unit.TenantName = null;
                unit.TenantPhone = null;
                unit.TenantEmail = null;
                unit.IsEmpty = true;
            }

            await _context.SaveChangesAsync();
            TempData["SuccessMessage"] = "Kiracı sözleşmesi sonlandırıldı; mülk yeniden 'Boş / Müsait' durumuna alındı. Dilerseniz tek tıkla ilana çıkabilirsiniz.";
            return RedirectToAction(nameof(Index));
        }

        [HttpPost("SaveTenant")]
        [ValidateAntiForgeryToken]
        public Task<IActionResult> SaveTenant([FromForm] int propertyId, [FromForm] string tenantName, [FromForm] string tenantPhone, [FromForm] decimal rentAmount, [FromForm] DateTime startDate, [FromForm] DateTime endDate)
            => SaveUnitTenantContract(0, propertyId, tenantName, tenantPhone, null, rentAmount, 5, startDate, endDate);

        // Gerçek Aylık Kira Tahsilatı İşaretleme / Geri Alma
        [HttpPost("MarkRentPaid")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> MarkRentPaid([FromForm] int? unitId, [FromForm] int? propertyId, [FromForm] decimal? amount, [FromForm] string? note, [FromForm] bool undo = false)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return Unauthorized();

            BuildingUnit? unit = unitId.HasValue && unitId.Value > 0
                ? await _context.BuildingUnits.Include(u => u.Building).FirstOrDefaultAsync(u => u.Id == unitId.Value)
                : null;
            if (unit != null && !await CanOwnerAccessUnitAsync(unit, user)) return Forbid();

            Property? prop = null;
            if (unit != null)
            {
                prop = await GMK360.Web.Helpers.PropertyPortfolioHelper.EnsureLinkedPrivatePropertyForUnitAsync(_context, unit, user.Id);
            }
            else if (propertyId.HasValue && propertyId.Value > 0)
            {
                prop = await _context.Properties.FirstOrDefaultAsync(p => p.Id == propertyId.Value && !p.IsDeleted && (p.UserId == user.Id || p.OwnerUserId == user.Id));
            }
            if (prop == null) return NotFound("Mülk bulunamadı.");

            var now = DateTime.Now;
            var startOfMonth = new DateTime(now.Year, now.Month, 1);
            var endOfMonth = startOfMonth.AddMonths(1).AddDays(-1);
            var rentPeriodTag = GMK360.Web.Helpers.PropertyPortfolioHelper.BuildRentPeriodTag(now.Year, now.Month);

            var existing = await _context.PropertyFinancialRecords
                .FirstOrDefaultAsync(r => !r.IsDeleted
                    && r.PropertyId == prop.Id
                    && r.ExpenseCategory == "KiraTahsilat"
                    && (r.Description.Contains(rentPeriodTag) || (r.DueDate >= startOfMonth && r.DueDate <= endOfMonth)));

            if (undo)
            {
                if (existing != null)
                {
                    existing.IsCompleted = false;
                    existing.PaidAmount = 0m;
                    existing.UpdatedAt = DateTime.UtcNow;
                    await _context.SaveChangesAsync();
                }
                TempData["SuccessMessage"] = $"{now:MMMM yyyy} kira tahsilat işareti geri alındı (Bekleyen duruma döndü).";
                return RedirectToAction(nameof(Index));
            }

            decimal collected = amount.HasValue && amount.Value > 0
                ? amount.Value
                : (unit?.ListPrice ?? prop.RentAmount ?? prop.Price);

            var desc = $"{rentPeriodTag} {now:MMMM yyyy} Kira Tahsilatı{(string.IsNullOrWhiteSpace(note) ? "" : " - " + note.Trim())}";
            if (existing != null)
            {
                existing.IsCompleted = true;
                existing.Description = desc;
                existing.TotalAmount = collected;
                existing.PaidAmount = collected;
                existing.DueDate = DateTime.Now;
                existing.UpdatedAt = DateTime.UtcNow;
            }
            else
            {
                _context.PropertyFinancialRecords.Add(new PropertyFinancialRecord
                {
                    PropertyId = prop.Id,
                    ExpenseCategory = "KiraTahsilat",
                    Description = desc,
                    TotalAmount = collected,
                    PaidAmount = collected,
                    DueDate = DateTime.Now,
                    IsCompleted = true,
                    DocumentUrl = "",
                    CreatedAt = DateTime.UtcNow
                });
            }

            await _context.SaveChangesAsync();
            TempData["SuccessMessage"] = $"✅ {now:MMMM yyyy} kirası ({collected:N0} ₺) veritabanına tahsil edildi olarak işlendi.";
            return RedirectToAction(nameof(Index));
        }
    }
}
