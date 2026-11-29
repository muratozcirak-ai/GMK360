using System;
using System.Collections.Generic;
using GMK360.Core.Entities;

namespace GMK360.Web.Models
{
    public class UnitPhotoItem
    {
        public int Id { get; set; }
        public string Url { get; set; } = string.Empty;
        public string RoomTag { get; set; } = "Genel";
    }

    public class BuildingSelectOption
    {
        public int BuildingId { get; set; }
        public string DisplayName { get; set; } = string.Empty;
    }

    public class LandlordDashboardViewModel
    {
        public List<Property> Properties { get; set; } = new List<Property>();
        public List<BuildingUnit> Units { get; set; } = new List<BuildingUnit>();
        public List<BuildingSelectOption> AvailableBuildings { get; set; } = new List<BuildingSelectOption>();

        // Portföy İstatistikleri
        public int TotalAssetsCount => UnitCards.Count;
        public int DistinctBuildingsCount { get; set; }
        public int RentedUnitsCount { get; set; }
        public int VacantUnitsCount { get; set; }
        public decimal TotalExpectedRent { get; set; }
        public decimal TotalCollectedRent { get; set; }
        public decimal TotalPendingRent { get; set; }

        // Binaların Yönetimlerinden Bu Ev Sahibine Gelen Demirbaş & Aidat Borçları
        public decimal TotalBuildingDebts { get; set; }
        public decimal TotalCapExPaidForTaxDeduction { get; set; } // GMSİ Gerçek Gider İndirimi matrahı

        // Her Mülkün / Dairenin Durum Kartı
        public List<LandlordUnitCardViewModel> UnitCards { get; set; } = new List<LandlordUnitCardViewModel>();
    }

    public class LandlordUnitCardViewModel
    {
        public int? UnitId { get; set; }
        public int? PropertyId { get; set; }
        public int BuildingId { get; set; }
        public string Title { get; set; } = string.Empty;
        public string BuildingName { get; set; } = string.Empty;
        public string BuildingAddress { get; set; } = string.Empty;
        public string BlockAndDoor { get; set; } = string.Empty;
        public string Category { get; set; } = "Daire"; // Daire, Dukkan
        public string Layout { get; set; } = string.Empty; // 3+1, 2+1
        public double SquareMeters { get; set; }
        public double NetSquareMeters { get; set; }
        public string? FacadeDirection { get; set; }
        public string? FloorName { get; set; }
        public string? DistrictName { get; set; }
        public string? NeighborhoodName { get; set; }
        public bool CanManageBuilding { get; set; }
        public List<string> PhotoUrls { get; set; } = new List<string>();
        public List<UnitPhotoItem> PhotoItems { get; set; } = new List<UnitPhotoItem>();
        
        // Kiracı & Sözleşme Bilgileri
        public bool IsRented { get; set; }
        public int? ActiveContractId { get; set; }
        public string? TenantName { get; set; }
        public string? TenantPhone { get; set; }
        public string? TenantEmail { get; set; }
        public string? PayeeIban { get; set; }
        public decimal MonthlyRent { get; set; }
        public decimal CollectedRentThisMonth { get; set; }
        public DateTime? LastRentPaidDate { get; set; }
        public int RentDueDay { get; set; } = 5;
        public bool IsRentPaidThisMonth { get; set; }
        public int OverdueDays { get; set; }
        public DateTime? ContractStartDate { get; set; }
        public DateTime? ContractEndDate { get; set; }
        public bool IsNotaryApproved { get; set; }

        // Bina Yönetimi Carisi (Bu daire için yönetimin kestiği borçlar)
        public decimal BuildingDebtAmount { get; set; }
        public string? BuildingDebtDescription { get; set; }
        public decimal PaidCapExAmount { get; set; }

        // Daire İçi Demirbaş Zimmeti & Fiziki Teslim Durumu
        public List<SpaceFixture> PrivateFixtures { get; set; } = new List<SpaceFixture>();
        public List<SpaceFixture> ConditionFixtures { get; set; } = new List<SpaceFixture>();
        public List<SpaceFixture> MeterFixtures { get; set; } = new List<SpaceFixture>();
        public string? MeterElectric { get; set; }
        public string? MeterWater { get; set; }
        public string? MeterGas { get; set; }
        public string? PaintConditionSummary { get; set; }

        // Emlak İlanı Durumu
        public bool HasActiveListing { get; set; }
        public int? LinkedPropertyId { get; set; }
        public ListingState? LinkedListingState { get; set; }
        public string? LinkedListingTitle { get; set; }
    }
}
