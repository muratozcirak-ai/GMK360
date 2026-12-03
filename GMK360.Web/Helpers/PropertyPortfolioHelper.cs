using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using GMK360.Core.DTOs;
using GMK360.Core.Entities;
using GMK360.Core.Entities.Identity;
using GMK360.Core.Interfaces;
using GMK360.Data.Contexts;
using Microsoft.EntityFrameworkCore;

namespace GMK360.Web.Helpers
{
    public sealed class UnitValuationSummaryDto
    {
        public string LocationLabel { get; set; } = string.Empty;
        public string UnitSummary { get; set; } = string.Empty;
        public int RentComparableCount { get; set; }
        public int SaleComparableCount { get; set; }
        public decimal? AvgRentPerSqm { get; set; }
        public decimal? AvgSalePerSqm { get; set; }
        public decimal? EstimatedMonthlyRent { get; set; }
        public decimal? EstimatedSaleValue { get; set; }
        public string AiValuationHtml { get; set; } = string.Empty;
    }

    public sealed class ConsultantMatchDto
    {
        public string ConsultantUserId { get; set; } = string.Empty;
        public string FullName { get; set; } = string.Empty;
        public string CompanyName { get; set; } = string.Empty;
        public string? PhoneNumber { get; set; }
        public string? Email { get; set; }
        public bool IsMinistryVerified { get; set; }
        public string? AuthCertificateNo { get; set; }
        public double Rating { get; set; }
        public int RatingCount { get; set; }
        public string LocationMatchLabel { get; set; } = string.Empty;
    }
    /// <summary>
    /// Mülk, daire takibi, bütçe ajandası ve kira tahsilatları için ortak konum, dönem ve etiket yardımcıları.
    /// </summary>
    public static class PropertyPortfolioHelper
    {
        public static string GetPersonalFullName(GMK360.Core.Entities.Identity.ApplicationUser? user, string fallback = "Kullanıcı")
        {
            if (user == null) return fallback;
            var personal = $"{user.FirstName} {user.LastName}".Trim();
            if (!string.IsNullOrWhiteSpace(personal)) return personal;
            if (!string.IsNullOrWhiteSpace(user.DisplayName)) return user.DisplayName;
            return !string.IsNullOrWhiteSpace(user.Email) ? user.Email : fallback;
        }

        public static readonly string[] HouseholdCategories =
        {
            "Kira",
            "Aidat",
            "Elektrik",
            "Doğalgaz",
            "Su",
            "İnternet / TV",
            "Cep Telefonu",
            "Çocuk Eğitim / Kurs",
            "Kredi / Sigorta",
            "Diğer Sabit Gider"
        };

        public const string HouseholdIncomeCategory = "Gelir";

        public static DateTime ComputeDueDateForMonth(int year, int month, int dueDay)
        {
            int maxDay = DateTime.DaysInMonth(year, month);
            int safeDay = Math.Clamp(dueDay <= 0 ? 15 : dueDay, 1, maxDay);
            return new DateTime(year, month, safeDay);
        }

        public static string BuildBillPeriodTag(int liabilityId, int year, int month)
            => $"[BILL:{liabilityId}][{year:D4}-{month:D2}]";

        public static string BuildRentPeriodTag(int year, int month)
            => $"[RENT:{year:D4}-{month:D2}]";

        public static string EncodeCategorizedTitle(string? category, string title)
        {
            var cleanTitle = (title ?? string.Empty).Trim();
            if (cleanTitle.StartsWith("[CAT:", StringComparison.OrdinalIgnoreCase))
            {
                var closeIdx = cleanTitle.IndexOf(']');
                if (closeIdx > 0) cleanTitle = cleanTitle[(closeIdx + 1)..].Trim();
            }

            var cleanCat = (category ?? string.Empty).Trim();
            return string.IsNullOrWhiteSpace(cleanCat)
                ? cleanTitle
                : $"[CAT:{cleanCat}] {cleanTitle}";
        }

        public static (string Category, string CleanTitle, string IconClass, string BadgeColor) ResolveBillCategoryMeta(string? rawTitle)
        {
            var text = (rawTitle ?? "Sabit Ödeme").Trim();
            string? explicitCategory = null;
            string cleanTitle = text;

            if (text.StartsWith("[CAT:", StringComparison.OrdinalIgnoreCase))
            {
                int closeIdx = text.IndexOf(']');
                if (closeIdx > 5)
                {
                    explicitCategory = text[5..closeIdx].Trim();
                    cleanTitle = text[(closeIdx + 1)..].Trim();
                }
            }

            string probe = string.IsNullOrWhiteSpace(explicitCategory) ? cleanTitle.ToLowerInvariant() : explicitCategory.ToLowerInvariant();

            if (probe == "gelir" || probe.StartsWith("gelir"))
                return ("Gelir", cleanTitle, "ph-wallet", "success");
            if (probe.Contains("kira"))
                return (explicitCategory ?? "Kira", cleanTitle, "ph-key", "dark");
            if (probe.Contains("aidat"))
                return (explicitCategory ?? "Aidat", cleanTitle, "ph-buildings", "secondary");
            if (probe.Contains("elektrik"))
                return (explicitCategory ?? "Elektrik", cleanTitle, "ph-lightning", "warning");
            if (probe.Contains("gaz") || probe.Contains("kombi") || probe.Contains("ısınma"))
                return (explicitCategory ?? "Doğalgaz", cleanTitle, "ph-flame", "danger");
            if (probe == "su" || probe.Contains("su fatura") || probe.Contains("şebeke su"))
                return (explicitCategory ?? "Su", cleanTitle, "ph-drop", "info");
            if (probe.Contains("telefon") || probe.Contains("gsm") || probe.Contains("turkcell") || probe.Contains("vodafone") || probe.Contains("hat"))
                return (explicitCategory ?? "Cep Telefonu", cleanTitle, "ph-device-mobile", "success");
            if (probe.Contains("internet") || probe.Contains("fiber") || probe.Contains("wifi") || probe.Contains("tv") || probe.Contains("digitürk") || probe.Contains("netflix"))
                return (explicitCategory ?? "İnternet / TV", cleanTitle, "ph-wifi-high", "primary");
            if (probe.Contains("kurs") || probe.Contains("eğitim") || probe.Contains("okul") || probe.Contains("çocuk") || probe.Contains("servis"))
                return (explicitCategory ?? "Çocuk Eğitim / Kurs", cleanTitle, "ph-graduation-cap", "purple");
            if (probe.Contains("kredi") || probe.Contains("sigorta") || probe.Contains("dask"))
                return (explicitCategory ?? "Kredi / Sigorta", cleanTitle, "ph-shield-check", "dark");

            return (explicitCategory ?? "Diğer Sabit Gider", cleanTitle, "ph-receipt", "primary");
        }

        public static async Task<(int CityId, int DistrictId, int NeighborhoodId)> EnsureValidLocationAsync(
            ApplicationDbContext db,
            int? cityId,
            int? districtId,
            int? neighborhoodId)
        {
            City? city = cityId.HasValue && cityId.Value > 0
                ? await db.Cities.FirstOrDefaultAsync(c => c.Id == cityId.Value)
                : null;
            city ??= await db.Cities.OrderBy(c => c.Id).FirstOrDefaultAsync();
            if (city == null)
            {
                var country = await db.Countries.OrderBy(c => c.Id).FirstOrDefaultAsync();
                if (country == null)
                {
                    country = new Country { Name = "Türkiye", Code = "TR" };
                    db.Countries.Add(country);
                    await db.SaveChangesAsync();
                }
                city = new City { CountryId = country.Id, Name = "İstanbul", PlateCode = "34" };
                db.Cities.Add(city);
                await db.SaveChangesAsync();
            }

            District? district = districtId.HasValue && districtId.Value > 0
                ? await db.Districts.FirstOrDefaultAsync(d => d.Id == districtId.Value && d.CityId == city.Id)
                : null;
            district ??= await db.Districts.Where(d => d.CityId == city.Id).OrderBy(d => d.Id).FirstOrDefaultAsync();
            if (district == null)
            {
                district = new District { CityId = city.Id, Name = "Merkez" };
                db.Districts.Add(district);
                await db.SaveChangesAsync();
            }

            Neighborhood? neighborhood = neighborhoodId.HasValue && neighborhoodId.Value > 0
                ? await db.Neighborhoods.FirstOrDefaultAsync(n => n.Id == neighborhoodId.Value && n.DistrictId == district.Id)
                : null;
            neighborhood ??= await db.Neighborhoods.Where(n => n.DistrictId == district.Id).OrderBy(n => n.Id).FirstOrDefaultAsync();
            if (neighborhood == null)
            {
                neighborhood = new Neighborhood { DistrictId = district.Id, Name = "Merkez Mahallesi" };
                db.Neighborhoods.Add(neighborhood);
                await db.SaveChangesAsync();
            }

            return (city.Id, district.Id, neighborhood.Id);
        }

        private static string NormalizeBuildingNameToken(string? input)
        {
            if (string.IsNullOrWhiteSpace(input)) return string.Empty;
            var s = input.Trim().ToUpper(new System.Globalization.CultureInfo("tr-TR"));
            s = s.Replace("APARTMANI", "").Replace("APT.", "").Replace("APT", "")
                 .Replace("SİTESİ", "").Replace("SITESI", "").Replace("BLOK", "");
            return string.Concat(s.Where(char.IsLetterOrDigit));
        }

        public static string NormalizeDoorNoToken(string? input)
        {
            if (string.IsNullOrWhiteSpace(input)) return string.Empty;
            var s = input.Trim().ToUpper(new System.Globalization.CultureInfo("tr-TR"))
                .Replace("NO:", "").Replace("NO.", "").Replace("NO", "");
            return string.Concat(s.Where(char.IsLetterOrDigit));
        }

        public static string FormatBuildingChoiceLabel(Building b)
        {
            var label = string.IsNullOrWhiteSpace(b.Name) ? "Kayıtlı Bina" : b.Name.Trim();
            if (!string.IsNullOrWhiteSpace(b.BuildingNumber)) label += $" (No: {b.BuildingNumber.Trim()})";
            if (b.HasBlock && !string.IsNullOrWhiteSpace(b.BlockName)) label += $" ({b.BlockName.Trim()} Blok)";
            return label;
        }

        /// <summary>
        /// Aynı sokak veya mahallede aynı kapı numarası / isimle açılmış mükerrer bina var mı kontrol eder.
        /// Mevcut eski kayıtları etkilemeden yeni kayıtlarda tekil bina bağlantısı sağlar.
        /// </summary>
        public static async Task<Building?> FindDuplicateBuildingAsync(
            ApplicationDbContext db,
            int? streetId,
            int? neighborhoodId,
            string? buildingName,
            string? buildingNumber,
            string? blockName = null)
        {
            var normNo = NormalizeDoorNoToken(buildingNumber);
            var normName = NormalizeBuildingNameToken(buildingName);
            var normBlock = NormalizeBuildingNameToken(blockName);

            List<Building> candidates;
            if (streetId.HasValue && streetId.Value > 0)
            {
                candidates = await db.Buildings
                    .AsNoTracking()
                    .Where(b => b.StreetId == streetId.Value)
                    .OrderBy(b => b.Id)
                    .ToListAsync();
            }
            else if (neighborhoodId.HasValue && neighborhoodId.Value > 0)
            {
                candidates = await db.Buildings
                    .AsNoTracking()
                    .Where(b => b.NeighborhoodId == neighborhoodId.Value)
                    .OrderBy(b => b.Id)
                    .ToListAsync();
            }
            else
            {
                return null;
            }

            foreach (var b in candidates)
            {
                var cNo = NormalizeDoorNoToken(b.BuildingNumber);
                var cName = NormalizeBuildingNameToken(b.Name);
                var cBlock = NormalizeBuildingNameToken(b.BlockName);

                bool blockCompatible = string.IsNullOrEmpty(normBlock) && string.IsNullOrEmpty(cBlock)
                    || string.Equals(normBlock, cBlock, StringComparison.Ordinal);

                // Sokak biliniyorsa: aynı kapı numarası (ve blok uyumu) tek başına aynı binayı işaret eder
                if (streetId.HasValue && streetId.Value > 0 && !string.IsNullOrEmpty(normNo) && !string.IsNullOrEmpty(cNo)
                    && string.Equals(normNo, cNo, StringComparison.Ordinal) && blockCompatible)
                {
                    return b;
                }

                // İsim ve blok birebir aynıysa (kapı no aynı veya biri boşsa)
                if (!string.IsNullOrEmpty(normName) && string.Equals(normName, cName, StringComparison.Ordinal) && blockCompatible
                    && (string.IsNullOrEmpty(normNo) || string.IsNullOrEmpty(cNo) || string.Equals(normNo, cNo, StringComparison.Ordinal)))
                {
                    return b;
                }
            }

            return null;
        }

        public static async Task<Property> EnsureLinkedPrivatePropertyForUnitAsync(
            ApplicationDbContext db,
            BuildingUnit unit,
            string ownerUserId)
        {
            if (unit.PropertyId.HasValue)
            {
                var existing = await db.Properties.FirstOrDefaultAsync(p => p.Id == unit.PropertyId.Value && !p.IsDeleted);
                if (existing != null) return existing;
            }

            var statusDef = await db.DefinitionValues.FirstOrDefaultAsync(v => v.SystemCode == "RENT")
                         ?? await db.DefinitionValues.OrderBy(v => v.Id).FirstOrDefaultAsync();
            var typeDef = await db.DefinitionValues.FirstOrDefaultAsync(v => v.SystemCode == "RESIDENTIAL")
                       ?? await db.DefinitionValues.OrderBy(v => v.Id).FirstOrDefaultAsync();

            var prop = new Property
            {
                Title = $"{unit.Building?.Name ?? "Mülk"} - {unit.DoorNumber}",
                Description = "Mülk sahibi özel takip ve sözleşme kaydı",
                Price = unit.ListPrice ?? 0m,
                RentAmount = unit.ListPrice,
                Currency = "TRY",
                GrossArea = (int)Math.Round(unit.GrossSquareMeters ?? 0),
                NetArea = (int)Math.Round(unit.NetSquareMeters ?? 0),
                RoomCount = unit.RoomLayout,
                DoorNumber = unit.DoorNumber,
                FloorNumber = unit.FloorLevel,
                Facade = unit.FacadeDirection,
                State = ListingState.PrivateTracking,
                ManagementRole = ManagementRole.Owner,
                BuildingId = unit.BuildingId,
                UserId = ownerUserId,
                OwnerUserId = ownerUserId,
                TenantName = unit.TenantName,
                TenantPhone = unit.TenantPhone,
                TenantEmail = unit.TenantEmail,
                StatusId = statusDef?.Id ?? 1,
                TypeId = typeDef?.Id ?? 1,
                CreatedAt = DateTime.UtcNow
            };

            db.Properties.Add(prop);
            await db.SaveChangesAsync();

            unit.PropertyId = prop.Id;
            await db.SaveChangesAsync();
            return prop;
        }

        public static async Task<UnitSpace> EnsureUnitPrimarySpaceAsync(ApplicationDbContext db, BuildingUnit unit)
        {
            var space = await db.UnitSpaces
                .Include(s => s.Fixtures)
                .FirstOrDefaultAsync(s => s.BuildingUnitId == unit.Id && s.Name == "Daire İçi Alan")
                ?? await db.UnitSpaces.Include(s => s.Fixtures).FirstOrDefaultAsync(s => s.BuildingUnitId == unit.Id);

            if (space == null)
            {
                space = new UnitSpace
                {
                    BuildingUnitId = unit.Id,
                    Name = "Daire İçi Alan",
                    Type = "Konut İçi"
                };
                db.UnitSpaces.Add(space);
                await db.SaveChangesAsync();
            }

            return space;
        }

        public static async Task UpsertUnitFixtureByCategoryAsync(
            ApplicationDbContext db,
            int unitSpaceId,
            string category,
            string itemName,
            string? brandOrSubscriberNo,
            string? modelOrReading,
            string? statusNotes)
        {
            var existing = await db.SpaceFixtures.FirstOrDefaultAsync(f =>
                !f.IsDeleted && f.UnitSpaceId == unitSpaceId && f.Category == category && f.ItemName == itemName);

            if (existing != null)
            {
                existing.StandardBrand = string.IsNullOrWhiteSpace(brandOrSubscriberNo) ? null : brandOrSubscriberNo.Trim();
                existing.StandardModel = string.IsNullOrWhiteSpace(modelOrReading) ? null : modelOrReading.Trim();
                existing.MaintenanceNotes = string.IsNullOrWhiteSpace(statusNotes) ? null : statusNotes.Trim();
                existing.UpdatedAt = DateTime.UtcNow;
            }
            else
            {
                db.SpaceFixtures.Add(new SpaceFixture
                {
                    UnitSpaceId = unitSpaceId,
                    Category = category,
                    ItemName = itemName,
                    Quantity = 1,
                    Unit = "Adet",
                    StandardBrand = string.IsNullOrWhiteSpace(brandOrSubscriberNo) ? null : brandOrSubscriberNo.Trim(),
                    StandardModel = string.IsNullOrWhiteSpace(modelOrReading) ? null : modelOrReading.Trim(),
                    MaintenanceNotes = string.IsNullOrWhiteSpace(statusNotes) ? null : statusNotes.Trim(),
                    IsCustomizable = true,
                    CreatedAt = DateTime.UtcNow
                });
            }
        }

        public static async Task<UnitValuationSummaryDto> BuildUnitValuationAsync(
            ApplicationDbContext db,
            IGeminiAiService? gemini,
            Building? building,
            string unitSummaryLabel,
            string? roomLayout,
            double grossSqm,
            double netSqm,
            int floorLevel,
            string? facade,
            IEnumerable<string>? featureDescriptions = null)
        {
            string cityName = building?.City?.Name ?? "İstanbul";
            string districtName = building?.District?.Name ?? "Merkez";
            string neighborhoodName = building?.Neighborhood?.Name ?? "";
            string locationLabel = string.Join(" / ", new[] { building?.City?.Name, building?.District?.Name, building?.Neighborhood?.Name }.Where(x => !string.IsNullOrWhiteSpace(x)));
            if (string.IsNullOrWhiteSpace(locationLabel)) locationLabel = building?.Address ?? "Konum tanımlanmamış";

            int districtId = building?.DistrictId ?? 0;
            var activeProps = districtId > 0
                ? await db.Properties.AsNoTracking()
                    .Include(p => p.Status)
                    .Where(p => !p.IsDeleted && p.State == ListingState.Active && p.Building != null && p.Building.DistrictId == districtId && p.Price > 0 && (p.GrossArea > 0 || p.NetArea > 0))
                    .Select(p => new
                    {
                        p.Price,
                        Area = p.NetArea > 0 ? p.NetArea : p.GrossArea,
                        StatusCode = p.Status != null ? p.Status.SystemCode : "",
                        StatusName = p.Status != null ? p.Status.Name : ""
                    })
                    .Take(100)
                    .ToListAsync()
                : new();

            var rentList = activeProps.Where(x => x.StatusCode == "RENT" || x.StatusName.Contains("Kira", StringComparison.OrdinalIgnoreCase) || x.Price < 250000m).ToList();
            var saleList = activeProps.Where(x => x.StatusCode == "SALE" || x.StatusName.Contains("Sat", StringComparison.OrdinalIgnoreCase) || x.Price >= 250000m).ToList();

            double targetSqm = netSqm > 0 ? netSqm : (grossSqm > 0 ? grossSqm * 0.85 : 95);
            decimal? avgRentPerSqm = rentList.Any() ? Math.Round(rentList.Average(x => x.Price / Math.Max(1, x.Area)), 0) : null;
            decimal? avgSalePerSqm = saleList.Any() ? Math.Round(saleList.Average(x => x.Price / Math.Max(1, x.Area)), 0) : null;

            decimal? estRent = avgRentPerSqm.HasValue ? Math.Round(avgRentPerSqm.Value * (decimal)targetSqm, -2) : null;
            decimal? estSale = avgSalePerSqm.HasValue ? Math.Round(avgSalePerSqm.Value * (decimal)targetSqm, -3) : null;

            string aiHtml = string.Empty;
            if (gemini != null)
            {
                try
                {
                    int roomNum = int.TryParse(new string((roomLayout ?? "3").TakeWhile(char.IsDigit).ToArray()), out var rn) && rn > 0 ? rn : 3;
                    var dto = new PropertyValuationRequestDto
                    {
                        City = cityName,
                        District = districtName,
                        Neighborhood = neighborhoodName,
                        NetSquareMeters = (int)Math.Round(targetSqm),
                        RoomCount = roomNum,
                        BuildingAge = building?.BuildingAge ?? 5,
                        FloorLevel = floorLevel,
                        Facade = string.IsNullOrWhiteSpace(facade) ? "Belirtilmedi" : facade,
                        HasElevator = (building?.ElevatorCount ?? 0) > 0,
                        HasParking = !string.IsNullOrWhiteSpace(building?.ParkingType) && !building.ParkingType.Equals("Yok", StringComparison.OrdinalIgnoreCase),
                        IsFurnished = false,
                        AdditionalFeatures = featureDescriptions != null ? string.Join(", ", featureDescriptions.Take(10)) : ""
                    };
                    aiHtml = await gemini.AnalyzePropertyValuationAsync(dto);
                }
                catch { }
            }

            if (string.IsNullOrWhiteSpace(aiHtml))
            {
                aiHtml = $"📍 Bölge Emsal Özeti ({locationLabel}): Sistemde {rentList.Count} aktif kiralık ve {saleList.Count} aktif satılık emsal bulundu. "
                    + (estRent.HasValue ? $"Ortalama m² kira birim değeri {avgRentPerSqm:N0} ₺/m² ile yaklaşık aylık kira: {estRent:N0} ₺. " : "")
                    + (estSale.HasValue ? $"Ortalama m² satış birim değeri {avgSalePerSqm:N0} ₺/m² ile tahmini satış değeri: {estSale:N0} ₺. " : "")
                    + "Fotoğraf, boya durumu ve demirbaş listenizi eksiksiz tutmak kiralama/satış hızını yükseltir.";
            }

            return new UnitValuationSummaryDto
            {
                LocationLabel = locationLabel,
                UnitSummary = unitSummaryLabel,
                RentComparableCount = rentList.Count,
                SaleComparableCount = saleList.Count,
                AvgRentPerSqm = avgRentPerSqm,
                AvgSalePerSqm = avgSalePerSqm,
                EstimatedMonthlyRent = estRent,
                EstimatedSaleValue = estSale,
                AiValuationHtml = aiHtml
            };
        }

        public static async Task<List<ConsultantMatchDto>> FindRegionConsultantsAsync(ApplicationDbContext db, int? cityId, int? districtId)
        {
            var consultants = await db.AgencyConsultants.AsNoTracking()
                .Include(c => c.User)
                .Include(c => c.Agency)
                .Where(c => c.IsActive && !c.IsDeleted && c.User != null && c.Agency != null && c.Agency.IsActive)
                .OrderByDescending(c => c.Agency.IsMinistryVerified)
                .ThenBy(c => c.Id)
                .Take(30)
                .ToListAsync();

            var consultantIds = consultants.Select(c => c.UserId).Distinct().ToList();

            // Bağımsız (Ofis kaydı olmayan) danışmanları da ekle
            var standaloneUsers = await db.Users.AsNoTracking()
                .Where(u => u.UserType == UserType.Consultant && !consultantIds.Contains(u.Id))
                .Take(20)
                .ToListAsync();

            var allRatings = await db.ConsultantRatings.AsNoTracking()
                .Where(r => r.IsApproved)
                .ToListAsync();

            var list = new List<ConsultantMatchDto>();

            foreach (var c in consultants)
            {
                var rList = allRatings.Where(r => r.ConsultantId == c.UserId).ToList();
                double avg = rList.Any() ? Math.Round(rList.Average(r => (r.CommunicationScore + r.KnowledgeScore + r.RecommendationScore) / 3.0), 1) : 0;
                bool cityMatch = cityId.HasValue && c.User.AddressCityId == cityId.Value;
                bool distMatch = districtId.HasValue && c.User.AddressDistrictId == districtId.Value;

                list.Add(new ConsultantMatchDto
                {
                    ConsultantUserId = c.UserId,
                    FullName = GetPersonalFullName(c.User, "Emlak Danışmanı"),
                    CompanyName = c.Agency.CompanyName ?? "Yetkili Emlak Ofisi",
                    PhoneNumber = !string.IsNullOrWhiteSpace(c.Agency.WhatsAppNumber) ? c.Agency.WhatsAppNumber : c.User.PhoneNumber,
                    Email = c.User.Email,
                    IsMinistryVerified = c.Agency.IsMinistryVerified,
                    AuthCertificateNo = c.Agency.AuthCertificateNo,
                    Rating = avg,
                    RatingCount = rList.Count,
                    LocationMatchLabel = distMatch ? "Aynı İlçe" : (cityMatch ? "Aynı İl" : "Aktif Danışman")
                });
            }

            foreach (var u in standaloneUsers)
            {
                var rList = allRatings.Where(r => r.ConsultantId == u.Id).ToList();
                double avg = rList.Any() ? Math.Round(rList.Average(r => (r.CommunicationScore + r.KnowledgeScore + r.RecommendationScore) / 3.0), 1) : 0;
                bool cityMatch = cityId.HasValue && u.AddressCityId == cityId.Value;
                bool distMatch = districtId.HasValue && u.AddressDistrictId == districtId.Value;

                list.Add(new ConsultantMatchDto
                {
                    ConsultantUserId = u.Id,
                    FullName = GetPersonalFullName(u, "Bağımsız Emlak Danışmanı"),
                    CompanyName = "Bireysel / Yetkili Danışman",
                    PhoneNumber = u.PhoneNumber,
                    Email = u.Email,
                    IsMinistryVerified = u.IsEDevletVerified,
                    Rating = avg,
                    RatingCount = rList.Count,
                    LocationMatchLabel = distMatch ? "Aynı İlçe" : (cityMatch ? "Aynı İl" : "Aktif Danışman")
                });
            }

            return list
                .OrderByDescending(x => x.LocationMatchLabel == "Aynı İlçe")
                .ThenByDescending(x => x.LocationMatchLabel == "Aynı İl")
                .ThenByDescending(x => x.IsMinistryVerified)
                .ThenByDescending(x => x.Rating)
                .Take(12)
                .ToList();
        }

        /// <summary>
        /// Evim360 üzerinden girilen kişisel ikamet/kiracı konutlarını (üzerinde kiracı veya kira sözleşmesi yoksa)
        /// Mülküm360 mülk sahibi portföyü, GMSİ vergi dökümü ve kota hesaplarından ayrıştırır.
        /// </summary>
        public static bool IsPersonalHouseholdOnlyProperty(Property? property, bool hasActiveContract)
        {
            if (property == null) return false;
            return IsPersonalHouseholdOnlyProperty(
                property.Title,
                property.ManagementRole,
                property.IsResident,
                property.TenantName,
                hasActiveContract);
        }

        public static bool IsPersonalHouseholdOnlyProperty(
            string? title,
            ManagementRole? managementRole,
            bool isResident,
            string? tenantName,
            bool hasActiveContract)
        {
            if (string.Equals(title, "Evim / Kişisel Bütçe Takibi", StringComparison.Ordinal)) return true;
            if (managementRole == ManagementRole.Tenant) return true;
            return isResident && string.IsNullOrWhiteSpace(tenantName) && !hasActiveContract;
        }

        /// <summary>
        /// Bina/Site Yönetimi atanmamış binalarda yalnızca ManagerUserId/CreatedByUserId üzerinden
        /// yönetim erişimi (BuildingManager) hakkının yalnızca yetkili modül veya role sahip hesaplara verilmesini sağlar.
        /// </summary>
        public static bool HasFacilityManagementAccess(ClaimsPrincipal? principal, string? activeModules)
        {
            if (principal != null && (principal.IsInRole("Admin")
                || principal.IsInRole("SuperAdmin")
                || principal.IsInRole("BinaYoneticisi")
                || principal.IsInRole("InsaatFirmasi")))
            {
                return true;
            }

            var modules = RoleLandingHelper.ParseModules(activeModules);
            return modules.Contains("facility") || RoleLandingHelper.HasConstructionModule(activeModules);
        }

        private static readonly HashSet<string> ReservedSubdomains = new(StringComparer.OrdinalIgnoreCase)
        {
            "www", "admin", "api", "mail", "ftp", "cdn", "localhost", "evim", "mulkum"
        };

        public static string NormalizeSubdomainSlug(string? raw, string fallbackPrefix = "site")
        {
            if (string.IsNullOrWhiteSpace(raw)) raw = fallbackPrefix;
            var s = raw.Trim().ToLowerInvariant()
                .Replace("ç", "c").Replace("ğ", "g").Replace("ı", "i")
                .Replace("ö", "o").Replace("ş", "s").Replace("ü", "u")
                .Replace(" ", "-");
            s = System.Text.RegularExpressions.Regex.Replace(s, @"[^a-z0-9\-]", "");
            s = System.Text.RegularExpressions.Regex.Replace(s, @"-{2,}", "-").Trim('-');
            if (s.Length > 35) s = s.Substring(0, 35).Trim('-');
            return string.IsNullOrWhiteSpace(s) ? fallbackPrefix : s;
        }

        public static bool IsReservedOrInvalidSubdomain(string? cleanSlug)
            => string.IsNullOrWhiteSpace(cleanSlug)
               || cleanSlug.Length < 3
               || ReservedSubdomains.Contains(cleanSlug);

        public static async Task<bool> IsSubdomainTakenAsync(
            ApplicationDbContext db,
            string slug,
            int? excludeAgencyId = null,
            int? excludeComplexId = null,
            int? excludeBuildingId = null,
            int? excludeManagementCompanyId = null)
        {
            return await db.Agencies.AnyAsync(a => !a.IsDeleted && a.Subdomain == slug && (!excludeAgencyId.HasValue || a.Id != excludeAgencyId.Value))
                || await db.HousingComplexes.AnyAsync(c => !c.IsDeleted && c.Subdomain == slug && (!excludeComplexId.HasValue || c.Id != excludeComplexId.Value))
                || await db.Buildings.AnyAsync(b => b.Subdomain == slug && (!excludeBuildingId.HasValue || b.Id != excludeBuildingId.Value) && (!excludeComplexId.HasValue || b.HousingComplexId != excludeComplexId.Value))
                || await db.ManagementCompanies.AnyAsync(m => !m.IsDeleted && m.Subdomain == slug && (!excludeManagementCompanyId.HasValue || m.Id != excludeManagementCompanyId.Value));
        }

        public sealed class SubdomainTenantMatch
        {
            public string Subdomain { get; set; } = string.Empty;
            public string TenantType { get; set; } = string.Empty;
            public string TenantName { get; set; } = string.Empty;
            public string ThemeColor { get; set; } = "#1e3a8a";
            public int? ComplexId { get; set; }
            public int? BuildingId { get; set; }
            public int? ManagementCompanyId { get; set; }
            public int? AgencyId { get; set; }
        }

        public static string NormalizeCustomDomainHost(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            var s = raw.Trim().ToLowerInvariant();
            if (s == "-") return string.Empty;
            if (s.StartsWith("https://")) s = s.Substring(8);
            else if (s.StartsWith("http://")) s = s.Substring(7);
            var slash = s.IndexOf('/');
            if (slash >= 0) s = s.Substring(0, slash);
            var colon = s.IndexOf(':');
            if (colon >= 0) s = s.Substring(0, colon);
            return s.Trim().TrimEnd('.');
        }

        public static async Task<SubdomainTenantMatch?> ResolveSubdomainTenantAsync(
            ApplicationDbContext db,
            string? subdomain,
            string? host = null)
        {
            var cleanSub = (subdomain ?? string.Empty).Trim().ToLowerInvariant();
            var cleanHost = NormalizeCustomDomainHost(host);
            if (string.IsNullOrEmpty(cleanSub) && string.IsNullOrEmpty(cleanHost)) return null;

            if (!string.IsNullOrEmpty(cleanSub))
            {
                var complex = await db.HousingComplexes.AsNoTracking()
                    .FirstOrDefaultAsync(c => !c.IsDeleted && c.Subdomain == cleanSub);
                if (complex != null)
                {
                    return new SubdomainTenantMatch
                    {
                        Subdomain = cleanSub,
                        TenantType = "Site",
                        TenantName = complex.Name,
                        ThemeColor = "#198754",
                        ComplexId = complex.Id
                    };
                }

                var building = await db.Buildings.AsNoTracking()
                    .FirstOrDefaultAsync(b => b.Subdomain == cleanSub);
                if (building != null)
                {
                    return new SubdomainTenantMatch
                    {
                        Subdomain = cleanSub,
                        TenantType = "Site",
                        TenantName = building.Name,
                        ThemeColor = "#198754",
                        BuildingId = building.Id
                    };
                }

                var mgmt = await db.ManagementCompanies.AsNoTracking()
                    .FirstOrDefaultAsync(m => !m.IsDeleted && m.Subdomain == cleanSub);
                if (mgmt != null)
                {
                    return new SubdomainTenantMatch
                    {
                        Subdomain = cleanSub,
                        TenantType = "ManagementCompany",
                        TenantName = mgmt.CompanyName,
                        ThemeColor = "#198754",
                        ManagementCompanyId = mgmt.Id
                    };
                }
            }

            var cleanHostBare = cleanHost.StartsWith("www.") ? cleanHost.Substring(4) : cleanHost;
            var cleanHostWww = string.IsNullOrEmpty(cleanHostBare) ? string.Empty : $"www.{cleanHostBare}";

            var agency = await db.Agencies.AsNoTracking()
                .FirstOrDefaultAsync(a => !a.IsDeleted && (
                    (!string.IsNullOrEmpty(cleanSub) && a.Subdomain == cleanSub)
                    || (!string.IsNullOrEmpty(cleanHost) && !string.IsNullOrEmpty(a.CustomDomain) && a.CustomDomain != "-"
                        && (a.CustomDomain.ToLower() == cleanHost
                            || a.CustomDomain.ToLower() == cleanHostBare
                            || a.CustomDomain.ToLower() == cleanHostWww))));
            if (agency != null)
            {
                bool isConstruction = await db.ConstructionProjects.AsNoTracking()
                        .AnyAsync(p => !p.IsDeleted && p.AgencyId == agency.Id)
                    || await db.AgencyConsultants.AsNoTracking()
                        .Include(c => c.User)
                        .AnyAsync(c => c.AgencyId == agency.Id && c.IsActive
                            && c.User != null && (c.User.ActiveModules ?? "").Contains("construction"));

                var primaryColor = !string.IsNullOrWhiteSpace(agency.ThemePrimaryColor) && agency.ThemePrimaryColor.StartsWith("#")
                    ? agency.ThemePrimaryColor.Trim()
                    : (isConstruction ? "#1d4ed8" : "#1e3a8a");

                return new SubdomainTenantMatch
                {
                    Subdomain = !string.IsNullOrEmpty(cleanSub) ? cleanSub : (agency.Subdomain ?? ""),
                    TenantType = isConstruction ? "Construction" : "Agency",
                    TenantName = agency.CompanyName,
                    ThemeColor = primaryColor,
                    AgencyId = agency.Id
                };
            }

            return null;
        }

        public static int? GetScopedAgencyId(Microsoft.AspNetCore.Http.HttpContext? httpContext)
            => httpContext?.Items["TenantAgencyId"] as int?;

        public static string? GetSubdomainLandingPath(Microsoft.AspNetCore.Http.HttpContext? httpContext)
        {
            var tenantType = httpContext?.Items["TenantType"] as string;
            bool isAuth = httpContext?.User?.Identity?.IsAuthenticated == true;
            return tenantType switch
            {
                "Site" => isAuth ? "/TenantPortal/EnterSite" : "/TenantPortal/Site",
                "ManagementCompany" => isAuth ? "/BuildingManager/Index" : "/TenantPortal/Site",
                "Construction" => isAuth ? "/ConstructionProject" : "/TenantPortal/Construction",
                "Agency" => "/AgencyStore/Index",
                _ => null
            };
        }

        /// <summary>
        /// Site / Yönetim subdomain'i aktifken yalnızca o kurumun bina ID listesini döner;
        /// ana domaindeyken null döner (kısıt uygulanmaz).
        /// </summary>
        public static async Task<List<int>?> GetScopedBuildingIdsAsync(
            ApplicationDbContext db,
            Microsoft.AspNetCore.Http.HttpContext? httpContext)
        {
            var tenantType = httpContext?.Items["TenantType"] as string;
            if (tenantType != "Site" && tenantType != "ManagementCompany")
            {
                return null;
            }

            var complexId = httpContext?.Items["TenantComplexId"] as int?;
            if (complexId.HasValue)
            {
                return await db.Buildings.AsNoTracking()
                    .Where(b => b.HousingComplexId == complexId.Value)
                    .Select(b => b.Id)
                    .ToListAsync();
            }

            var buildingId = httpContext?.Items["TenantBuildingId"] as int?;
            if (buildingId.HasValue)
            {
                return await db.Buildings.AsNoTracking()
                    .Where(b => b.Id == buildingId.Value || b.ParentBuildingId == buildingId.Value)
                    .Select(b => b.Id)
                    .ToListAsync();
            }

            var mgmtId = httpContext?.Items["TenantManagementCompanyId"] as int?;
            if (mgmtId.HasValue)
            {
                return await db.Buildings.AsNoTracking()
                    .Where(b => b.HousingComplex != null && b.HousingComplex.ManagementCompanyId == mgmtId.Value)
                    .Select(b => b.Id)
                    .ToListAsync();
            }

            return new List<int>();
        }

        public sealed class UnitOwnershipClaimDto
        {
            public int RequestId { get; set; }
            public int BuildingId { get; set; }
            public int UnitId { get; set; }
            public string BuildingName { get; set; } = string.Empty;
            public string DoorNumber { get; set; } = string.Empty;
            public string RequesterName { get; set; } = string.Empty;
            public string RequesterContactHint { get; set; } = string.Empty;
            public string Status { get; set; } = "PENDING";
            public DateTime CreatedAt { get; set; }
        }

        public static string MaskContactHint(string? email, string? phone)
        {
            if (!string.IsNullOrWhiteSpace(phone))
            {
                var p = phone.Trim();
                return p.Length >= 4 ? $"***{p[^4..]}" : "***";
            }
            if (!string.IsNullOrWhiteSpace(email))
            {
                var at = email.IndexOf('@');
                if (at > 1) return $"{email[..2]}***{email[at..]}";
                if (at >= 0) return $"***{email[at..]}";
            }
            return "Kayıtlı Kullanıcı";
        }

        public static async Task<bool> CanUserManageBuildingDirectlyAsync(
            ApplicationDbContext db,
            Building building,
            string userId,
            ClaimsPrincipal? principal)
        {
            if (principal != null && (principal.IsInRole("Admin") || principal.IsInRole("SuperAdmin")))
            {
                return true;
            }
            if (building.ManagerUserId == userId || building.CreatedByUserId == userId)
            {
                return true;
            }
            int rootId = building.ParentBuildingId ?? building.Id;
            return await db.BuildingManagers.AsNoTracking()
                .AnyAsync(m => m.IsActive && m.UserId == userId && (m.BuildingId == building.Id || m.BuildingId == rootId));
        }

        /// <summary>
        /// Bir binada halihazırda resmi apartman/site yönetim kurulu veya aktif yönetici kurulumu olup olmadığını kontrol eder.
        /// Emlakçı, müteahhit (henüz yönetim atamadan) veya bireysel malik/kiracı tarafından açılmış kayıtlarda false döner.
        /// </summary>
        public static async Task<bool> HasActiveFacilityManagementBoardAsync(ApplicationDbContext db, Building building)
        {
            int rootId = building.ParentBuildingId ?? building.Id;
            if (building.HousingComplexId.HasValue)
            {
                bool hasComplexMgmt = await db.HousingComplexes.AsNoTracking()
                    .AnyAsync(c => c.Id == building.HousingComplexId.Value && !c.IsDeleted
                        && (c.ManagementCompanyId.HasValue || !string.IsNullOrWhiteSpace(c.Subdomain)));
                if (hasComplexMgmt) return true;
            }

            if (await db.BuildingManagers.AsNoTracking()
                .AnyAsync(m => m.IsActive && (m.BuildingId == building.Id || m.BuildingId == rootId)))
            {
                return true;
            }

            if (await db.BuildingExpenses.AsNoTracking()
                .AnyAsync(e => !e.IsDeleted && !e.IsArchived && (e.BuildingId == building.Id || e.BuildingId == rootId)))
            {
                return true;
            }

            if (building.OnboardingStep >= 2 && !string.IsNullOrWhiteSpace(building.ManagerUserId))
            {
                var mgrUser = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == building.ManagerUserId);
                if (mgrUser != null)
                {
                    var mods = RoleLandingHelper.ParseModules(mgrUser.ActiveModules);
                    if (mods.Contains("facility")) return true;

                    bool isMgrRole = await (from ur in db.UserRoles.AsNoTracking()
                                            join r in db.Roles.AsNoTracking() on ur.RoleId equals r.Id
                                            where ur.UserId == mgrUser.Id
                                               && (r.Name == "BinaYoneticisi" || r.Name == "Admin" || r.Name == "SuperAdmin")
                                            select ur).AnyAsync();
                    if (isMgrRole) return true;
                }
            }

            return false;
        }

        public static async Task<(bool created, string message)> CreateOrFindUnitOwnershipClaimAsync(
            ApplicationDbContext db,
            BuildingUnit unit,
            Building building,
            ApplicationUser requester)
        {
            if (string.IsNullOrWhiteSpace(unit.OwnerUserId) || unit.OwnerUserId == requester.Id)
            {
                return (false, "Dairede onay gerektiren farklı bir sahip bulunmuyor.");
            }

            var existingPending = await db.ApprovalRequests
                .FirstOrDefaultAsync(r => !r.IsDeleted
                    && r.RequestType == "UNIT_OWNERSHIP_CLAIM"
                    && r.TargetEntityName == "BuildingUnit"
                    && r.TargetEntityId == unit.Id
                    && r.RequestedByUserId == requester.Id
                    && r.Status == "PENDING");
            if (existingPending != null)
            {
                return (false, $"'{building.Name} - {unit.DoorNumber}' dairesi için ilk mülk sahibine gönderilmiş onay talebiniz zaten bekliyor.");
            }

            string reqName = GetPersonalFullName(requester);
            string contactHint = MaskContactHint(requester.Email, requester.PhoneNumber);
            var payloadObj = new
            {
                buildingName = building.Name ?? "Bina",
                doorNumber = unit.DoorNumber ?? "-",
                requesterName = reqName,
                requesterContact = contactHint
            };
            var payloadJson = System.Text.Json.JsonSerializer.Serialize(payloadObj);

            var claim = new ApprovalRequest
            {
                BuildingId = building.Id,
                RequestedByUserId = requester.Id,
                RequestType = "UNIT_OWNERSHIP_CLAIM",
                TargetEntityName = "BuildingUnit",
                TargetEntityId = unit.Id,
                PayloadJson = payloadJson,
                Reason = $"{reqName} ({contactHint}), '{building.Name} - {unit.DoorNumber}' dairesi için Mülk & Kiracı Takibi bağlantı onayı talep etti.",
                Status = "PENDING",
                RequiredApprovals = 1,
                ApprovalCount = 0,
                CreatedAt = DateTime.UtcNow
            };
            db.ApprovalRequests.Add(claim);

            db.UserNotifications.Add(new UserNotification
            {
                ApplicationUserId = unit.OwnerUserId,
                Title = $"Daire Bağlantı Onayı: {building.Name} - {unit.DoorNumber}",
                Message = $"{reqName} ({contactHint}) bu daire için Mülk & Kiracı Takibi bağlantısı istiyor. Bu kişi siz misiniz / onaylıyor musunuz?",
                LinkUrl = "/Landlord/Dashboard",
                CreatedAt = DateTime.UtcNow
            });

            await db.SaveChangesAsync();
            return (true, $"'{building.Name} - {unit.DoorNumber}' dairesinde kayıtlı bir ilk mülk sahibi bulunduğu için mükerrer kayıt açılmadı; ilk mülk sahibine 'Bu siz misiniz?' onay bildirimi gönderildi.");
        }

        public static async Task<List<UnitOwnershipClaimDto>> GetPendingUnitOwnershipClaimsForOwnerAsync(
            ApplicationDbContext db,
            string ownerUserId,
            List<int>? scopedBuildingIds = null)
        {
            var ownedUnitIdsQuery = db.BuildingUnits.AsNoTracking()
                .Where(u => u.OwnerUserId == ownerUserId);
            if (scopedBuildingIds != null)
            {
                ownedUnitIdsQuery = ownedUnitIdsQuery.Where(u => scopedBuildingIds.Contains(u.BuildingId));
            }
            var ownedUnitIds = await ownedUnitIdsQuery.Select(u => u.Id).ToListAsync();
            if (!ownedUnitIds.Any()) return new List<UnitOwnershipClaimDto>();

            var claims = await db.ApprovalRequests.AsNoTracking()
                .Where(r => !r.IsDeleted
                    && r.RequestType == "UNIT_OWNERSHIP_CLAIM"
                    && r.TargetEntityName == "BuildingUnit"
                    && r.Status == "PENDING"
                    && ownedUnitIds.Contains(r.TargetEntityId))
                .OrderByDescending(r => r.CreatedAt)
                .ToListAsync();

            return ParseClaimDtos(claims);
        }

        public static async Task<List<UnitOwnershipClaimDto>> GetOutgoingUnitOwnershipClaimsAsync(
            ApplicationDbContext db,
            string requesterUserId)
        {
            var claims = await db.ApprovalRequests.AsNoTracking()
                .Where(r => !r.IsDeleted
                    && r.RequestType == "UNIT_OWNERSHIP_CLAIM"
                    && r.TargetEntityName == "BuildingUnit"
                    && r.RequestedByUserId == requesterUserId
                    && (r.Status == "PENDING" || r.Status == "REJECTED"))
                .OrderByDescending(r => r.CreatedAt)
                .Take(5)
                .ToListAsync();

            return ParseClaimDtos(claims);
        }

        private static List<UnitOwnershipClaimDto> ParseClaimDtos(List<ApprovalRequest> claims)
        {
            var list = new List<UnitOwnershipClaimDto>();
            foreach (var c in claims)
            {
                string bName = "Bina", door = "-", reqName = "Kullanıcı", hint = "";
                try
                {
                    using var doc = System.Text.Json.JsonDocument.Parse(string.IsNullOrWhiteSpace(c.PayloadJson) ? "{}" : c.PayloadJson);
                    var root = doc.RootElement;
                    if (root.TryGetProperty("buildingName", out var bn)) bName = bn.GetString() ?? bName;
                    if (root.TryGetProperty("doorNumber", out var dn)) door = dn.GetString() ?? door;
                    if (root.TryGetProperty("requesterName", out var rn)) reqName = rn.GetString() ?? reqName;
                    if (root.TryGetProperty("requesterContact", out var rc)) hint = rc.GetString() ?? hint;
                }
                catch { }
                list.Add(new UnitOwnershipClaimDto
                {
                    RequestId = c.Id,
                    BuildingId = c.BuildingId,
                    UnitId = c.TargetEntityId,
                    BuildingName = bName,
                    DoorNumber = door,
                    RequesterName = reqName,
                    RequesterContactHint = hint,
                    Status = c.Status,
                    CreatedAt = c.CreatedAt
                });
            }
            return list;
        }

        public static async Task<(bool success, string message)> DecideUnitOwnershipClaimAsync(
            ApplicationDbContext db,
            int requestId,
            string deciderUserId,
            bool isAdmin,
            bool approve)
        {
            var claim = await db.ApprovalRequests
                .FirstOrDefaultAsync(r => !r.IsDeleted && r.Id == requestId && r.RequestType == "UNIT_OWNERSHIP_CLAIM");
            if (claim == null || claim.Status != "PENDING")
            {
                return (false, "Onay bekleyen daire bağlantı talebi bulunamadı.");
            }

            var unit = await db.BuildingUnits
                .Include(u => u.Building)
                .FirstOrDefaultAsync(u => u.Id == claim.TargetEntityId);
            if (unit == null)
            {
                claim.Status = "REJECTED";
                await db.SaveChangesAsync();
                return (false, "İlgili daire kaydı bulunamadı.");
            }

            if (!isAdmin && unit.OwnerUserId != deciderUserId)
            {
                return (false, "Bu daire bağlantı talebini yalnızca mevcut kayıtlı mal sahibi onaylayabilir veya reddedebilir.");
            }

            if (approve)
            {
                var requester = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == claim.RequestedByUserId);
                unit.OwnerUserId = claim.RequestedByUserId;
                if (requester != null)
                {
                    unit.OwnerName = GetPersonalFullName(requester);
                    if (!string.IsNullOrWhiteSpace(requester.Email)) unit.OwnerEmail = requester.Email;
                    if (!string.IsNullOrWhiteSpace(requester.PhoneNumber)) unit.OwnerPhone = requester.PhoneNumber;
                }

                await EnsureLinkedPrivatePropertyForUnitAsync(db, unit, claim.RequestedByUserId);

                claim.Status = "EXECUTED";
                claim.ApprovalCount = 1;
                claim.ApprovedByJson = System.Text.Json.JsonSerializer.Serialize(new[] { deciderUserId });
                claim.ExecutedAt = DateTime.UtcNow;

                db.UserNotifications.Add(new UserNotification
                {
                    ApplicationUserId = claim.RequestedByUserId,
                    Title = $"Daire Talebi Onaylandı: {unit.Building?.Name} - {unit.DoorNumber}",
                    Message = $"İlk mülk sahibi talebinizi onayladı. '{unit.Building?.Name} - {unit.DoorNumber}' dairesi artık Mülk & Kiracı Takibinizde aktif!",
                    LinkUrl = "/Landlord/Dashboard",
                    CreatedAt = DateTime.UtcNow
                });
                await db.SaveChangesAsync();
                return (true, $"Talep onaylandı ve '{unit.Building?.Name} - {unit.DoorNumber}' dairesi talep eden hesaba bağlandı.");
            }
            else
            {
                claim.Status = "REJECTED";
                claim.ExecutedAt = DateTime.UtcNow;
                db.UserNotifications.Add(new UserNotification
                {
                    ApplicationUserId = claim.RequestedByUserId,
                    Title = $"Daire Talebi Reddedildi: {unit.Building?.Name} - {unit.DoorNumber}",
                    Message = $"'{unit.Building?.Name} - {unit.DoorNumber}' için gönderdiğiniz bağlantı talebi mevcut mülk sahibi tarafından onaylanmadı.",
                    LinkUrl = "/Landlord/Dashboard",
                    CreatedAt = DateTime.UtcNow
                });
                await db.SaveChangesAsync();
                return (true, "Talep reddedildi ve karşı tarafa bilgi verildi.");
            }
        }
    }
}
