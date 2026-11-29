using System;
using System.Collections.Generic;
using GMK360.Core.Entities;

namespace GMK360.Web.Models
{
    public class AgendaEvent
    {
        public DateTime Date { get; set; }
        public string Title { get; set; }
        public string PropertyName { get; set; }
        public decimal Amount { get; set; }
        public bool IsIncome { get; set; }
        public string IconClass { get; set; }
        public string ColorClass { get; set; }
        public string StatusText { get; set; }
    }

    public class FinancialAgendaViewModel
    {
        public decimal TotalExpectedRentThisMonth { get; set; }
        public decimal TotalExpensesThisMonth { get; set; }
        public decimal NetCashFlow => TotalExpectedRentThisMonth - TotalExpensesThisMonth;

        public List<AgendaEvent> UpcomingEvents { get; set; } = new List<AgendaEvent>();
    }

    public class HouseholdBillItem
    {
        public int Id { get; set; }
        public int PropertyId { get; set; }
        public string PropertyTitle { get; set; } = string.Empty;
        public string Category { get; set; } = string.Empty; // Kira, Aidat, Elektrik, Doğalgaz, Su, İnternet / TV, Cep Telefonu, Çocuk Eğitim / Kurs, Kredi / Sigorta, Diğer Sabit Gider
        public string Title { get; set; } = string.Empty; // Örn: Mutfak Doğalgaz (İGDAŞ), Kızımın Kursu, GSM
        public string SubscriberNo { get; set; } = string.Empty;
        public int DueDayOfMonth { get; set; } = 15;
        public DateTime DueDateThisMonth { get; set; }
        public int DaysUntilDue { get; set; }
        public decimal EstimatedMonthlyAmount { get; set; }
        public decimal? LastPaidAmount { get; set; }
        public bool IsPaidThisMonth { get; set; }
        public DateTime? PaidDateThisMonth { get; set; }
        public string UrgencyStatus { get; set; } = "Planlandı"; // Gecikti, Bugün Son Gün, Yaklaşıyor, Planlandı, Ödendi
        public string UrgencyBadgeClass { get; set; } = "bg-primary bg-opacity-10 text-primary";
        public string IconClass { get; set; } = "ph-receipt";
        public string BadgeColor { get; set; } = "primary";
        public string ProviderName { get; set; } = string.Empty;
        public bool IsFromTenancyContract { get; set; }
        public bool IsIncome { get; set; }
        public bool HasVariableDay { get; set; }
        public string? VarianceNote { get; set; }
        public decimal? VarianceAmount =>
            (IsPaidThisMonth && EstimatedMonthlyAmount > 0 && LastPaidAmount.HasValue && LastPaidAmount.Value != EstimatedMonthlyAmount)
                ? LastPaidAmount.Value - EstimatedMonthlyAmount
                : null;
    }

    public class HouseholdRepairItem
    {
        public string IssueTitle { get; set; } = string.Empty; // Örn: Kombi Petek Temizliği, Mutfak Bataryası Kaçağı
        public string Category { get; set; } = string.Empty; // Tesisat, Kombi, Boya
        public string UrgencyLevel { get; set; } = "Normal"; // Acil, Bu Hafta, Sezonluk
        public string SuggestedActionUrl { get; set; } = "/Usta"; // GMK360 Usta Çağır Köprüsü
        public string ActionButtonText { get; set; } = "Usta Teklifi Al";
    }

    public class HouseholdBudgetCockpitViewModel
    {
        public bool IsSingleApartmentFreeUser { get; set; } = true;
        public string ApartmentName { get; set; } = "Evim";
        public int? SelectedPropertyId { get; set; }
        public string CurrentPeriodLabel { get; set; } = string.Empty;
        public bool HasSavedItems { get; set; }
        public decimal TotalMonthlyBills => Bills.Where(b => !b.IsIncome).Sum(b => b.EstimatedMonthlyAmount);
        public decimal PaidBillsThisMonth => Bills.Where(b => !b.IsIncome && b.IsPaidThisMonth).Sum(b => b.LastPaidAmount ?? b.EstimatedMonthlyAmount);
        public decimal RemainingBillsThisMonth => Bills.Where(b => !b.IsIncome && !b.IsPaidThisMonth).Sum(b => b.EstimatedMonthlyAmount);
        public int OverdueCount => Bills.Count(b => !b.IsIncome && !b.IsPaidThisMonth && !b.HasVariableDay && b.DaysUntilDue < 0);
        public int DueSoonCount => Bills.Count(b => !b.IsIncome && !b.IsPaidThisMonth && !b.HasVariableDay && b.DaysUntilDue >= 0 && b.DaysUntilDue <= 5);
        public decimal TotalExpectedIncomeThisMonth => Bills.Where(b => b.IsIncome).Sum(b => b.EstimatedMonthlyAmount);
        public decimal ReceivedIncomeThisMonth => Bills.Where(b => b.IsIncome && b.IsPaidThisMonth).Sum(b => b.LastPaidAmount ?? b.EstimatedMonthlyAmount);
        public decimal IncomeVarianceThisMonth => Bills
            .Where(b => b.IsIncome && b.IsPaidThisMonth && b.EstimatedMonthlyAmount > 0 && b.LastPaidAmount.HasValue)
            .Sum(b => b.LastPaidAmount!.Value - b.EstimatedMonthlyAmount);
        public decimal NetPlannedBalance => TotalExpectedIncomeThisMonth - TotalMonthlyBills;
        public decimal NetActualBalance => ReceivedIncomeThisMonth - PaidBillsThisMonth;
        public int IncomeCount => Bills.Count(b => b.IsIncome);
        public int ReceivedIncomeCount => Bills.Count(b => b.IsIncome && b.IsPaidThisMonth);
        public decimal WinterHeatingForecast => Bills.Where(b => !b.IsIncome && (b.Category == "Doğalgaz" || b.Category == "Elektrik")).Sum(b => b.EstimatedMonthlyAmount) * 1.65m;
        public string SeasonalAdvice { get; set; } = "Kış sezonu yaklaşıyor: Kombi ve petek temizliği ile faturanızda %20-25 tasarruf sağlayabilirsiniz.";

        public List<HouseholdBillItem> Bills { get; set; } = new List<HouseholdBillItem>();
        public List<HouseholdRepairItem> ActiveRepairNeeds { get; set; } = new List<HouseholdRepairItem>();
    }

    public class DigitalHomeDashboardViewModel
    {
        public IEnumerable<Property> Properties { get; set; } = new List<Property>();
        public FinancialAgendaViewModel FinancialAgenda { get; set; } = new FinancialAgendaViewModel();
        public HouseholdBudgetCockpitViewModel HouseholdBudget { get; set; } = new HouseholdBudgetCockpitViewModel();
    }
}

