using System;

namespace GMK360.Core.DTOs.Construction
{
    public class ProjectRentPolicyDto
    {
        // 🏠 Daire Politikası
        public decimal FlatRelocationFee { get; set; } = 0m;
        public decimal FlatMonthlyRent { get; set; } = 0m;
        public DateTime? FlatStartDate { get; set; }
        public DateTime? FlatEndDate { get; set; }
        public int FlatPaymentDay { get; set; } = 5;
        public int FlatGraceDays { get; set; } = 3;

        // 🏢 Dükkan Politikası
        public decimal ShopRelocationFee { get; set; } = 0m;
        public decimal ShopMonthlyRent { get; set; } = 0m;
        public DateTime? ShopStartDate { get; set; }
        public DateTime? ShopEndDate { get; set; }
        public int ShopPaymentDay { get; set; } = 5;
        public int ShopGraceDays { get; set; } = 3;

        // ====================================================================
        // 1. SAYFA (KÜNYE): İLK KABUL EVRAKLARI, DÖNÜŞÜM SEBEBİ & KAROT FİLTRESİ
        // ====================================================================
        public string? ExistingBuildingName { get; set; }
        public string BuildingOrderType { get; set; } = ""; // Ayrık Nizam, Tek Yandan Bitişik Nizam, İki Yandan Bitişik Nizam
        public int OwnerPreConsensusRate { get; set; } = 0; // Malik Ön Uzlaşı Oranı (%)
        public string TransformationReason { get; set; } = ""; // 6306_RiskliYapi, 6306_TeknikKusur, KarotSaglam_CevreUyum, KarotSaglam_EkonomikDegil, KarotSaglam_ImarYenileme, Rezerv_OzelAlan, KatKarsiligi_Normal
        public string CoreSampleStatus { get; set; } = ""; // HenuzAlinmadi, RiskliYapiCikti, SaglamCikti, EskiYenilenmeli
        public bool TechRiskRebarCorrosion { get; set; }
        public bool TechRiskStirrupHook { get; set; }
        public bool TechRiskWeakSoil { get; set; }
        public bool TechRiskStructuralIrregularity { get; set; }
        public string? ImarCapiDocumentUrl { get; set; }
        public string? KararDefteriDocumentUrl { get; set; }
        public string? KarotDocumentUrl { get; set; }
        public string? ApplicantIdDocumentUrl { get; set; }
        public string? ExistingProjectDocumentUrl { get; set; }

        // Lisanslı Kuruluş & İlk Kabul "Var mı / Yok mu?" Tikli Evrak Kontrolü ("Var", "TalepEdilecek", "Muaf", "")
        public string DocCheckTapuTakbis { get; set; } = "";
        public string DocCheckApplicantId { get; set; } = "";
        public string DocCheckExistingProjects { get; set; } = "";
        public string DocCheckKararDefteri { get; set; } = "";
        public string DocCheckImarCapi { get; set; } = "";
        public string DocCheckKarotReport { get; set; } = "";
        public string DocCheckGroundAndPhotos { get; set; } = "";

        // 2. SAYFA KARAR KAPISI (Ön Tahmin -> İmar Durumu Talebi -> Teklif Kararı)
        public string FeasibilityDecisionStage { get; set; } = ""; // ImarTalepEdildi, BeklemeyeAlindi, TeklifeUygun, TeklifeUygunDegil
        public string? FeasibilityDecisionNote { get; set; }
        public DateTime? FeasibilityDecisionAt { get; set; }

        // RESMİ İMAR DURUMU BELGESİ (ÇAP) DEĞİŞMEZ KATI KURALLAR TABLOSU
        public bool HasOfficialImarRules { get; set; }
        public string? ImarMunicipality { get; set; }
        public string? ImarDocumentNo { get; set; }
        public DateTime? ImarDocumentDate { get; set; }
        public string? ImarFunctionType { get; set; }
        public decimal? ImarHmaxMeters { get; set; }
        public int? ImarMaxFloors { get; set; }
        public decimal? ImarFrontSetback { get; set; }
        public decimal? ImarSideSetback { get; set; }
        public decimal? ImarRearSetback { get; set; }
        public decimal? ImarMaxBuildingDepth { get; set; }
        public bool ImarGroundCommercialRequired { get; set; }
        public string? ImarBasementEmsalNote { get; set; }
        public string? ImarPlanNotes { get; set; }

        // ====================================================================
        // 2. SAYFA (HIZLI ÖN ETÜD): TERAZİ & DÜKKAN / KİRA SİMÜLASYONU
        // ====================================================================
        public decimal ParcelFrontWidth { get; set; } = 0m;
        public decimal ParcelDepth { get; set; } = 0m;
        public decimal PreFrontSetback { get; set; } = 5m;
        public decimal PreRearSetback { get; set; } = 5m;
        public decimal PreLeftSetback { get; set; } = 3m;
        public decimal PreRightSetback { get; set; } = 3m;
        public string EntryPartnershipMode { get; set; } = "Tek"; // "Tek" veya "Ortakli"
        public decimal CompanyPartnershipSharePercent { get; set; } = 100m;

        public int UnitsPerFloor { get; set; } = 0;
        public int BasementFloors { get; set; } = 0;
        public decimal CoreLossSqm { get; set; } = 0m;
        public bool HasGroundCommercialFloor { get; set; } = false;
        public int OwnerGivenApartments { get; set; } = 0;
        public decimal OwnerSharePercent { get; set; } = 0m;
        public decimal FirmUnitCostPerSqm { get; set; } = 0m;
        public int PlannedNewShops { get; set; } = 0;
        public int OwnerGivenShops { get; set; } = 0;
        public decimal EstimatedShopSalePrice { get; set; } = 0m;
        public bool IncludeRentInFeasibility { get; set; } = false;
        public int RentDurationMonths { get; set; } = 0;

        // ====================================================================
        // 3. SAYFA (DETAYLI İNCELEME): 5 BOYUTLU RÖNTGEN & GO/NO-GO KARAR MASASI
        // ====================================================================
        // 1) İmar & Kapasite
        public decimal OnayliEmsal { get; set; } = 2.00m;
        public decimal TabanOturumuTaks { get; set; } = 0.35m;
        public int TargetFlatGrossSqm { get; set; } = 100;

        // 2) Hukuki & Malik Taraması
        public string TitleDeedEncumbranceStatus { get; set; } = "Temiz"; // Temiz, BankaIpotegiVar, KamuHacziSerhVar
        public string InheritanceStatus { get; set; } = "SorunYok"; // SorunYok, VerasetBekliyor, MirascilarKavgaliDavali
        public string HostileOwnerStatus { get; set; } = "TamUzlasi"; // TamUzlasi, SaltCogunlukHazir, ArizaMalikVar
        public string? LegalCheckNotes { get; set; }

        // 3) Saha, Komşu Bina & Bitişik Nizam / Yıkım & İksa Keşfi
        public string AdjacentBuildingRisk { get; set; } = "TekYandanBitisik"; // AyrikRiskYok, TekYandanBitisik, IkiYandanBitisikEskiBina
        public int AdjacentBuildingAge { get; set; } = 0;
        public string ShoringRequirement { get; set; } = "KuyuTemel"; // Gerekmez, KuyuTemel, MiniKazikAnkrajliIksa
        public decimal EstimatedShoringCost { get; set; } = 0m;
        public string StreetLogisticsStatus { get; set; } = "GenisSokakUygun"; // GenisSokakUygun, DarSokakOzelEkipman, CokDarTrafikIzniZor
        public string DemolitionExecutionMode { get; set; } = "DisaridanYikimFirmasi"; // DisaridanYikimFirmasi, KendiBunyemizde
        public bool RequireDemolitionShield { get; set; } = false;
        public decimal DemolitionExtraPolicyCost { get; set; } = 0m;
        public string DemolitionDealType { get; set; } = "Belirlenmedi"; // Belirlenmedi, KafaKafaya, UsteGelir, UsteMaliyet, KendiBunyemizde
        public decimal DemolitionNetAmount { get; set; } = 0m;

        // 4) Zemin, İstinat ve Kazık Risk Masası
        public string LandSlopeStatus { get; set; } = "DuzArsa"; // DuzArsa, MeyilliSevliArsa
        public decimal RetainingWallHeightMeters { get; set; } = 0m;
        public decimal EstimatedRetainingWallCost { get; set; } = 0m;
        public string SoilBearingStatus { get; set; } = "SaglamKaya"; // SaglamKaya, YumusakBalcikSivilasma
        public int EstimatedPileCount { get; set; } = 0;
        public decimal EstimatedPilingCost { get; set; } = 0m;
        public string GroundwaterStatus { get; set; } = "SuYok"; // SuYok, YuksekSuSeviyesi
        public decimal EstimatedGroundwaterCost { get; set; } = 0m;
        public string ExtraGroundCostPayer { get; set; } = "ArsaSahipleriIlePaylasilir"; // ArsaSahipleriIlePaylasilir, TamamiMaliklereAit, MuteahhitUstlenir

        // 5) Belediye Yıkım İzni & Karot Analizi
        public string CoreTestStatus { get; set; } = "RiskliYapi6306Uygun"; // RiskliYapi6306Uygun, HenuzKarotAlinmadi, BinaSaglamYikimRiskli
        public string RegionalHarmonyStatus { get; set; } = "CevreIleUyumluKatArtisiVar"; // CevreIleUyumluKatArtisiVar, MevcutKatKorunuyor, ImarKaybiRiskiVar

        // Nihai GO / NO-GO Kararı ve Teklif & Şartname Kalkanı
        public string GoNoGoDecision { get; set; } = "ConditionalGo"; // Go, ConditionalGo, NoGo
        public string? ContractShieldClauses { get; set; }
        public decimal BankGuaranteeRate { get; set; } = 10m;

        // 7. Bölüm: Proje Genel Karakteri & AutoCAD Çizim Ön Bilgisi
        public bool HasClosedParking { get; set; } = true;
        public bool HasShelter { get; set; } = true;
        public bool HasUnitStorage { get; set; } = false;
        public bool HasChildPlayground { get; set; } = false;
        public string? ProjectCharacterNotes { get; set; }

        // 2. Evre (Anlaşma Yapıldı): Çizim Şartnamesi & Mimar Talimatı
        public string? DesignUnitMixBrief { get; set; }
        public string? ArchitectContactBrief { get; set; }
        public bool IsDesignBriefApproved { get; set; } = false;

        // 1. Evre -> 2. Sözleşmeler Masası: Düzenlenebilir Kat Karşılığı Sözleşme Taslağı
        public string? ContractTitle { get; set; }
        public string? ContractNotaryPlace { get; set; }
        public int ContractLicenseMonths { get; set; } = 6;
        public int ContractOccupancyExtraMonths { get; set; } = 6;
        public decimal ContractDelayPenaltyPerFlat { get; set; } = 3000m;
        public string? ContractDeedTransferSchedule { get; set; }
        public string? ContractDeliveryAndPenaltyClause { get; set; }
        public string? Contract6306AndSupportClause { get; set; }
        public string? ContractTechnicalSpecSummary { get; set; }
        public string? ContractGeneralTermsClause { get; set; }
        public string? ContractLawyerApprovalNote { get; set; }
        public DateTime? ContractDraftSavedAt { get; set; }

        // 3. Evre (Aktif Şantiye): Adım Adım Operasyon Durumu (Sıfır Mokap)
        public string ActiveSiteStepCode { get; set; } = "";
        public List<string> CompletedSiteStepCodes { get; set; } = new List<string>();
        public Dictionary<string, SiteStepLiveStateDto> SiteStepLiveStates { get; set; } = new Dictionary<string, SiteStepLiveStateDto>();
        public List<SiteFieldLogDto> SiteFieldLogs { get; set; } = new List<SiteFieldLogDto>();
    }

    public class SiteStepLiveStateDto
    {
        public string? AssignedTeamOrFirm { get; set; }
        public string? MaterialOrderNote { get; set; }
        public bool CrewCalled { get; set; }
        public bool MaterialOrdered { get; set; }
        public string? FieldNotes { get; set; }
        public DateTime? StartedAt { get; set; }
        public DateTime? CompletedAt { get; set; }
    }

    public class SiteFieldLogDto
    {
        public string LogType { get; set; } = "";
        public string Title { get; set; } = "";
        public string Assignee { get; set; } = "";
        public string RootCause { get; set; } = "";
        public decimal ExtraCost { get; set; }
        public int DelayDays { get; set; }
        public string? BlamedTeam { get; set; }
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }
}
