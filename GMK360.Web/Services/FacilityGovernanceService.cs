using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using GMK360.Core.Entities;
using GMK360.Core.Entities.Auditing;
using GMK360.Core.Entities.Identity;
using GMK360.Data.Contexts;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace GMK360.Web.Services
{
    public sealed class GovernanceActionResult
    {
        public bool Success { get; set; }
        public bool PendingApproval { get; set; }
        public int? CreatedExpenseId { get; set; }
        public string Message { get; set; } = string.Empty;
    }

    public sealed class DecisionProposalPayload
    {
        public decimal? ProposedDues { get; set; }
        public int? PaymentDay { get; set; }
        public string? TargetName { get; set; }
        public string? TargetEmail { get; set; }
        public string? TargetPhone { get; set; }
        public string? TargetRole { get; set; }
        public string? AdditionalCandidates { get; set; }
        public int? TargetUnitId { get; set; }
        public string? ExemptionMode { get; set; }
        public decimal? ProposedMultiplier { get; set; }
        public decimal? ProposedAdjustment { get; set; }
        public string? DuesNote { get; set; }
        public int? RelatedTicketId { get; set; }
        public decimal? EstimatedBudget { get; set; }
        public string? WorkPlanTitle { get; set; }
    }

    public sealed class ExpenseDistributionPreviewItem
    {
        public int BuildingUnitId { get; set; }
        public string BuildingName { get; set; } = string.Empty;
        public string DoorNumber { get; set; } = string.Empty;
        public string Category { get; set; } = "Daire";
        public string RoomLayout { get; set; } = string.Empty;
        public decimal LandShare { get; set; }
        public double GrossSquareMeters { get; set; }
        public decimal DuesMultiplier { get; set; }
        public decimal ParticipationPercent { get; set; }
        public decimal EffectiveWeight { get; set; }
        public decimal OwnerAmount { get; set; }
        public decimal TenantAmount { get; set; }
        public decimal TotalShareAmount { get; set; }
        public string? OwnerName { get; set; }
        public string? TenantName { get; set; }
        public string StatusNote { get; set; } = string.Empty;
        public bool IsExempt => TotalShareAmount <= 0m;
    }

    public sealed class ExpenseDistributionPreviewResult
    {
        public bool Success { get; set; }
        public string Message { get; set; } = string.Empty;
        public string ScopeLabel { get; set; } = string.Empty;
        public string DistributionRule { get; set; } = "Esit";
        public decimal TotalAmount { get; set; }
        public int ParticipatingUnitCount { get; set; }
        public int ExemptUnitCount { get; set; }
        public List<ExpenseDistributionPreviewItem> Items { get; set; } = new();
    }

    public sealed class ApprovalSignatureItem
    {
        public string UserId { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public DateTime ApprovedAtUtc { get; set; }
    }

    /// <summary>
    /// Dönemsel cari izolasyonu (ResidencyPeriods), kıstelyevm, ikili cari gider dağıtımı,
    /// fiziksel silmesiz Ters Kayıt (Reversal) ve 2 Aza (Multi-Sig) onay akışlarını yönetir.
    /// </summary>
    public class FacilityGovernanceService
    {
        private readonly ApplicationDbContext _context;
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly IWebHostEnvironment _env;

        public FacilityGovernanceService(
            ApplicationDbContext context,
            UserManager<ApplicationUser> userManager,
            IWebHostEnvironment env)
        {
            _context = context;
            _userManager = userManager;
            _env = env;
        }

        public static decimal CalculateProratedAmount(decimal monthlyAmount, DateTime moveDate, bool isLeaving)
        {
            if (monthlyAmount <= 0) return 0m;
            int daysInMonth = DateTime.DaysInMonth(moveDate.Year, moveDate.Month);
            int billableDays = isLeaving ? moveDate.Day : (daysInMonth - moveDate.Day + 1);
            billableDays = Math.Clamp(billableDays, 1, daysInMonth);
            return Math.Round((monthlyAmount / daysInMonth) * billableDays, 2);
        }

        public async Task<int> GetActiveBoardMemberCountAsync(int rootBuildingId)
        {
            return await _context.BuildingManagers.CountAsync(m =>
                m.BuildingId == rootBuildingId
                && m.IsActive
                && m.Role == BuildingManagerRole.BoardMember);
        }

        public async Task<ResidencyPeriod?> EnsureActivePeriodFromUnitAsync(BuildingUnit unit, string roleType)
        {
            var existing = await _context.ResidencyPeriods
                .FirstOrDefaultAsync(rp => rp.BuildingUnitId == unit.Id && rp.RoleType == roleType && rp.Status == "ACTIVE");
            if (existing != null) return existing;

            bool isOwner = string.Equals(roleType, "Owner", StringComparison.OrdinalIgnoreCase);
            string? fullName = isOwner ? unit.OwnerName : unit.TenantName;
            string? phone = isOwner ? unit.OwnerPhone : unit.TenantPhone;
            string? email = isOwner ? unit.OwnerEmail : unit.TenantEmail;
            string? userId = isOwner ? unit.OwnerUserId : unit.TenantUserId;

            if (string.IsNullOrWhiteSpace(fullName) && string.IsNullOrWhiteSpace(userId))
                return null;

            var period = new ResidencyPeriod
            {
                BuildingUnitId = unit.Id,
                ResidentUserId = userId,
                RoleType = isOwner ? "Owner" : "Tenant",
                FullName = string.IsNullOrWhiteSpace(fullName) ? (isOwner ? "Mal Sahibi" : "Kiracı") : fullName.Trim(),
                Phone = phone?.Trim(),
                Email = email?.Trim(),
                Status = "ACTIVE",
                StartDate = DateTime.UtcNow
            };
            _context.ResidencyPeriods.Add(period);
            await _context.SaveChangesAsync();
            return period;
        }

        public Task<ExpenseDistributionPreviewResult> PreviewExpenseDistributionAsync(
            int buildingId,
            decimal totalAmount,
            BuildingExpenseType expenseType,
            string distributionRule = "Esit",
            string expenseItemKey = "Genel",
            ExpenseScopeType scopeType = ExpenseScopeType.Building,
            decimal shopParticipationPercent = 100m,
            decimal? ownerSplitPercent = null)
        {
            return ComputeExpenseDistributionInternalAsync(
                buildingId,
                totalAmount,
                expenseType,
                distributionRule,
                expenseItemKey,
                scopeType,
                shopParticipationPercent,
                ownerSplitPercent);
        }

        private async Task<List<BuildingUnit>> LoadTargetLivingUnitsAsync(int buildingId, ExpenseScopeType scopeType)
        {
            List<int> targetBuildingIds;
            if (scopeType == ExpenseScopeType.HousingComplex)
            {
                var current = await _context.Buildings.AsNoTracking().FirstOrDefaultAsync(b => b.Id == buildingId);
                int rootId = current?.ParentBuildingId ?? buildingId;
                int? complexId = current?.HousingComplexId;
                targetBuildingIds = await _context.Buildings
                    .AsNoTracking()
                    .Where(b => b.Id == rootId
                        || b.ParentBuildingId == rootId
                        || (complexId.HasValue && b.HousingComplexId == complexId.Value && b.ParentBuildingId == null))
                    .Select(b => b.Id)
                    .ToListAsync();
                if (!targetBuildingIds.Any()) targetBuildingIds = new List<int> { buildingId };
            }
            else
            {
                targetBuildingIds = new List<int> { buildingId };
            }

            return await _context.BuildingUnits
                .Include(u => u.Building)
                .Where(u => targetBuildingIds.Contains(u.BuildingId)
                    && u.Category != "OrtakAlan_Blok"
                    && (u.Category == null || !u.Category.StartsWith("OrtakAlan")))
                .OrderBy(u => u.BuildingId)
                .ThenBy(u => u.FloorLevel)
                .ThenBy(u => u.DoorNumber)
                .ToListAsync();
        }

        private async Task<ExpenseDistributionPreviewResult> ComputeExpenseDistributionInternalAsync(
            int buildingId,
            decimal totalAmount,
            BuildingExpenseType expenseType,
            string distributionRule,
            string expenseItemKey,
            ExpenseScopeType scopeType,
            decimal shopParticipationPercent,
            decimal? ownerSplitPercent)
        {
            if (totalAmount <= 0)
            {
                return new ExpenseDistributionPreviewResult { Success = false, Message = "Gider tutarı sıfırdan büyük olmalıdır." };
            }

            var units = await LoadTargetLivingUnitsAsync(buildingId, scopeType);
            if (!units.Any())
            {
                return new ExpenseDistributionPreviewResult { Success = false, Message = "Dağıtılacak aktif daire veya dükkan bulunamadı." };
            }

            string normalizedRule = string.IsNullOrWhiteSpace(distributionRule) ? "Esit" : distributionRule.Trim();
            string normalizedItem = string.IsNullOrWhiteSpace(expenseItemKey) ? "Genel" : expenseItemKey.Trim();
            bool isCapital = expenseType == BuildingExpenseType.CapitalExpenditure;
            decimal clampedShopPct = Math.Max(0m, shopParticipationPercent);

            // Her birim için masraf kalemine bağlı muafiyet / katılım yüzdesi
            var unitFactors = new Dictionary<int, (decimal Factor, string Note)>();
            foreach (var u in units)
            {
                bool isShop = string.Equals(u.Category, "Dukkan", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(u.Category, "Dükkan", StringComparison.OrdinalIgnoreCase);

                decimal factor = 1.00m;
                string note = "Standart Katılım (%100)";

                if (string.Equals(normalizedItem, "Asansor", StringComparison.OrdinalIgnoreCase) && u.IsExemptFromElevator)
                {
                    factor = 0m;
                    note = "Asansör Kaleminden Muaf (%0)";
                }
                else if (string.Equals(normalizedItem, "Merdiven", StringComparison.OrdinalIgnoreCase) && u.IsExemptFromStairwell)
                {
                    factor = 0m;
                    note = "Merdiven/Aydınlatmadan Muaf (%0)";
                }
                else if (string.Equals(normalizedItem, "CopTemizlik", StringComparison.OrdinalIgnoreCase)
                      || string.Equals(normalizedItem, "Temizlik", StringComparison.OrdinalIgnoreCase))
                {
                    if (u.CleaningParticipationPercent != 100m)
                    {
                        factor = Math.Max(0m, u.CleaningParticipationPercent) / 100m;
                        note = factor == 0m
                            ? "Temizlik & Görevli Muaf (%0)"
                            : $"Temizlik & Görevli Katılımı (%{u.CleaningParticipationPercent:0.##})";
                    }
                    else if (isShop && clampedShopPct != 100m)
                    {
                        factor = clampedShopPct / 100m;
                        note = factor == 0m
                            ? "Dükkan Muaf (%0)"
                            : (factor > 1m ? $"Dükkan Yoğun Temizlik Payı (%{clampedShopPct:0.##})" : $"Dükkan İndirimli (%{clampedShopPct:0.##})");
                    }
                }
                else if (isShop && clampedShopPct != 100m)
                {
                    factor = clampedShopPct / 100m;
                    note = factor == 0m
                        ? $"Dükkan Muaf ({normalizedItem} %0)"
                        : (factor > 1m ? $"Dükkan Artışlı Pay (%{clampedShopPct:0.##})" : $"Dükkan İndirimli Pay (%{clampedShopPct:0.##})");
                }

                unitFactors[u.Id] = (factor, note);
            }

            // Sessiz fallback yerine eksik arsa payı / m² kontrolü (sadece muaf olmayan birimlerde)
            var participatingUnits = units.Where(u => unitFactors[u.Id].Factor > 0m).ToList();
            if (!participatingUnits.Any())
            {
                return new ExpenseDistributionPreviewResult
                {
                    Success = false,
                    Message = "Seçilen kural ve muafiyetlere göre katılımcı birim kalmadığı için dağıtım yapılamıyor."
                };
            }

            if (string.Equals(normalizedRule, "ArsaPayi", StringComparison.OrdinalIgnoreCase))
            {
                var missing = participatingUnits.Where(u => u.LandShare <= 0m).Select(u => u.DoorNumber).Take(6).ToList();
                if (missing.Any())
                {
                    return new ExpenseDistributionPreviewResult
                    {
                        Success = false,
                        Message = $"Arsa Payı dağıtımı için önce şu bölümlere Arsa Payı girilmelidir (Sakinler / Daire düzenleden): {string.Join(", ", missing)}"
                    };
                }
            }
            else if (string.Equals(normalizedRule, "Metrekare", StringComparison.OrdinalIgnoreCase))
            {
                var missing = participatingUnits.Where(u => (u.GrossSquareMeters ?? 0) <= 0).Select(u => u.DoorNumber).Take(6).ToList();
                if (missing.Any())
                {
                    return new ExpenseDistributionPreviewResult
                    {
                        Success = false,
                        Message = $"Metrekare dağıtımı için şu bölümlere Brüt m² girilmelidir: {string.Join(", ", missing)}"
                    };
                }
            }

            // Efektif ağırlıklar
            var weights = new Dictionary<int, decimal>();
            foreach (var u in units)
            {
                var (factor, _) = unitFactors[u.Id];
                decimal baseWeight = normalizedRule.ToLowerInvariant() switch
                {
                    "arsapayi" => u.LandShare,
                    "metrekare" => (decimal)(u.GrossSquareMeters ?? 0),
                    "katsayi" => u.DuesMultiplier > 0m ? u.DuesMultiplier : 1.00m,
                    _ => 1.00m
                };
                weights[u.Id] = Math.Max(0m, baseWeight * factor);
            }

            decimal totalWeight = weights.Values.Sum();
            if (totalWeight <= 0m)
            {
                return new ExpenseDistributionPreviewResult { Success = false, Message = "Toplam dağıtım ağırlığı sıfır çıktı." };
            }

            // Kuruş-dengeli (Remainder Allocation) paylaşım
            var exactMap = new Dictionary<int, decimal>();
            var shareMap = new Dictionary<int, decimal>();
            foreach (var u in units)
            {
                decimal w = weights[u.Id];
                decimal exact = w > 0m ? totalAmount * (w / totalWeight) : 0m;
                exactMap[u.Id] = exact;
                shareMap[u.Id] = Math.Round(exact, 2, MidpointRounding.AwayFromZero);
            }

            decimal diff = totalAmount - shareMap.Values.Sum();
            int remainderCents = (int)Math.Round(diff * 100m, 0, MidpointRounding.AwayFromZero);
            if (remainderCents != 0)
            {
                int stepDir = remainderCents > 0 ? 1 : -1;
                var candidates = units
                    .Where(u => weights[u.Id] > 0m)
                    .OrderByDescending(u => stepDir > 0
                        ? (exactMap[u.Id] - shareMap[u.Id])
                        : (shareMap[u.Id] - exactMap[u.Id]))
                    .ThenByDescending(u => weights[u.Id])
                    .ToList();

                int idx = 0;
                while (remainderCents != 0 && candidates.Any())
                {
                    var cand = candidates[idx % candidates.Count];
                    decimal nextVal = shareMap[cand.Id] + (stepDir * 0.01m);
                    if (nextVal >= 0m)
                    {
                        shareMap[cand.Id] = nextVal;
                        remainderCents -= stepDir;
                    }
                    idx++;
                    if (idx > candidates.Count * 10) break;
                }
            }

            decimal? effectiveOwnerPct = ownerSplitPercent.HasValue
                ? Math.Clamp(ownerSplitPercent.Value, 0m, 100m)
                : (isCapital ? 100m : (decimal?)null);

            var previewItems = new List<ExpenseDistributionPreviewItem>();
            foreach (var u in units)
            {
                decimal unitShare = shareMap[u.Id];
                var (factor, baseNote) = unitFactors[u.Id];
                bool hasTenant = !u.IsEmpty && !string.IsNullOrWhiteSpace(u.TenantName);

                decimal ownerAmt = 0m;
                decimal tenantAmt = 0m;
                string payerNote;

                if (unitShare <= 0m)
                {
                    payerNote = baseNote;
                }
                else if (effectiveOwnerPct.HasValue)
                {
                    if (effectiveOwnerPct.Value >= 100m || !hasTenant)
                    {
                        ownerAmt = unitShare;
                        payerNote = effectiveOwnerPct.Value >= 100m && hasTenant
                            ? "Kiracı Muaf → Malik %100"
                            : (!hasTenant ? "Malik (Kiracı Yok)" : baseNote);
                    }
                    else if (effectiveOwnerPct.Value <= 0m)
                    {
                        tenantAmt = unitShare;
                        payerNote = "Kiracı %100";
                    }
                    else
                    {
                        ownerAmt = Math.Round(unitShare * (effectiveOwnerPct.Value / 100m), 2, MidpointRounding.AwayFromZero);
                        tenantAmt = unitShare - ownerAmt;
                        payerNote = $"Karma %{effectiveOwnerPct.Value:0.##} Malik / %{(100m - effectiveOwnerPct.Value):0.##} Kiracı";
                    }
                }
                else
                {
                    if (hasTenant)
                    {
                        tenantAmt = unitShare;
                        payerNote = "Kiracı (İşletme)";
                    }
                    else
                    {
                        ownerAmt = unitShare;
                        payerNote = "Malik (Oturan / Boş)";
                    }
                }

                string combinedNote = unitShare <= 0m || baseNote == "Standart Katılım (%100)"
                    ? payerNote
                    : $"{baseNote} • {payerNote}";

                previewItems.Add(new ExpenseDistributionPreviewItem
                {
                    BuildingUnitId = u.Id,
                    BuildingName = u.Building?.Name ?? "-",
                    DoorNumber = u.DoorNumber,
                    Category = u.Category ?? "Daire",
                    RoomLayout = u.RoomLayout ?? (string.Equals(u.Category, "Dukkan", StringComparison.OrdinalIgnoreCase) ? "Dükkan" : "Daire"),
                    LandShare = u.LandShare,
                    GrossSquareMeters = u.GrossSquareMeters ?? 0,
                    DuesMultiplier = u.DuesMultiplier > 0m ? u.DuesMultiplier : 1.00m,
                    ParticipationPercent = Math.Round(factor * 100m, 2),
                    EffectiveWeight = Math.Round(weights[u.Id], 4),
                    OwnerAmount = ownerAmt,
                    TenantAmount = tenantAmt,
                    TotalShareAmount = unitShare,
                    OwnerName = u.OwnerName,
                    TenantName = u.TenantName,
                    StatusNote = combinedNote
                });
            }

            return new ExpenseDistributionPreviewResult
            {
                Success = true,
                Message = "Dağıtım hesaplaması hazır.",
                ScopeLabel = scopeType == ExpenseScopeType.HousingComplex ? "Tüm Site / Bloklar" : (units.FirstOrDefault()?.Building?.Name ?? "Seçili Blok"),
                DistributionRule = normalizedRule,
                TotalAmount = totalAmount,
                ParticipatingUnitCount = previewItems.Count(x => x.TotalShareAmount > 0m),
                ExemptUnitCount = previewItems.Count(x => x.TotalShareAmount <= 0m),
                Items = previewItems
            };
        }

        private async Task PersistUnitDebtsFromPreviewAsync(
            int buildingId,
            ExpenseScopeType scopeType,
            BuildingExpense expense,
            ExpenseDistributionPreviewResult preview)
        {
            var unitLookup = (await LoadTargetLivingUnitsAsync(buildingId, scopeType)).ToDictionary(u => u.Id);
            foreach (var item in preview.Items.Where(i => i.TotalShareAmount > 0m))
            {
                if (!unitLookup.TryGetValue(item.BuildingUnitId, out var unit)) continue;

                if (item.OwnerAmount > 0m)
                {
                    var ownerPeriod = await EnsureActivePeriodFromUnitAsync(unit, "Owner");
                    _context.UnitDebts.Add(new UnitDebt
                    {
                        BuildingUnitId = unit.Id,
                        BuildingExpenseId = expense.Id,
                        ResidencyPeriodId = ownerPeriod?.Id,
                        PayerRole = "Owner",
                        Amount = item.OwnerAmount,
                        IsPaid = false
                    });
                }

                if (item.TenantAmount > 0m)
                {
                    var tenantPeriod = await EnsureActivePeriodFromUnitAsync(unit, "Tenant");
                    _context.UnitDebts.Add(new UnitDebt
                    {
                        BuildingUnitId = unit.Id,
                        BuildingExpenseId = expense.Id,
                        ResidencyPeriodId = tenantPeriod?.Id,
                        PayerRole = "Tenant",
                        Amount = item.TenantAmount,
                        IsPaid = false
                    });
                }
            }
            await _context.SaveChangesAsync();
        }

        public static string ResolveExpenseGroup(BuildingExpenseType expenseType, string? expenseItemKey, string? explicitGroup = null)
        {
            if (!string.IsNullOrWhiteSpace(explicitGroup))
            {
                return explicitGroup.Trim() switch
                {
                    "Personel" => "Personel",
                    "FaturaAbonelik" => "FaturaAbonelik",
                    "BakimOnarim" => "BakimOnarim",
                    "DemirbasYatirim" => "DemirbasYatirim",
                    "YonetimIdari" => "YonetimIdari",
                    _ => explicitGroup.Trim()
                };
            }

            if (expenseType == BuildingExpenseType.CapitalExpenditure
                || string.Equals(expenseItemKey, "Demirbas", StringComparison.OrdinalIgnoreCase))
            {
                return "DemirbasYatirim";
            }

            return (expenseItemKey ?? "Genel").Trim().ToLowerInvariant() switch
            {
                "personel" => "Personel",
                "isinma" => "FaturaAbonelik",
                "asansor" or "merdiven" or "copTemizlik" or "coptemizlik" => "BakimOnarim",
                _ => "FaturaAbonelik"
            };
        }

        public async Task<GovernanceActionResult> DistributeExpenseAsync(
            int buildingId,
            string description,
            decimal totalAmount,
            BuildingExpenseType expenseType,
            IFormFile? invoiceFile,
            string actorUserId,
            string distributionRule = "Esit",
            string expenseItemKey = "Genel",
            ExpenseScopeType scopeType = ExpenseScopeType.Building,
            decimal shopParticipationPercent = 100m,
            decimal? ownerSplitPercent = null,
            string? expenseGroup = null,
            bool chargeToUnits = true,
            int? bankAccountId = null,
            string? physicalArchiveLocation = null,
            string? linkedSourceType = null,
            int? linkedTaskTicketId = null,
            int? linkedFixedExpenseId = null,
            string? linkedSourceLabel = null)
        {
            if (totalAmount <= 0)
                return new GovernanceActionResult { Success = false, Message = "Gider tutarı sıfırdan büyük olmalıdır." };

            ExpenseDistributionPreviewResult? preview = null;
            if (chargeToUnits)
            {
                preview = await ComputeExpenseDistributionInternalAsync(
                    buildingId,
                    totalAmount,
                    expenseType,
                    distributionRule,
                    expenseItemKey,
                    scopeType,
                    shopParticipationPercent,
                    ownerSplitPercent);

                if (!preview.Success)
                    return new GovernanceActionResult { Success = false, Message = preview.Message };
            }

            string? invoiceUrl = null;
            if (invoiceFile != null && invoiceFile.Length > 0)
            {
                var ext = Path.GetExtension(invoiceFile.FileName)?.ToLowerInvariant() ?? "";
                var allowed = new[] { ".pdf", ".jpg", ".jpeg", ".png", ".webp" };
                if (!allowed.Contains(ext))
                    return new GovernanceActionResult { Success = false, Message = "Fatura belgesi yalnızca PDF veya görsel olabilir." };

                var webRoot = _env.WebRootPath ?? Path.Combine(Directory.GetCurrentDirectory(), "wwwroot");
                var folder = Path.Combine(webRoot, "uploads", "buildings", buildingId.ToString(), "invoices");
                Directory.CreateDirectory(folder);
                var fileName = $"fatura_{buildingId}_{Guid.NewGuid():N}{ext}";
                var fullPath = Path.Combine(folder, fileName);
                using (var stream = new FileStream(fullPath, FileMode.Create))
                {
                    await invoiceFile.CopyToAsync(stream);
                }
                invoiceUrl = $"/uploads/buildings/{buildingId}/invoices/{fileName}";
            }

            bool isCapital = expenseType == BuildingExpenseType.CapitalExpenditure;
            string payerType = ownerSplitPercent.HasValue
                ? (ownerSplitPercent.Value >= 100m ? "Owner" : (ownerSplitPercent.Value <= 0m ? "Tenant" : "Split"))
                : (isCapital ? "Owner" : "Tenant");

            string resolvedGroup = ResolveExpenseGroup(expenseType, expenseItemKey, expenseGroup);

            string resolvedRule = preview?.DistributionRule ?? (string.IsNullOrWhiteSpace(distributionRule) ? "Esit" : distributionRule.Trim());

            var expense = new BuildingExpense
            {
                BuildingId = buildingId,
                ScopeType = scopeType,
                ExpenseType = expenseType,
                ExpenseGroup = resolvedGroup,
                PayerType = payerType,
                ExpenseItemKey = string.IsNullOrWhiteSpace(expenseItemKey) ? "Genel" : expenseItemKey.Trim(),
                DistributionRule = resolvedRule,
                ShopParticipationPercent = Math.Max(0m, shopParticipationPercent),
                OwnerSplitPercent = ownerSplitPercent,
                Description = description.Trim(),
                TotalAmount = totalAmount,
                InvoiceDocumentUrl = invoiceUrl,
                PhysicalArchiveLocation = string.IsNullOrWhiteSpace(physicalArchiveLocation) ? null : physicalArchiveLocation.Trim(),
                LinkedSourceType = string.IsNullOrWhiteSpace(linkedSourceType) ? null : linkedSourceType.Trim(),
                LinkedTaskTicketId = linkedTaskTicketId,
                LinkedFixedExpenseId = linkedFixedExpenseId,
                LinkedSourceLabel = string.IsNullOrWhiteSpace(linkedSourceLabel) ? null : linkedSourceLabel.Trim(),
                Date = DateTime.Now
            };
            _context.BuildingExpenses.Add(expense);

            if (bankAccountId.HasValue)
            {
                var bank = await _context.BankAccounts.FirstOrDefaultAsync(a => a.Id == bankAccountId.Value && a.OwnerId == buildingId);
                if (bank != null) bank.CurrentBalance -= totalAmount;
            }

            await _context.SaveChangesAsync();

            if (chargeToUnits && preview != null)
            {
                await PersistUnitDebtsFromPreviewAsync(buildingId, scopeType, expense, preview);
            }

            WriteAuditLog(actorUserId, "EXPENSE_CREATED", "BuildingExpense", expense.Id.ToString(), new
            {
                buildingId,
                expense.TotalAmount,
                ExpenseType = expense.ExpenseType.ToString(),
                ScopeType = scopeType.ToString(),
                expense.ExpenseGroup,
                expense.ExpenseItemKey,
                expense.DistributionRule,
                expense.ShopParticipationPercent,
                expense.OwnerSplitPercent,
                ChargeToUnits = chargeToUnits,
                Participating = preview?.ParticipatingUnitCount ?? 0,
                Exempt = preview?.ExemptUnitCount ?? 0,
                expense.InvoiceDocumentUrl
            });
            await _context.SaveChangesAsync();

            if (!chargeToUnits)
            {
                return new GovernanceActionResult
                {
                    Success = true,
                    CreatedExpenseId = expense.Id,
                    Message = $"✅ '{description.Trim()}' ({totalAmount:N2} ₺) bina kasasından gider olarak işlendi (dairelere ek borç çıkarılmadı)."
                };
            }

            string exemptInfo = preview!.ExemptUnitCount > 0 ? $" ({preview.ExemptUnitCount} muaf bölüm hariç tutuldu)" : "";
            return new GovernanceActionResult
            {
                Success = true,
                CreatedExpenseId = expense.Id,
                Message = $"'{description.Trim()}' ({totalAmount:N2} ₺) {preview.DistributionRule} kuralıyla {preview.ParticipatingUnitCount} bölüme exact kuruşlu paylaştırıldı{exemptInfo}."
            };
        }

        public static (decimal Amount, string BreakdownNote, bool IsExempt) ComputeUnitEffectiveMonthlyDues(BuildingUnit? u, decimal overrideBaseDues = 0m)
        {
            if (u == null) return (0m, "Tanımsız", false);

            if (u.IsDuesExempt || u.DuesMultiplier <= 0m || (u.FixedMonthlyDues.HasValue && u.FixedMonthlyDues.Value == 0m))
            {
                return (0m, "Aidattan Tam Muaf (0,00 ₺)", true);
            }

            decimal adj = u.DuesAdjustmentAmount;
            string adjText = adj == 0m ? "" : (adj > 0m ? $" + {adj:N0} ₺ fark" : $" - {Math.Abs(adj):N0} ₺ indirim");

            if (u.FixedMonthlyDues.HasValue && u.FixedMonthlyDues.Value > 0m)
            {
                decimal netFixed = Math.Max(0m, Math.Round(u.FixedMonthlyDues.Value + adj, 2, MidpointRounding.AwayFromZero));
                string note = adj == 0m ? "Sabit Özel Aidat" : $"Özel {u.FixedMonthlyDues.Value:N0} ₺{adjText}";
                return (netFixed, note, netFixed <= 0m);
            }

            decimal effectiveBase = overrideBaseDues > 0m ? overrideBaseDues : (u.Building?.DefaultBaseMonthlyDues ?? 0m);
            if (effectiveBase <= 0m)
            {
                return (0m, "Baz Aidat Tanımlı Değil", false);
            }

            decimal mult = u.DuesMultiplier;
            decimal basePart = Math.Round(effectiveBase * mult, 2, MidpointRounding.AwayFromZero);
            decimal netAmt = Math.Max(0m, Math.Round(basePart + adj, 2, MidpointRounding.AwayFromZero));
            string multText = mult == 1.00m
                ? $"Baz {effectiveBase:N0} ₺"
                : (mult > 1.00m
                    ? $"Baz {effectiveBase:N0} ₺ +%{((mult - 1m) * 100m):0.##}"
                    : $"Baz {effectiveBase:N0} ₺ -%{((1m - mult) * 100m):0.##}");
            string reasonSuffix = !string.IsNullOrWhiteSpace(u.DuesRuleNote) && mult != 1.00m
                ? $" ({u.DuesRuleNote})"
                : "";
            return (netAmt, $"{multText}{adjText}{reasonSuffix}", netAmt <= 0m);
        }

        public async Task<ExpenseDistributionPreviewResult> PreviewFixedUnitDuesAsync(
            int buildingId,
            int year,
            int month,
            decimal defaultBaseDues = 0m,
            ExpenseScopeType scopeType = ExpenseScopeType.Building,
            decimal? ownerSplitPercent = null)
        {
            var units = await LoadTargetLivingUnitsAsync(buildingId, scopeType);
            if (!units.Any())
                return new ExpenseDistributionPreviewResult { Success = false, Message = "Aktif bağımsız bölüm bulunamadı." };

            decimal ownerPct = ownerSplitPercent.HasValue ? Math.Clamp(ownerSplitPercent.Value, 0m, 100m) : 0m;
            var items = new List<ExpenseDistributionPreviewItem>();
            decimal grandTotal = 0m;

            foreach (var u in units)
            {
                decimal mult = Math.Max(0m, u.DuesMultiplier);
                var calc = ComputeUnitEffectiveMonthlyDues(u, defaultBaseDues);
                decimal share = calc.Amount;

                bool hasTenant = !u.IsEmpty && !string.IsNullOrWhiteSpace(u.TenantName);
                decimal ownerAmt = 0m;
                decimal tenantAmt = 0m;
                string note;

                if (calc.IsExempt || share <= 0m)
                {
                    note = calc.IsExempt ? calc.BreakdownNote : "Sabit / Baz Aidat = 0 ₺";
                }
                else if (!hasTenant || ownerPct >= 100m)
                {
                    ownerAmt = share;
                    note = (hasTenant && ownerPct >= 100m ? "Kiracı Muaf → Malik %100 • " : "Malik • ") + calc.BreakdownNote;
                }
                else if (ownerPct <= 0m)
                {
                    tenantAmt = share;
                    note = "Kiracı • " + calc.BreakdownNote;
                }
                else
                {
                    ownerAmt = Math.Round(share * (ownerPct / 100m), 2, MidpointRounding.AwayFromZero);
                    tenantAmt = share - ownerAmt;
                    note = $"%{ownerPct:0.##} Malik / %{(100m - ownerPct):0.##} Kiracı • {calc.BreakdownNote}";
                }

                grandTotal += share;
                items.Add(new ExpenseDistributionPreviewItem
                {
                    BuildingUnitId = u.Id,
                    BuildingName = u.Building?.Name ?? "-",
                    DoorNumber = u.DoorNumber,
                    Category = u.Category ?? "Daire",
                    RoomLayout = u.RoomLayout ?? "Daire",
                    LandShare = u.LandShare,
                    GrossSquareMeters = u.GrossSquareMeters ?? 0,
                    DuesMultiplier = mult,
                    ParticipationPercent = share > 0m ? 100m : 0m,
                    EffectiveWeight = mult,
                    OwnerAmount = ownerAmt,
                    TenantAmount = tenantAmt,
                    TotalShareAmount = share,
                    OwnerName = u.OwnerName,
                    TenantName = u.TenantName,
                    StatusNote = note
                });
            }

            if (grandTotal <= 0m)
            {
                return new ExpenseDistributionPreviewResult
                {
                    Success = false,
                    Message = "Toplam aidat 0 ₺ çıktı. Bölümlere Sabit Aylık Aidat tanımlayın veya Baz Aidat Tutarı girin."
                };
            }

            return new ExpenseDistributionPreviewResult
            {
                Success = true,
                Message = $"{year}-{month:00} aylık sabit aidat önizlemesi hazır.",
                ScopeLabel = scopeType == ExpenseScopeType.HousingComplex ? "Tüm Site / Bloklar" : (units.FirstOrDefault()?.Building?.Name ?? "Seçili Blok"),
                DistributionRule = "SabitAidat_Katsayi",
                TotalAmount = grandTotal,
                ParticipatingUnitCount = items.Count(i => i.TotalShareAmount > 0m),
                ExemptUnitCount = items.Count(i => i.TotalShareAmount <= 0m),
                Items = items
            };
        }

        public async Task<GovernanceActionResult> DistributeFixedUnitDuesAsync(
            int buildingId,
            int year,
            int month,
            decimal defaultBaseDues,
            ExpenseScopeType scopeType,
            decimal? ownerSplitPercent,
            string actorUserId,
            string? customDescription = null)
        {
            var preview = await PreviewFixedUnitDuesAsync(buildingId, year, month, defaultBaseDues, scopeType, ownerSplitPercent);
            if (!preview.Success)
                return new GovernanceActionResult { Success = false, Message = preview.Message };

            string desc = string.IsNullOrWhiteSpace(customDescription)
                ? $"{year}-{month:00} Aylık Aidat Tahakkuku"
                : customDescription.Trim();

            var expense = new BuildingExpense
            {
                BuildingId = buildingId,
                ScopeType = scopeType,
                ExpenseType = ownerSplitPercent.HasValue && ownerSplitPercent.Value >= 100m
                    ? BuildingExpenseType.CapitalExpenditure
                    : BuildingExpenseType.Operational,
                PayerType = ownerSplitPercent.HasValue && ownerSplitPercent.Value >= 100m ? "Owner" : "Tenant",
                ExpenseItemKey = "AidatTahakkuku",
                DistributionRule = "Katsayi",
                ShopParticipationPercent = 100m,
                OwnerSplitPercent = ownerSplitPercent,
                Description = desc,
                TotalAmount = preview.TotalAmount,
                Date = DateTime.Now
            };
            _context.BuildingExpenses.Add(expense);
            await _context.SaveChangesAsync();

            await PersistUnitDebtsFromPreviewAsync(buildingId, scopeType, expense, preview);

            WriteAuditLog(actorUserId, "MONTHLY_DUES_POSTED", "BuildingExpense", expense.Id.ToString(), new
            {
                buildingId,
                year,
                month,
                expense.TotalAmount,
                Participating = preview.ParticipatingUnitCount
            });
            await _context.SaveChangesAsync();

            return new GovernanceActionResult
            {
                Success = true,
                CreatedExpenseId = expense.Id,
                Message = $"✅ {desc} başarıyla {preview.ParticipatingUnitCount} bölüme borçlandırıldı (Toplam: {preview.TotalAmount:N2} ₺)."
            };
        }

        public async Task<GovernanceActionResult> TransferResidencyAsync(
            int unitId,
            string roleType,
            string? newFullName,
            string? newPhone,
            string? newEmail,
            DateTime transferDate,
            decimal? monthlyDuesForProration,
            string actorUserId)
        {
            var unit = await _context.BuildingUnits.Include(u => u.Building).FirstOrDefaultAsync(u => u.Id == unitId);
            if (unit == null)
                return new GovernanceActionResult { Success = false, Message = "Bağımsız bölüm bulunamadı." };

            bool isOwner = string.Equals(roleType, "Owner", StringComparison.OrdinalIgnoreCase);
            string normalizedRole = isOwner ? "Owner" : "Tenant";
            int rootBuildingId = unit.Building?.ParentBuildingId ?? unit.BuildingId;

            await using var tx = await _context.Database.BeginTransactionAsync();

            var activePeriod = await EnsureActivePeriodFromUnitAsync(unit, normalizedRole);
            decimal unpaidTotal = 0m;
            bool openedDebtApproval = false;

            if (activePeriod != null)
            {
                var periodUnpaidDebts = await _context.UnitDebts
                    .Where(d => d.BuildingUnitId == unitId && !d.IsPaid && !d.IsArchived && d.Amount > 0
                        && (d.ResidencyPeriodId == activePeriod.Id || (d.ResidencyPeriodId == null && d.PayerRole == normalizedRole)))
                    .ToListAsync();

                foreach (var d in periodUnpaidDebts)
                {
                    if (!d.ResidencyPeriodId.HasValue) d.ResidencyPeriodId = activePeriod.Id;
                }
                unpaidTotal = periodUnpaidDebts.Sum(d => d.Amount);

                // Kıstelyevm hesabı (yalnız aylık işletme aidatı verildiyse bilgilendirme/ek borç)
                decimal proratedAmount = 0m;
                if (!isOwner && monthlyDuesForProration.HasValue && monthlyDuesForProration.Value > 0)
                {
                    proratedAmount = CalculateProratedAmount(monthlyDuesForProration.Value, transferDate, isLeaving: true);
                }

                activePeriod.Status = "ARCHIVED";
                activePeriod.EndDate = transferDate;
                activePeriod.ArchivedAt = DateTime.UtcNow;
                activePeriod.ArchivedByUserId = actorUserId;
                activePeriod.ArchiveNote = unpaidTotal > 0
                    ? $"Devir sırasında {unpaidTotal:N2} TL ödenmemiş borç eski dönemde donduruldu." + (proratedAmount > 0 ? $" Kıstelyevm hesabı: {proratedAmount:N2} TL." : "")
                    : (proratedAmount > 0 ? $"Temiz devir. Kıstelyevm son ay payı: {proratedAmount:N2} TL." : "Borçsuz temiz devir.");

                if (!string.IsNullOrEmpty(activePeriod.ResidentUserId))
                {
                    bool stillActiveElsewhere = await _context.ResidencyPeriods
                        .AnyAsync(rp => rp.ResidentUserId == activePeriod.ResidentUserId && rp.Status == "ACTIVE" && rp.Id != activePeriod.Id);
                    if (!stillActiveElsewhere)
                    {
                        var oldUser = await _userManager.FindByIdAsync(activePeriod.ResidentUserId);
                        if (oldUser != null) await _userManager.UpdateSecurityStampAsync(oldUser);
                    }
                }

                if (unpaidTotal > 0 && await GetActiveBoardMemberCountAsync(rootBuildingId) >= 2)
                {
                    openedDebtApproval = true;
                    _context.ApprovalRequests.Add(new ApprovalRequest
                    {
                        BuildingId = rootBuildingId,
                        RequestedByUserId = actorUserId,
                        RequestType = "DEBT_TRANSFER",
                        TargetEntityName = "ResidencyPeriod",
                        TargetEntityId = activePeriod.Id,
                        PayloadJson = JsonSerializer.Serialize(new { unitId, unit.DoorNumber, RoleType = normalizedRole, UnpaidFrozenAmount = unpaidTotal }),
                        Reason = $"Daire {unit.DoorNumber} ({normalizedRole}) devrinde {unpaidTotal:N2} TL ödenmemiş borç donduruldu.",
                        Status = "PENDING",
                        RequiredApprovals = 2
                    });
                }
            }

            ApplicationUser? linkedNewUser = null;
            if (!string.IsNullOrWhiteSpace(newEmail))
            {
                linkedNewUser = await _userManager.FindByEmailAsync(newEmail.Trim());
            }

            ResidencyPeriod? newPeriod = null;
            if (!string.IsNullOrWhiteSpace(newFullName))
            {
                newPeriod = new ResidencyPeriod
                {
                    BuildingUnitId = unitId,
                    ResidentUserId = linkedNewUser?.Id,
                    RoleType = normalizedRole,
                    FullName = newFullName.Trim(),
                    Phone = newPhone?.Trim(),
                    Email = newEmail?.Trim(),
                    Status = "ACTIVE",
                    StartDate = transferDate
                };
                _context.ResidencyPeriods.Add(newPeriod);
            }

            // BuildingUnit aktif görünümünü güncelle (Yeni sakin 0,00 TL bakiye ile başlar)
            if (isOwner)
            {
                unit.OwnerName = newFullName?.Trim();
                unit.OwnerPhone = newPhone?.Trim();
                unit.OwnerEmail = newEmail?.Trim();
                unit.OwnerUserId = linkedNewUser?.Id;
            }
            else
            {
                unit.TenantName = newFullName?.Trim();
                unit.TenantPhone = newPhone?.Trim();
                unit.TenantEmail = newEmail?.Trim();
                unit.TenantUserId = linkedNewUser?.Id;
                unit.IsEmpty = string.IsNullOrWhiteSpace(newFullName);
            }

            WriteAuditLog(actorUserId, "RESIDENCY_TRANSFER", "BuildingUnit", unitId.ToString(), new
            {
                Role = normalizedRole,
                ArchivedPeriodId = activePeriod?.Id,
                UnpaidFrozenAmount = unpaidTotal,
                NewResidentName = newFullName,
                TransferDate = transferDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            });

            await _context.SaveChangesAsync();
            await tx.CommitAsync();

            var msg = newPeriod != null
                ? $"Daire {unit.DoorNumber} devri tamamlandı. Yeni { (isOwner ? "mal sahibi" : "kiracı") } 0,00 TL bakiye ile açıldı."
                : $"Daire {unit.DoorNumber} eski kaydı arşivlendi.";
            if (unpaidTotal > 0)
            {
                msg += openedDebtApproval
                    ? $" Önceki döneme ait {unpaidTotal:N2} TL borç eski caride dondurulup 2 Aza onayına sunuldu."
                    : $" Önceki döneme ait {unpaidTotal:N2} TL borç eski dönemde donduruldu.";
            }

            return new GovernanceActionResult { Success = true, PendingApproval = openedDebtApproval, Message = msg };
        }

        public async Task<GovernanceActionResult> RequestOrExecuteExpenseReversalAsync(int expenseId, string reason, string actorUserId)
        {
            var expense = await _context.BuildingExpenses.FirstOrDefaultAsync(e => e.Id == expenseId);
            if (expense == null)
                return new GovernanceActionResult { Success = false, Message = "Gider kaydı bulunamadı." };
            if (expense.IsArchived || expense.TotalAmount < 0 || expense.ReversalOfExpenseId.HasValue)
                return new GovernanceActionResult { Success = false, Message = "Bu kayıt zaten ters kayıtla iptal edilmiş." };
            if (!expense.BuildingId.HasValue)
                return new GovernanceActionResult { Success = false, Message = "Bina referansı eksik." };

            var building = await _context.Buildings.AsNoTracking().FirstOrDefaultAsync(b => b.Id == expense.BuildingId.Value);
            int rootId = building?.ParentBuildingId ?? expense.BuildingId.Value;

            bool alreadyPending = await _context.ApprovalRequests.AnyAsync(a =>
                a.BuildingId == rootId && a.RequestType == "REVERSE_EXPENSE" && a.TargetEntityId == expenseId && a.Status == "PENDING");
            if (alreadyPending)
                return new GovernanceActionResult { Success = false, Message = "Bu fatura için zaten Aza onayı bekleyen bir iptal talebi var." };

            int boardCount = await GetActiveBoardMemberCountAsync(rootId);
            if (boardCount >= 2)
            {
                _context.ApprovalRequests.Add(new ApprovalRequest
                {
                    BuildingId = rootId,
                    RequestedByUserId = actorUserId,
                    RequestType = "REVERSE_EXPENSE",
                    TargetEntityName = "BuildingExpense",
                    TargetEntityId = expenseId,
                    PayloadJson = JsonSerializer.Serialize(new { expense.Description, expense.TotalAmount }),
                    Reason = string.IsNullOrWhiteSpace(reason) ? "Hatalı gider kaydı ters kaydı" : reason.Trim(),
                    Status = "PENDING",
                    RequiredApprovals = 2
                });
                await _context.SaveChangesAsync();
                return new GovernanceActionResult
                {
                    Success = true,
                    PendingApproval = true,
                    Message = "Fiziksel silme yerine Ters Kayıt talebi açıldı. 2 Aza onayladığında otomatik işlenecektir."
                };
            }

            await ExecuteExpenseReversalInternalAsync(expense, reason, actorUserId);
            return new GovernanceActionResult
            {
                Success = true,
                Message = "Fiziksel silme yapılmadan eksi (-) tutarlı Ters Kayıt oluşturuldu ve denetim izine işlendi."
            };
        }

        public sealed class ManagerTransferPayload
        {
            public string NewManagerEmail { get; set; } = string.Empty;
            public string? NewManagerFullName { get; set; }
            public string? NewManagerPhone { get; set; }
            public string? NewManagerTcNo { get; set; }
            public string HandoverPin { get; set; } = string.Empty;
            public int? HousingComplexId { get; set; }
        }

        public async Task<GovernanceActionResult> InitiateManagerTransferRequestAsync(
            int buildingId,
            string actorUserId,
            string newManagerEmail,
            string? newManagerFullName,
            string? newManagerPhone,
            string? newManagerTcNo,
            string? reason)
        {
            var building = await _context.Buildings.Include(b => b.HousingComplex).FirstOrDefaultAsync(b => b.Id == buildingId);
            if (building == null)
                return new GovernanceActionResult { Success = false, Message = "Bina / site bulunamadı." };

            int rootId = building.ParentBuildingId ?? building.Id;
            if (string.IsNullOrWhiteSpace(newManagerEmail))
                return new GovernanceActionResult { Success = false, Message = "Yeni yöneticinin e-posta adresi zorunludur." };

            bool alreadyPending = await _context.ApprovalRequests.AnyAsync(a =>
                a.BuildingId == rootId && a.RequestType == "MANAGER_TRANSFER" && a.Status == "PENDING");
            if (alreadyPending)
                return new GovernanceActionResult { Success = false, Message = "Bu site için zaten kurul/PIN onayı bekleyen bir yönetici devri talebi var." };

            var relatedRootIds = building.HousingComplexId.HasValue
                ? await _context.Buildings.Where(b => b.HousingComplexId == building.HousingComplexId && b.ParentBuildingId == null).Select(b => b.Id).ToListAsync()
                : new List<int> { rootId };
            if (!relatedRootIds.Contains(rootId)) relatedRootIds.Add(rootId);

            int boardAndAuditorCount = await _context.BuildingManagers
                .Where(m => relatedRootIds.Contains(m.BuildingId) && m.IsActive
                    && (m.Role == BuildingManagerRole.BoardMember || m.Role == BuildingManagerRole.Auditor))
                .Select(m => m.UserId)
                .Distinct()
                .CountAsync();

            if (boardAndAuditorCount <= 0)
            {
                return new GovernanceActionResult
                {
                    Success = false,
                    Message = "Kurul onayı ile devir için sitede en az 1 aktif Aza veya Denetçi tanımlı olmalıdır."
                };
            }

            string handoverPin = Random.Shared.Next(100000, 999999).ToString();
            int requiredApprovals = Math.Min(2, boardAndAuditorCount);

            var payload = new ManagerTransferPayload
            {
                NewManagerEmail = newManagerEmail.Trim().ToLowerInvariant(),
                NewManagerFullName = newManagerFullName?.Trim(),
                NewManagerPhone = newManagerPhone?.Trim(),
                NewManagerTcNo = GMK360.Web.Helpers.TcknHelper.Normalize(newManagerTcNo),
                HandoverPin = handoverPin,
                HousingComplexId = building.HousingComplexId
            };

            string siteName = building.HousingComplex?.Name ?? building.Name;
            _context.ApprovalRequests.Add(new ApprovalRequest
            {
                BuildingId = rootId,
                RequestedByUserId = actorUserId,
                RequestType = "MANAGER_TRANSFER",
                TargetEntityName = building.HousingComplexId.HasValue ? "HousingComplex" : "Building",
                TargetEntityId = building.HousingComplexId ?? rootId,
                PayloadJson = JsonSerializer.Serialize(payload),
                Reason = string.IsNullOrWhiteSpace(reason)
                    ? $"{siteName} yönetici devri → {payload.NewManagerEmail}"
                    : $"{reason.Trim()} (Yeni Yönetici: {payload.NewManagerEmail})",
                Status = "PENDING",
                RequiredApprovals = requiredApprovals
            });

            await _context.SaveChangesAsync();
            return new GovernanceActionResult
            {
                Success = true,
                PendingApproval = true,
                Message = $"Yönetici devir talebi oluşturuldu! Onay verecek {requiredApprovals} kurul üyesine şu 6 haneli Devir Onay PIN kodunu iletin: {handoverPin}"
            };
        }

        public async Task<GovernanceActionResult> SubmitApprovalDecisionAsync(int requestId, string approverUserId, string approverEmail, bool approve, bool isAdmin, string? confirmationPin = null)
        {
            var req = await _context.ApprovalRequests.FirstOrDefaultAsync(r => r.Id == requestId);
            if (req == null)
                return new GovernanceActionResult { Success = false, Message = "Onay talebi bulunamadı." };
            if (req.Status != "PENDING")
                return new GovernanceActionResult { Success = false, Message = "Bu talep zaten sonuçlanmış." };

            bool allowAuditor = req.RequestType == "MANAGER_TRANSFER";
            bool isBoardOrAdmin = isAdmin || await _context.BuildingManagers.AnyAsync(m =>
                m.BuildingId == req.BuildingId && m.UserId == approverUserId && m.IsActive
                && (m.Role == BuildingManagerRole.BoardMember || (allowAuditor && m.Role == BuildingManagerRole.Auditor)));
            if (!isBoardOrAdmin)
                return new GovernanceActionResult { Success = false, Message = allowAuditor ? "Bu işlem için aktif Aza veya Denetçi yetkisi gerekir." : "Bu işlem için aktif Aza (Yönetim Kurulu Üyesi) yetkisi gerekir." };

            if (!approve)
            {
                req.Status = "REJECTED";
                req.ExecutedAt = DateTime.UtcNow;
                WriteAuditLog(approverUserId, "APPROVAL_REJECTED", "ApprovalRequest", req.Id.ToString(), new { req.RequestType, req.TargetEntityId });
                await _context.SaveChangesAsync();
                return new GovernanceActionResult { Success = true, Message = "Talep reddedildi." };
            }

            if (req.RequestType == "MANAGER_TRANSFER")
            {
                var payload = JsonSerializer.Deserialize<ManagerTransferPayload>(req.PayloadJson ?? "{}");
                if (payload == null || string.IsNullOrWhiteSpace(payload.HandoverPin) || !string.Equals(confirmationPin?.Trim(), payload.HandoverPin, StringComparison.Ordinal))
                {
                    return new GovernanceActionResult { Success = false, Message = "Geçersiz Onay PIN kodu. Devir işlemini onaylamak için 6 haneli kurul PIN kodunu doğru giriniz." };
                }
            }

            var sigs = JsonSerializer.Deserialize<List<ApprovalSignatureItem>>(req.ApprovedByJson) ?? new List<ApprovalSignatureItem>();
            if (sigs.Any(s => s.UserId == approverUserId))
                return new GovernanceActionResult { Success = false, Message = "Bu talep için zaten onay verdiniz." };

            sigs.Add(new ApprovalSignatureItem { UserId = approverUserId, Email = approverEmail, ApprovedAtUtc = DateTime.UtcNow });
            req.ApprovedByJson = JsonSerializer.Serialize(sigs);
            req.ApprovalCount = sigs.Count;

            string? extraMsg = null;
            if (req.ApprovalCount >= req.RequiredApprovals)
            {
                if (req.RequestType == "REVERSE_EXPENSE")
                {
                    var expense = await _context.BuildingExpenses.FirstOrDefaultAsync(e => e.Id == req.TargetEntityId);
                    if (expense != null && !expense.IsArchived)
                    {
                        await ExecuteExpenseReversalInternalAsync(expense, req.Reason, approverUserId);
                    }
                }
                else if (req.RequestType == "MANAGER_TRANSFER")
                {
                    extraMsg = await ExecuteManagerTransferInternalAsync(req, approverUserId);
                }
                req.Status = "EXECUTED";
                req.ExecutedAt = DateTime.UtcNow;
            }

            WriteAuditLog(approverUserId, "APPROVAL_SIGNED", "ApprovalRequest", req.Id.ToString(), new { req.ApprovalCount, req.RequiredApprovals, req.Status });
            await _context.SaveChangesAsync();

            return new GovernanceActionResult
            {
                Success = true,
                PendingApproval = req.Status == "PENDING",
                Message = req.Status == "EXECUTED"
                    ? (extraMsg ?? "Gerekli Aza onayları tamamlandı ve işlem yürütüldü.")
                    : $"Onayınız kaydedildi ({req.ApprovalCount}/{req.RequiredApprovals})."
            };
        }

        private async Task<string> ExecuteManagerTransferInternalAsync(ApprovalRequest req, string actorUserId)
        {
            var payload = JsonSerializer.Deserialize<ManagerTransferPayload>(req.PayloadJson ?? "{}");
            if (payload == null || string.IsNullOrWhiteSpace(payload.NewManagerEmail))
                return "Yeni yönetici e-posta bilgisi bulunamadı.";

            var email = payload.NewManagerEmail.Trim();
            var newUser = await _userManager.FindByEmailAsync(email);
            if (newUser == null)
            {
                var names = (payload.NewManagerFullName ?? "Site Yöneticisi").Trim().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
                newUser = new ApplicationUser
                {
                    UserName = email,
                    Email = email,
                    EmailConfirmed = true,
                    FirstName = names.Length > 0 ? names[0] : "Site",
                    LastName = names.Length > 1 ? names[1] : "Yöneticisi",
                    PhoneNumber = payload.NewManagerPhone,
                    TcIdentityNo = GMK360.Web.Helpers.TcknHelper.IsValidTcIdentity(payload.NewManagerTcNo) ? payload.NewManagerTcNo : null,
                    UserType = UserType.Corporate,
                    ActiveModules = "facility",
                    ActivationToken = Guid.NewGuid().ToString("N")
                };
                var createRes = await _userManager.CreateAsync(newUser, $"Gmk!{Guid.NewGuid():N}".Substring(0, 14));
                if (!createRes.Succeeded)
                    return "Yeni yönetici hesabı oluşturulamadı: " + string.Join(", ", createRes.Errors.Select(e => e.Description));
            }
            else
            {
                if (!GMK360.Web.Helpers.TcknHelper.IsValidTcIdentity(newUser.TcIdentityNo) && GMK360.Web.Helpers.TcknHelper.IsValidTcIdentity(payload.NewManagerTcNo))
                {
                    newUser.TcIdentityNo = payload.NewManagerTcNo;
                }
                var mods = (newUser.ActiveModules ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
                if (!mods.Contains("facility", StringComparer.OrdinalIgnoreCase))
                {
                    mods.Add("facility");
                    newUser.ActiveModules = string.Join(",", mods);
                }
                await _userManager.UpdateAsync(newUser);
            }

            if (!await _userManager.IsInRoleAsync(newUser, "BinaYoneticisi"))
            {
                await _userManager.AddToRoleAsync(newUser, "BinaYoneticisi");
            }

            var rootBuilding = await _context.Buildings.FirstOrDefaultAsync(b => b.Id == req.BuildingId);
            var complexId = payload.HousingComplexId ?? rootBuilding?.HousingComplexId;
            var scopeBuildings = await _context.Buildings
                .Where(b => b.Id == req.BuildingId || b.ParentBuildingId == req.BuildingId || (complexId.HasValue && b.HousingComplexId == complexId.Value))
                .ToListAsync();
            var scopeIds = scopeBuildings.Select(b => b.Id).ToList();

            var oldHeadManagers = await _context.BuildingManagers
                .Where(m => scopeIds.Contains(m.BuildingId) && m.IsActive && m.Role == BuildingManagerRole.HeadManager)
                .ToListAsync();
            var oldManagerIds = oldHeadManagers.Select(m => m.UserId).Distinct().ToList();

            foreach (var oldMgr in oldHeadManagers)
            {
                oldMgr.IsActive = false;
                oldMgr.UpdatedAt = DateTime.UtcNow;
            }

            foreach (var b in scopeBuildings)
            {
                b.ManagerUserId = newUser.Id;
                if (b.ParentBuildingId == null)
                {
                    _context.BuildingManagers.Add(new BuildingManager
                    {
                        BuildingId = b.Id,
                        UserId = newUser.Id,
                        Role = BuildingManagerRole.HeadManager,
                        IsActive = true,
                        CreatedAt = DateTime.UtcNow
                    });
                }
            }
            await _context.SaveChangesAsync();

            // Eski yöneticinin kişisel hesabına ve kendi dairesine DOKUNULMAZ; yalnızca başka sitede yöneticiliği kalmadıysa 'facility' modülü temizlenir
            foreach (var oldUid in oldManagerIds.Where(id => id != newUser.Id))
            {
                bool stillManagesElsewhere = await _context.BuildingManagers
                    .AnyAsync(m => m.UserId == oldUid && m.IsActive && m.Role == BuildingManagerRole.HeadManager);
                if (!stillManagesElsewhere)
                {
                    var oldUser = await _userManager.FindByIdAsync(oldUid);
                    if (oldUser != null && !string.IsNullOrWhiteSpace(oldUser.ActiveModules))
                    {
                        var remainingMods = oldUser.ActiveModules
                            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                            .Where(x => !x.Equals("facility", StringComparison.OrdinalIgnoreCase))
                            .ToArray();
                        oldUser.ActiveModules = string.Join(",", remainingMods);
                        await _userManager.UpdateAsync(oldUser);
                    }
                }
            }

            WriteAuditLog(actorUserId, "HEAD_MANAGER_PIN_HANDOVER", req.TargetEntityName, req.TargetEntityId.ToString(), new
            {
                PreviousManagers = oldManagerIds,
                NewHeadManagerUserId = newUser.Id,
                NewHeadManagerEmail = newUser.Email
            });
            await _context.SaveChangesAsync();

            return !string.IsNullOrWhiteSpace(newUser.ActivationToken)
                ? $"Kurul PIN onayı tamamlandı! Eski yöneticinin yetkisi kapatıldı. Yeni yönetici ({newUser.Email}) aktivasyon linki: /Account/ActivateResident?token={newUser.ActivationToken}"
                : $"Kurul PIN onayı tamamlandı! Eski yöneticinin site yetkisi kapatıldı (kişisel hesabı korundu) ve yönetim {newUser.Email} hesabına devredildi.";
        }

        private async Task ExecuteExpenseReversalInternalAsync(BuildingExpense original, string reason, string actorUserId)
        {
            await using var tx = await _context.Database.BeginTransactionAsync();

            original.IsArchived = true;
            original.ArchivedAt = DateTime.UtcNow;
            original.ArchivedByUserId = actorUserId;

            var reversal = new BuildingExpense
            {
                BuildingId = original.BuildingId,
                HousingComplexId = original.HousingComplexId,
                ScopeType = original.ScopeType,
                ExpenseCategoryId = original.ExpenseCategoryId,
                ExpenseType = original.ExpenseType,
                PayerType = original.PayerType,
                Description = $"[TERS KAYIT / İPTAL] {original.Description} ({reason})",
                TotalAmount = -original.TotalAmount,
                Date = DateTime.Now,
                IsArchived = true,
                ArchivedAt = DateTime.UtcNow,
                ArchivedByUserId = actorUserId,
                ReversalOfExpenseId = original.Id
            };
            _context.BuildingExpenses.Add(reversal);
            await _context.SaveChangesAsync();

            var origDebts = await _context.UnitDebts.Where(d => d.BuildingExpenseId == original.Id && !d.IsArchived).ToListAsync();
            foreach (var d in origDebts)
            {
                d.IsArchived = true;
                _context.UnitDebts.Add(new UnitDebt
                {
                    BuildingUnitId = d.BuildingUnitId,
                    BuildingExpenseId = reversal.Id,
                    ResidencyPeriodId = d.ResidencyPeriodId,
                    PayerRole = d.PayerRole,
                    Amount = -d.Amount,
                    IsPaid = d.IsPaid,
                    PaymentDate = d.IsPaid ? DateTime.Now : null,
                    PaidBy = d.IsPaid ? "Ters Kayıt İadesi" : string.Empty,
                    IsArchived = true,
                    ReversalOfDebtId = d.Id
                });
            }

            WriteAuditLog(actorUserId, "EXPENSE_REVERSAL", "BuildingExpense", original.Id.ToString(), new
            {
                OriginalId = original.Id,
                ReversalId = reversal.Id,
                Amount = reversal.TotalAmount,
                Reason = reason
            });

            await _context.SaveChangesAsync();
            await tx.CommitAsync();
        }

        public async Task<(bool Executed, string? Message)> TryExecuteDecisionOnQuorumAsync(
            int meetingId,
            string actorUserId,
            FacilityTaskDispatchService? taskDispatch = null,
            bool forceOverrideAutoFlag = false)
        {
            var meeting = await _context.SystemMeetings
                .Include(m => m.Decisions)
                .Include(m => m.Votes)
                .FirstOrDefaultAsync(m => m.Id == meetingId && m.ContextType == "Building" && !m.IsDeleted);

            if (meeting == null) return (false, null);
            if (meeting.IsExecuted) return (false, meeting.ExecutionSummary);
            if (!meeting.AutoExecuteOnQuorum && !forceOverrideAutoFlag) return (false, null);

            var building = await _context.Buildings
                .FirstOrDefaultAsync(b => b.Id == meeting.ContextId);
            if (building == null) return (false, null);

            List<Building> scopeBuildings;
            if (meeting.IsSiteWide && building.HousingComplexId.HasValue)
            {
                scopeBuildings = await _context.Buildings
                    .Where(b => b.HousingComplexId == building.HousingComplexId && b.ParentBuildingId == null)
                    .ToListAsync();
            }
            else
            {
                scopeBuildings = new List<Building> { building };
            }

            if (!scopeBuildings.Any()) scopeBuildings = new List<Building> { building };
            var scopeIds = scopeBuildings.Select(b => b.Id).ToList();

            var eligibleUnits = await _context.BuildingUnits
                .AsNoTracking()
                .Where(u => scopeIds.Contains(u.BuildingId) && !(u.Category ?? "").StartsWith("OrtakAlan"))
                .ToListAsync();

            var quorum = GMK360.Web.Helpers.KmkQuorumHelper.Compute(eligibleUnits, meeting.Votes, meeting.QuorumType);
            if (!quorum.IsQuorumMet)
            {
                return (false, null);
            }

            DecisionProposalPayload? payload = null;
            if (!string.IsNullOrWhiteSpace(meeting.ProposedPayloadJson))
            {
                try
                {
                    payload = JsonSerializer.Deserialize<DecisionProposalPayload>(meeting.ProposedPayloadJson);
                }
                catch
                {
                    payload = null;
                }
            }

            var category = string.IsNullOrWhiteSpace(meeting.DecisionCategory) ? "General" : meeting.DecisionCategory.Trim();
            string summary;

            if (string.Equals(category, "DuesUpdate", StringComparison.OrdinalIgnoreCase))
            {
                if (payload?.ProposedDues == null || payload.ProposedDues.Value < 0m)
                {
                    return (false, "Aidat belirleme kararı için geçerli tutar teklifi bulunamadı.");
                }

                decimal appliedDues = Math.Round(payload.ProposedDues.Value, 2);
                int? appliedDay = payload.PaymentDay.HasValue ? Math.Clamp(payload.PaymentDay.Value, 1, 31) : null;
                foreach (var b in scopeBuildings)
                {
                    b.DefaultBaseMonthlyDues = appliedDues;
                    if (appliedDay.HasValue) b.DuesPaymentDay = appliedDay.Value;
                }

                summary = appliedDay.HasValue
                    ? $"Baz aidat KMK çoğunluğuyla {appliedDues:N2} ₺ (Ödeme günü: her ayın {appliedDay.Value}. günü) olarak {scopeBuildings.Count} yapı için yürürlüğe alındı. Dayanak: Karar #{meeting.DecisionNumber}"
                    : $"Baz aidat KMK çoğunluğuyla {appliedDues:N2} ₺ olarak {scopeBuildings.Count} yapı için yürürlüğe alındı. Dayanak: Karar #{meeting.DecisionNumber}";
            }
            else if (string.Equals(category, "AppointManager", StringComparison.OrdinalIgnoreCase))
            {
                var targetUser = await ResolveOrProvisionDecisionTargetUserAsync(payload, actorUserId, taskDispatch);
                if (targetUser == null)
                {
                    return (false, "Yeni yönetici ataması için geçerli e-posta veya 10 haneli telefon bilgisi bulunamadı.");
                }

                int rootId = building.ParentBuildingId ?? building.Id;
                var rootIds = scopeBuildings.Select(b => b.ParentBuildingId ?? b.Id).Distinct().ToList();
                var activeHeads = await _context.BuildingManagers
                    .Where(m => rootIds.Contains(m.BuildingId) && m.IsActive && m.Role == BuildingManagerRole.HeadManager)
                    .ToListAsync();
                foreach (var h in activeHeads)
                {
                    h.IsActive = false;
                    h.UpdatedAt = DateTime.UtcNow;
                }

                _context.BuildingManagers.Add(new BuildingManager
                {
                    BuildingId = rootId,
                    UserId = targetUser.Id,
                    Role = BuildingManagerRole.HeadManager,
                    IsActive = true,
                    CreatedAt = DateTime.UtcNow
                });

                var allScopeBlocks = await _context.Buildings
                    .Where(b => scopeIds.Contains(b.Id) || (b.ParentBuildingId.HasValue && rootIds.Contains(b.ParentBuildingId.Value)))
                    .ToListAsync();
                foreach (var blk in allScopeBlocks)
                {
                    blk.ManagerUserId = targetUser.Id;
                }

                var displayName = !string.IsNullOrWhiteSpace(targetUser.FirstName)
                    ? $"{targetUser.FirstName} {targetUser.LastName}".Trim()
                    : (payload?.TargetName ?? targetUser.Email ?? "Yeni Yönetici");
                string exNote = await ApplyDecisionUnitExemptionIfRequestedAsync(payload, meeting.DecisionNumber, "Yönetici Görev Muafiyeti");
                summary = $"Yeni yönetici yetkisi KMK çoğunluğuyla {displayName} hesabına atandı/devredildi.{exNote} Dayanak: Karar #{meeting.DecisionNumber}";
            }
            else if (string.Equals(category, "AppointBoardMember", StringComparison.OrdinalIgnoreCase))
            {
                var targetUser = await ResolveOrProvisionDecisionTargetUserAsync(payload, actorUserId, taskDispatch);
                if (targetUser == null)
                {
                    return (false, "Kurul üyesi / aza seçimi için geçerli e-posta veya 10 haneli telefon bilgisi bulunamadı.");
                }

                var assignedRole = string.Equals(payload?.TargetRole, "Auditor", StringComparison.OrdinalIgnoreCase)
                    ? BuildingManagerRole.Auditor
                    : BuildingManagerRole.BoardMember;
                string roleLabel = assignedRole == BuildingManagerRole.Auditor ? "Denetçi" : "Aza (Yönetim Kurulu)";

                int rootId = building.ParentBuildingId ?? building.Id;
                var existingMember = await _context.BuildingManagers
                    .FirstOrDefaultAsync(m => m.BuildingId == rootId && m.UserId == targetUser.Id && m.IsActive);
                if (existingMember != null)
                {
                    existingMember.Role = assignedRole;
                    existingMember.UpdatedAt = DateTime.UtcNow;
                }
                else
                {
                    _context.BuildingManagers.Add(new BuildingManager
                    {
                        BuildingId = rootId,
                        UserId = targetUser.Id,
                        Role = assignedRole,
                        IsActive = true,
                        CreatedAt = DateTime.UtcNow
                    });
                }

                var displayName = !string.IsNullOrWhiteSpace(targetUser.FirstName)
                    ? $"{targetUser.FirstName} {targetUser.LastName}".Trim()
                    : (payload?.TargetName ?? targetUser.Email ?? "Kurul Üyesi");
                string exNote = await ApplyDecisionUnitExemptionIfRequestedAsync(payload, meeting.DecisionNumber, $"{roleLabel} Muafiyeti");
                summary = $"{displayName}, KMK çoğunluğuyla '{roleLabel}' görevine seçilerek kurul listesine eklendi.{exNote} Dayanak: Karar #{meeting.DecisionNumber}";
            }
            else if (string.Equals(category, "UnitExemption", StringComparison.OrdinalIgnoreCase))
            {
                if (payload?.TargetUnitId == null)
                {
                    return (false, "Aidat muafiyeti / özel fark kararı için hedef bölüm bulunamadı.");
                }

                var unit = await _context.BuildingUnits.FirstOrDefaultAsync(u => u.Id == payload.TargetUnitId.Value);
                if (unit == null)
                {
                    return (false, "Hedef bağımsız bölüm bulunamadı.");
                }

                string mode = (payload.ExemptionMode ?? "FullExempt").Trim();
                string noteText = string.IsNullOrWhiteSpace(payload.DuesNote)
                    ? $"Karar #{meeting.DecisionNumber} — Genel Kurul Onaylı"
                    : $"Karar #{meeting.DecisionNumber}: {payload.DuesNote.Trim()}";

                if (string.Equals(mode, "ClearExemption", StringComparison.OrdinalIgnoreCase))
                {
                    unit.IsDuesExempt = false;
                    unit.DuesMultiplier = 1.00m;
                    unit.DuesAdjustmentAmount = 0m;
                    unit.DuesRuleNote = noteText;
                    summary = $"Daire/Dükkan {unit.DoorNumber} aidat muafiyeti kaldırılarak standart tarifeye alındı. Dayanak: Karar #{meeting.DecisionNumber}";
                }
                else if (string.Equals(mode, "CustomAdjust", StringComparison.OrdinalIgnoreCase))
                {
                    unit.IsDuesExempt = false;
                    if (payload.ProposedMultiplier.HasValue && payload.ProposedMultiplier.Value > 0m)
                        unit.DuesMultiplier = payload.ProposedMultiplier.Value;
                    if (payload.ProposedAdjustment.HasValue)
                        unit.DuesAdjustmentAmount = payload.ProposedAdjustment.Value;
                    unit.DuesRuleNote = noteText;
                    summary = $"Daire/Dükkan {unit.DoorNumber} için özel tarife (Katsayı ×{unit.DuesMultiplier:0.##}, Fark {unit.DuesAdjustmentAmount:+#,##0.##;-#,##0.##;0} ₺) yürürlüğe alındı. Dayanak: Karar #{meeting.DecisionNumber}";
                }
                else
                {
                    unit.IsDuesExempt = true;
                    unit.DuesAdjustmentAmount = 0m;
                    unit.DuesRuleNote = noteText;
                    summary = $"Daire/Dükkan {unit.DoorNumber}, KMK onaylı karar ile tam aidat muafiyetine (0 ₺) alındı. Dayanak: Karar #{meeting.DecisionNumber}";
                }
            }
            else if (string.Equals(category, "ComplaintResolution", StringComparison.OrdinalIgnoreCase))
            {
                var firstDecText = meeting.Decisions?.FirstOrDefault()?.DecisionText;
                if (payload?.RelatedTicketId.HasValue == true)
                {
                    var ticket = await _context.SupportTickets.FirstOrDefaultAsync(t => t.Id == payload.RelatedTicketId.Value);
                    if (ticket != null)
                    {
                        ticket.Status = "Resolved";
                        ticket.UpdatedAt = DateTime.UtcNow;
                        ticket.Description = $"{ticket.Description}\n[Karar #{meeting.DecisionNumber}]: {(string.IsNullOrWhiteSpace(firstDecText) ? meeting.AgendaTitle : firstDecText)}";
                    }
                }

                _context.SupportTickets.Add(new SupportTicket
                {
                    Title = $"[Karar #{meeting.DecisionNumber}] Şikayet/Talep Çözümü: {meeting.AgendaTitle}",
                    Description = !string.IsNullOrWhiteSpace(firstDecText) ? firstDecText : meeting.AgendaTitle,
                    Category = "ManagerTodo",
                    Status = "Open",
                    Priority = "High",
                    CreatorUserId = string.IsNullOrWhiteSpace(actorUserId) ? "system" : actorUserId,
                    AssignedToUserId = string.IsNullOrWhiteSpace(actorUserId) ? null : actorUserId,
                    ContextType = "Building",
                    ContextId = building.Id,
                    ContextInfo = $"Şikayet / Talep Kararı • Karar #{meeting.DecisionNumber}",
                    CreatedAt = DateTime.UtcNow
                });

                summary = $"Malik/Kiracı şikayet & talep maddesi çoğunlukla karara bağlanarak yönetici iş planına işlendi. Dayanak: Karar #{meeting.DecisionNumber}";
            }
            else if (string.Equals(category, "CapitalProject", StringComparison.OrdinalIgnoreCase))
            {
                var firstDecText = meeting.Decisions?.FirstOrDefault()?.DecisionText;
                var workDesc = !string.IsNullOrWhiteSpace(firstDecText) ? firstDecText : meeting.AgendaTitle;
                if (payload?.EstimatedBudget.HasValue == true && payload.EstimatedBudget.Value > 0m)
                {
                    workDesc = $"{workDesc} (Tahmini Bütçe: {payload.EstimatedBudget.Value:N0} ₺)";
                }

                _context.SupportTickets.Add(new SupportTicket
                {
                    Title = $"[Karar #{meeting.DecisionNumber}] {meeting.AgendaTitle}",
                    Description = workDesc,
                    Category = "ManagerTodo",
                    Status = "Open",
                    Priority = "High",
                    CreatorUserId = string.IsNullOrWhiteSpace(actorUserId) ? "system" : actorUserId,
                    AssignedToUserId = string.IsNullOrWhiteSpace(actorUserId) ? null : actorUserId,
                    ContextType = "Building",
                    ContextId = building.Id,
                    ContextInfo = $"KMK Onaylı İş Planı • Karar #{meeting.DecisionNumber}",
                    CreatedAt = DateTime.UtcNow
                });

                summary = $"Yenilik / yatırım kararı onaylandı ve yönetici iş planına işlendi. Dayanak: Karar #{meeting.DecisionNumber}";
            }
            else if (string.Equals(category, "ManagementPlan", StringComparison.OrdinalIgnoreCase))
            {
                summary = $"Yönetim Planı değişikliği (%80 / 4-5 çoğunluk) onaylandı. Tapu şerhi için A4 tutanak hazır. Dayanak: Karar #{meeting.DecisionNumber}";
            }
            else
            {
                var firstDecText = meeting.Decisions?.FirstOrDefault()?.DecisionText;
                _context.SupportTickets.Add(new SupportTicket
                {
                    Title = $"[Karar #{meeting.DecisionNumber}] {meeting.AgendaTitle}",
                    Description = !string.IsNullOrWhiteSpace(firstDecText) ? firstDecText : meeting.AgendaTitle,
                    Category = "ManagerTodo",
                    Status = "Open",
                    Priority = "Normal",
                    CreatorUserId = string.IsNullOrWhiteSpace(actorUserId) ? "system" : actorUserId,
                    AssignedToUserId = string.IsNullOrWhiteSpace(actorUserId) ? null : actorUserId,
                    ContextType = "Building",
                    ContextId = building.Id,
                    ContextInfo = $"Karar #{meeting.DecisionNumber}",
                    CreatedAt = DateTime.UtcNow
                });

                summary = $"Karar çoğunluğu sağlandı ve yönetici iş planına işlendi. Dayanak: Karar #{meeting.DecisionNumber}";
            }

            meeting.IsExecuted = true;
            meeting.IsConcluded = true;
            meeting.ExecutedAt = DateTime.UtcNow;
            meeting.ExecutionSummary = summary;
            meeting.UpdatedAt = DateTime.UtcNow;

            WriteAuditLog(actorUserId, "DECISION_AUTO_EXECUTED", "SystemMeeting", meeting.Id.ToString(), new
            {
                meeting.DecisionNumber,
                DecisionCategory = category,
                Quorum = $"{quorum.ApprovedUnits}/{quorum.TotalUnits} ({quorum.ApprovalSharePercent}% pay)",
                Summary = summary
            });

            await _context.SaveChangesAsync();
            return (true, summary);
        }

        private async Task<string> ApplyDecisionUnitExemptionIfRequestedAsync(
            DecisionProposalPayload? payload,
            string? decisionNumber,
            string defaultReason)
        {
            if (payload?.TargetUnitId == null || string.IsNullOrWhiteSpace(payload.ExemptionMode) || string.Equals(payload.ExemptionMode, "None", StringComparison.OrdinalIgnoreCase))
            {
                return string.Empty;
            }

            var unit = await _context.BuildingUnits.FirstOrDefaultAsync(u => u.Id == payload.TargetUnitId.Value);
            if (unit == null) return string.Empty;

            if (string.Equals(payload.ExemptionMode, "FullExempt", StringComparison.OrdinalIgnoreCase))
            {
                unit.IsDuesExempt = true;
                unit.DuesAdjustmentAmount = 0m;
                unit.DuesRuleNote = $"Karar #{decisionNumber} — {defaultReason} (%100 Muaf)";
                return $" Daire/Dükkan {unit.DoorNumber} aidattan tam muaf tutuldu.";
            }
            if (string.Equals(payload.ExemptionMode, "HalfExempt", StringComparison.OrdinalIgnoreCase))
            {
                unit.IsDuesExempt = false;
                unit.DuesMultiplier = 0.50m;
                unit.DuesRuleNote = $"Karar #{decisionNumber} — {defaultReason} (%50 İndirim)";
                return $" Daire/Dükkan {unit.DoorNumber} için %50 aidat indirimi tanımlandı.";
            }
            return string.Empty;
        }

        private async Task<ApplicationUser?> ResolveOrProvisionDecisionTargetUserAsync(
            DecisionProposalPayload? payload,
            string actorUserId,
            FacilityTaskDispatchService? taskDispatch)
        {
            if (payload == null) return null;
            var cleanEmail = payload.TargetEmail?.Trim();
            var normPhone = FacilityTaskDispatchService.NormalizePhoneLast10(payload.TargetPhone);

            ApplicationUser? target = null;
            if (!string.IsNullOrWhiteSpace(cleanEmail))
            {
                target = await _context.Users.FirstOrDefaultAsync(u => u.Email == cleanEmail || u.UserName == cleanEmail);
            }
            if (target == null && normPhone.Length >= 10)
            {
                var candidates = await _context.Users.Where(u => u.PhoneNumber != null).ToListAsync();
                target = candidates.FirstOrDefault(u => FacilityTaskDispatchService.NormalizePhoneLast10(u.PhoneNumber) == normPhone);
            }
            if (target == null && taskDispatch != null)
            {
                target = await taskDispatch.ProvisionResidentProfileAsync(
                    null,
                    string.IsNullOrWhiteSpace(payload.TargetName) ? "Kurul Üyesi" : payload.TargetName,
                    cleanEmail,
                    payload.TargetPhone,
                    "Owner",
                    string.IsNullOrWhiteSpace(actorUserId) ? "system" : actorUserId,
                    null);
            }
            return target;
        }

        private void WriteAuditLog(string userId, string actionType, string entityName, string entityId, object payload)
        {
            _context.AuditLogs.Add(new AuditLog
            {
                UserId = string.IsNullOrEmpty(userId) ? "system" : userId,
                ActionType = actionType,
                EntityName = entityName,
                EntityId = entityId,
                OldValues = "{}",
                NewValues = JsonSerializer.Serialize(payload),
                AffectedColumns = entityName,
                Timestamp = DateTime.UtcNow,
                CreatedAt = DateTime.UtcNow
            });
        }

        public async Task<BuildingNoticeBoardDto> BuildNoticeBoardAsync(
            int buildingId,
            int? rootBuildingId,
            string activeRole,
            IEnumerable<int>? residentUnitIds = null,
            int? selectedYear = null,
            int? selectedMonth = null,
            string? boardActionUrl = null,
            string? previewRole = null)
        {
            var tr = new System.Globalization.CultureInfo("tr-TR");
            bool isTenantView = string.Equals(activeRole, "Tenant", StringComparison.OrdinalIgnoreCase);

            var dto = new BuildingNoticeBoardDto
            {
                BuildingId = buildingId,
                ActiveRole = isTenantView ? "Tenant" : (string.IsNullOrWhiteSpace(activeRole) ? "Owner" : activeRole),
                IsTenantView = isTenantView,
                BoardActionUrl = string.IsNullOrWhiteSpace(boardActionUrl) ? "/FacilityPortal/Index" : boardActionUrl,
                PreviewRole = previewRole
            };

            if (buildingId <= 0 && (!rootBuildingId.HasValue || rootBuildingId.Value <= 0))
                return dto;

            int effectiveRoot = rootBuildingId.HasValue && rootBuildingId.Value > 0 ? rootBuildingId.Value : buildingId;
            var building = await _context.Buildings
                .AsNoTracking()
                .FirstOrDefaultAsync(b => b.Id == buildingId || b.Id == effectiveRoot);

            dto.BuildingName = building?.Name ?? "Apartman / Site";

            var livingUnitCount = await _context.BuildingUnits
                .AsNoTracking()
                .CountAsync(u => !(u.Category ?? "").StartsWith("OrtakAlan")
                    && (u.BuildingId == buildingId || u.BuildingId == effectiveRoot));
            dto.UnitCount = Math.Max(1, livingUnitCount);

            var myUnitSet = (residentUnitIds ?? Enumerable.Empty<int>()).ToHashSet();

            var rawExpenses = await _context.BuildingExpenses
                .AsNoTracking()
                .Where(e => !e.IsDeleted
                    && !e.IsArchived
                    && e.ShowOnNoticeBoard
                    && e.ReversalOfExpenseId == null
                    && e.TotalAmount > 0
                    && (e.BuildingId == buildingId || e.BuildingId == effectiveRoot))
                .OrderByDescending(e => e.Date)
                .ThenByDescending(e => e.Id)
                .ToListAsync();

            var reversedIds = await _context.BuildingExpenses
                .AsNoTracking()
                .Where(e => !e.IsDeleted && e.ReversalOfExpenseId.HasValue && (e.BuildingId == buildingId || e.BuildingId == effectiveRoot))
                .Select(e => e.ReversalOfExpenseId!.Value)
                .ToListAsync();
            var reversedSet = reversedIds.ToHashSet();

            var activeExpenses = rawExpenses.Where(e => !reversedSet.Contains(e.Id)).ToList();

            // İşletme (ortak elektrik, su, doğalgaz, temizlik, rutin bakım) vs. Mülk Sahibi Demirbaş / Sabit
            var operatingExpenses = activeExpenses
                .Where(e => e.ExpenseType != BuildingExpenseType.CapitalExpenditure
                    && !string.Equals(e.PayerType, "Owner", StringComparison.OrdinalIgnoreCase))
                .ToList();

            var capitalOrPinnedExpenses = isTenantView
                ? new List<BuildingExpense>()
                : activeExpenses
                    .Where(e => e.ExpenseType == BuildingExpenseType.CapitalExpenditure
                        || string.Equals(e.PayerType, "Owner", StringComparison.OrdinalIgnoreCase)
                        || e.IsPinnedOnBoard)
                    .OrderByDescending(e => e.Date)
                    .ThenByDescending(e => e.Id)
                    .Take(15)
                    .ToList();

            // Dönemler (Yeni aya geçilse bile yeni fatura gelene kadar son dolu ay görünür kalır!)
            var periodGroups = operatingExpenses
                .GroupBy(e => new { e.Date.Year, e.Date.Month })
                .OrderByDescending(g => g.Key.Year)
                .ThenByDescending(g => g.Key.Month)
                .ToList();

            foreach (var g in periodGroups.Take(12))
            {
                var dt = new DateTime(g.Key.Year, g.Key.Month, 1);
                dto.ArchivePeriods.Add(new NoticeBoardPeriodOption
                {
                    Year = g.Key.Year,
                    Month = g.Key.Month,
                    Label = dt.ToString("MMMM yyyy", tr),
                    ItemCount = g.Count(),
                    TotalAmount = g.Sum(x => x.TotalAmount)
                });
            }

            int targetYear = selectedYear ?? (periodGroups.FirstOrDefault()?.Key.Year ?? DateTime.Today.Year);
            int targetMonth = selectedMonth ?? (periodGroups.FirstOrDefault()?.Key.Month ?? DateTime.Today.Month);
            dto.SelectedYear = targetYear;
            dto.SelectedMonth = targetMonth;

            bool isLatestPeriod = !selectedYear.HasValue || (periodGroups.Any() && periodGroups.First().Key.Year == targetYear && periodGroups.First().Key.Month == targetMonth);
            var periodDt = new DateTime(targetYear, targetMonth, 1);
            dto.PeriodLabel = periodDt.ToString("MMMM yyyy", tr) + (isLatestPeriod && periodGroups.Any() ? " (Güncel Pano)" : "");

            var selectedPeriodOperating = operatingExpenses
                .Where(e => e.Date.Year == targetYear && e.Date.Month == targetMonth)
                .OrderByDescending(e => e.Date)
                .ThenByDescending(e => e.Id)
                .ToList();

            var neededExpenseIds = selectedPeriodOperating.Select(e => e.Id)
                .Concat(capitalOrPinnedExpenses.Select(e => e.Id))
                .Distinct()
                .ToList();

            // Yalnızca sayı ve kendi dairesinin payı — borçlu isimleri veya diğer daire bakiyeleri KESİNLİKLE çekilmez (KVKK)
            var debtStatsRaw = neededExpenseIds.Any()
                ? await _context.UnitDebts
                    .AsNoTracking()
                    .Where(d => !d.IsArchived && neededExpenseIds.Contains(d.BuildingExpenseId))
                    .Select(d => new { d.BuildingExpenseId, d.BuildingUnitId, d.Amount })
                    .ToListAsync()
                : new();

            var debtLookup = debtStatsRaw
                .GroupBy(d => d.BuildingExpenseId)
                .ToDictionary(g => g.Key, g => new
                {
                    DividedCount = g.Count(),
                    MyShare = myUnitSet.Any() ? g.Where(x => myUnitSet.Contains(x.BuildingUnitId)).Sum(x => x.Amount) : (decimal?)null
                });

            NoticeBoardExpenseItem MapItem(BuildingExpense e)
            {
                debtLookup.TryGetValue(e.Id, out var stat);
                int divCount = stat != null && stat.DividedCount > 0 ? stat.DividedCount : dto.UnitCount;
                decimal perUnit = divCount > 0 ? Math.Round(e.TotalAmount / divCount, 2) : e.TotalAmount;
                return new NoticeBoardExpenseItem
                {
                    Id = e.Id,
                    Description = e.Description,
                    Date = e.Date,
                    TotalAmount = e.TotalAmount,
                    ExpenseGroup = string.IsNullOrWhiteSpace(e.ExpenseGroup) ? "FaturaAbonelik" : e.ExpenseGroup,
                    DistributionRule = string.IsNullOrWhiteSpace(e.DistributionRule) ? "Esit" : e.DistributionRule,
                    DividedCount = divCount,
                    PerUnitAmount = perUnit,
                    MyShareAmount = stat?.MyShare > 0 ? stat.MyShare : null,
                    InvoiceDocumentUrl = e.InvoiceDocumentUrl,
                    PhysicalArchiveLocation = e.PhysicalArchiveLocation,
                    LinkedSourceLabel = e.LinkedSourceLabel,
                    IsCapitalExpenditure = e.ExpenseType == BuildingExpenseType.CapitalExpenditure || string.Equals(e.PayerType, "Owner", StringComparison.OrdinalIgnoreCase),
                    IsPinned = e.IsPinnedOnBoard
                };
            }

            dto.PeriodOperatingItems = selectedPeriodOperating.Select(MapItem).ToList();
            dto.CapitalAndPinnedItems = capitalOrPinnedExpenses.Select(MapItem).ToList();

            dto.OperatingTotalThisPeriod = dto.PeriodOperatingItems.Sum(x => x.TotalAmount);
            dto.InvoicesTotal = dto.PeriodOperatingItems.Where(x => x.ExpenseGroup == "FaturaAbonelik").Sum(x => x.TotalAmount);
            dto.MaintenanceTotal = dto.PeriodOperatingItems.Where(x => x.ExpenseGroup == "BakimOnarim").Sum(x => x.TotalAmount);
            dto.StaffOtherTotal = dto.PeriodOperatingItems.Where(x => x.ExpenseGroup != "FaturaAbonelik" && x.ExpenseGroup != "BakimOnarim").Sum(x => x.TotalAmount);

            var announcements = await _context.BuildingAnnouncements
                .AsNoTracking()
                .Where(a => !a.IsDeleted && (a.BuildingId == buildingId || a.BuildingId == effectiveRoot))
                .OrderByDescending(a => a.Date)
                .ThenByDescending(a => a.Id)
                .Take(5)
                .ToListAsync();

            dto.Announcements = announcements.Select(a => new NoticeBoardAnnouncementItem
            {
                Id = a.Id,
                Title = a.Title,
                Content = a.Content,
                Date = a.Date,
                Type = a.Type
            }).ToList();

            return dto;
        }
    }

    public class BuildingNoticeBoardDto
    {
        public int BuildingId { get; set; }
        public string BuildingName { get; set; } = "Apartman / Site";
        public string ActiveRole { get; set; } = "Owner";
        public bool IsTenantView { get; set; }
        public int UnitCount { get; set; } = 1;
        public string PeriodLabel { get; set; } = "";
        public int SelectedYear { get; set; }
        public int SelectedMonth { get; set; }
        public string BoardActionUrl { get; set; } = "/FacilityPortal/Index";
        public string? PreviewRole { get; set; }
        public decimal OperatingTotalThisPeriod { get; set; }
        public decimal InvoicesTotal { get; set; }
        public decimal MaintenanceTotal { get; set; }
        public decimal StaffOtherTotal { get; set; }
        public List<NoticeBoardExpenseItem> PeriodOperatingItems { get; set; } = new();
        public List<NoticeBoardExpenseItem> CapitalAndPinnedItems { get; set; } = new();
        public List<NoticeBoardAnnouncementItem> Announcements { get; set; } = new();
        public List<NoticeBoardPeriodOption> ArchivePeriods { get; set; } = new();
    }

    public class NoticeBoardExpenseItem
    {
        public int Id { get; set; }
        public string Description { get; set; } = "";
        public DateTime Date { get; set; }
        public decimal TotalAmount { get; set; }
        public string ExpenseGroup { get; set; } = "FaturaAbonelik";
        public string DistributionRule { get; set; } = "Esit";
        public int DividedCount { get; set; }
        public decimal PerUnitAmount { get; set; }
        public decimal? MyShareAmount { get; set; }
        public string? InvoiceDocumentUrl { get; set; }
        public string? PhysicalArchiveLocation { get; set; }
        public string? LinkedSourceLabel { get; set; }
        public bool IsCapitalExpenditure { get; set; }
        public bool IsPinned { get; set; }
    }

    public class NoticeBoardAnnouncementItem
    {
        public int Id { get; set; }
        public string Title { get; set; } = "";
        public string Content { get; set; } = "";
        public DateTime Date { get; set; }
        public string Type { get; set; } = "";
    }

    public class NoticeBoardPeriodOption
    {
        public int Year { get; set; }
        public int Month { get; set; }
        public string Label { get; set; } = "";
        public int ItemCount { get; set; }
        public decimal TotalAmount { get; set; }
    }
}
