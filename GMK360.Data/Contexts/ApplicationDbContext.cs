using GMK360.Core.Entities;
using GMK360.Core.Entities.Auditing;
using System.Reflection;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Text.Json;
using GMK360.Core.Entities.Construction;
using GMK360.Core.Entities.Construction.Workflows;
using GMK360.Core.Entities.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace GMK360.Data.Contexts
{
    public class ApplicationDbContext : IdentityDbContext<ApplicationUser, ApplicationRole, string>
    {
        // Konum (Lokasyon) Tablolar?
        // Financial Settings
        public DbSet<PaymentSetting> PaymentSettings { get; set; }
        public DbSet<GMK360.Core.Entities.AgencyWebSettings> AgencyWebSettings { get; set; }
        public DbSet<GMK360.Core.Entities.Marketplace.MarketplaceJob> MarketplaceJobs { get; set; }
        public DbSet<GMK360.Core.Entities.Marketplace.MarketplaceBid> MarketplaceBids { get; set; }

        public DbSet<Country> Countries { get; set; }
        public DbSet<City> Cities { get; set; }
        public DbSet<District> Districts { get; set; }
        public DbSet<Neighborhood> Neighborhoods { get; set; }
        public DbSet<Street> Streets { get; set; }
        public DbSet<Complex> Complexes { get; set; }
        public DbSet<ComplexBlock> ComplexBlocks { get; set; }
        public DbSet<NeighborhoodPOI> NeighborhoodPOIs { get; set; }
        public DbSet<LocalProfessional> LocalProfessionals { get; set; }
        public DbSet<NeighboringArea> NeighboringAreas { get; set; }

        public DbSet<AuditLog> AuditLogs { get; set; }
        public DbSet<GMK360.Core.Entities.Construction.Workflows.WorkGroupDefinition> WorkGroupDefinitions { get; set; }

        public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options) : base(options)
        {
        }



        public DbSet<AddressLocation> AddressLocations { get; set; }
        public DbSet<Property> Properties { get; set; }
        public DbSet<DefinitionCategory> DefinitionCategories { get; set; }
        public DbSet<DefinitionValue> DefinitionValues { get; set; }
        public DbSet<Message> Messages { get; set; }
        public DbSet<Offer> Offers { get; set; }
        public DbSet<PropertyFeature> PropertyFeatures { get; set; }
        public DbSet<ComplexFeature> ComplexFeatures { get; set; }
        public DbSet<PropertyPriceHistory> PropertyPriceHistories { get; set; }
        public DbSet<PropertyViewHistory> PropertyViewHistories { get; set; }
        
        public DbSet<Agency> Agencies { get; set; }
        public DbSet<AgencyWebBlock> AgencyWebBlocks { get; set; }
        public DbSet<PropertyImage> PropertyImages { get; set; }
        public DbSet<PropertyTranslation> PropertyTranslations { get; set; }
        public DbSet<ExchangeRate> ExchangeRates { get; set; }
        public DbSet<PropertyReservation> PropertyReservations { get; set; }
        public DbSet<GuestCheckInRecord> GuestCheckInRecords { get; set; }
        public DbSet<Partner> Partners { get; set; }
        
        // Emlak?? Profil (E?DS & Yetki Belgesi)
        public DbSet<AgentProfile> AgentProfiles { get; set; }
        
        // CRM / B2B Lead Tablosu
        public DbSet<B2BLead> B2BLeads { get; set; }

        // Paket ve Abonelik (Aidat) Sistemi
        public DbSet<SubscriptionPackage> SubscriptionPackages { get; set; }
        public DbSet<AgentSubscription> AgentSubscriptions { get; set; }

        // C?zdan & Vitrin Mod?l?
        public DbSet<UserWalletTransaction> UserWalletTransactions { get; set; }
        public DbSet<GMK360.Core.Entities.Marketing.ShowcasePackage> ShowcasePackages { get; set; }

        // Dinamik Kampanyalar (Kay?t ve Giri? Ekran?)
        public DbSet<GMK360.Core.Entities.Marketing.AuthScreenBanner> AuthScreenBanners { get; set; }

        // Sistem Hata/Uyar? Bildirimleri (Admin Onay? Gereken Durumlar)
        public DbSet<SystemIssueTicket> SystemIssueTickets { get; set; }
        public DbSet<SupportTicket> SupportTickets { get; set; }
        public DbSet<PlatformFeedback> PlatformFeedbacks { get; set; }
        public DbSet<SystemEmailSetting> SystemEmailSettings { get; set; }
        
        // Yeni Mimaride Eklenenler
        public DbSet<AgencyConsultant> AgencyConsultants { get; set; }
        
        // --- KAMPANYA VE ?SKONTO MOTORU (FAZ 23) ---
        public DbSet<GMK360.Core.Entities.Marketing.DiscountPolicy> DiscountPolicies { get; set; }
        public DbSet<GMK360.Core.Entities.Marketing.UserDiscount> UserDiscounts { get; set; }
        
        public DbSet<WalletCredit> WalletCredits { get; set; }

        // Genel Sistem Loglar? (Merge, Kritik Silmeler vb.)
        public DbSet<SystemAuditLog> SystemAuditLogs { get; set; }
        public DbSet<ContactMessage> ContactMessages { get; set; }
        public DbSet<SeoSetting> SeoSettings { get; set; }

        public DbSet<UserComparisonNote> UserComparisonNotes { get; set; }
        public DbSet<PropertyFinancialRecord> PropertyFinancialRecords { get; set; }
        public DbSet<TenancyContract> TenancyContracts { get; set; }
        public DbSet<ApiCredential> ApiCredentials { get; set; }
        
        // Yeni Eklenen Dinamik Vergi ve ?deme Kurallar? Mod?l?
        public DbSet<FinancialObligationType> FinancialObligationTypes { get; set; }
        public DbSet<PropertyFinancialSchedule> PropertyFinancialSchedules { get; set; }
        public DbSet<IncomeTaxDeclaration> IncomeTaxDeclarations { get; set; }
        public DbSet<TaxParameter> TaxParameters { get; set; }
        public DbSet<PropertyExpense> PropertyExpenses { get; set; }
        public DbSet<BuildingExpenseShare> BuildingExpenseShares { get; set; }
        public DbSet<InvitationToken> InvitationTokens { get; set; }        
        // Arama Motoru ve ?zolasyon Modeli
        public DbSet<UserFavorite> UserFavorites { get; set; }
        public DbSet<SavedSearch> SavedSearches { get; set; }
        // B2B Network ve Evrensel İhale
        public DbSet<GMK360.Core.Entities.B2B.B2BNetworkContact> B2BNetworkContacts { get; set; }
        public DbSet<GMK360.Core.Entities.B2B.B2BQuoteRequest> B2BQuoteRequests { get; set; }
        public DbSet<GMK360.Core.Entities.B2B.B2BQuoteItem> B2BQuoteItems { get; set; }
public DbSet<GMK360.Core.Entities.B2B.B2BQuoteInviteItem> B2BQuoteInviteItems { get; set; }
        public DbSet<GMK360.Core.Entities.B2B.B2BQuoteInvite> B2BQuoteInvites { get; set; }

        public DbSet<ScrapedProperty> ScrapedProperties { get; set; }
        public DbSet<MarketAnalytics> MarketAnalytics { get; set; }
        public DbSet<ContactLog> ContactLogs { get; set; }
        public DbSet<ConsultantRating> ConsultantRatings { get; set; }

        // Usta/Esnaf ve C?zdan
        public DbSet<ServiceProvider> ServiceProviders { get; set; }
        public DbSet<ServiceCategory> ServiceCategories { get; set; }
        public DbSet<ServiceProviderService> ServiceProviderServices { get; set; }
        public DbSet<ServiceProviderPortfolio> ServiceProviderPortfolios { get; set; }
        public DbSet<ServiceProviderArea> ServiceProviderAreas { get; set; }
        public DbSet<ServiceAppointment> ServiceAppointments { get; set; }
        public DbSet<ServiceProviderRating> ServiceProviderRatings { get; set; }
        public DbSet<WalletWithdrawalRequest> WalletWithdrawalRequests { get; set; }
        public DbSet<ServiceProviderDocument> ServiceProviderDocuments { get; set; }
        public DbSet<WalletTransaction> WalletTransactions { get; set; }

        // Fatura ve Muhasebe
        public DbSet<UserBillingInfo> UserBillingInfos { get; set; }
        public DbSet<InvoiceRecord> InvoiceRecords { get; set; }
        public DbSet<KesilenFatura> KesilenFaturalar { get; set; }

        // KBS Emniyet Entegrasyonu
        public DbSet<KbsFacilitySettings> KbsFacilitySettings { get; set; }

        // B2B Mini CRM ve Ajanda
        public DbSet<CrmContact> CrmContacts { get; set; }
        public DbSet<CrmDemand> CrmDemands { get; set; }
        public DbSet<CrmAppointment> CrmAppointments { get; set; }
        public DbSet<CrmRentalTracking> CrmRentalTrackings { get; set; }

        // B2B Nalbur ve Tedarik?i Teklif Sistemi
        public DbSet<B2bSupplier> B2bSuppliers { get; set; }
        
        // B2B Marketplace (Yeni)
        public DbSet<GMK360.Core.Entities.B2b.B2bCompany> B2bCompanies { get; set; }
        // DefinitionValues kullanılıyor
        public DbSet<GMK360.Core.Entities.B2b.B2bCompanyCategory> B2bCompanyCategories { get; set; }
        public DbSet<GMK360.Core.Entities.B2b.B2bBranch> B2bBranches { get; set; }
        public DbSet<GMK360.Core.Entities.B2b.B2bContact> B2bContacts { get; set; }
        public DbSet<MaterialList> MaterialLists { get; set; }
        public DbSet<MaterialListItem> MaterialListItems { get; set; }
        public DbSet<MaterialListOffer> MaterialListOffers { get; set; }

        // CMS ve Bildirim Sistemi
        public DbSet<Article> Articles { get; set; }
        public DbSet<UserNotification> UserNotifications { get; set; }
        public DbSet<EidsValidationLog> EidsValidationLogs { get; set; }
        
        // M?lk Muhasebesi ve Gider Takibi Mod?l?
        public DbSet<LiabilityType> LiabilityTypes { get; set; }
        public DbSet<PropertyPayment> PropertyPayments { get; set; }
        public DbSet<DigitalDocument> DigitalDocuments { get; set; }
        public DbSet<UtilityCompany> UtilityCompanies { get; set; }
        public DbSet<PropertyLiability> PropertyLiabilities { get; set; }

        public DbSet<UserSubscription> UserSubscriptions { get; set; }
        
        // Tadilat ve ?hale Mod?l? (Renovation Marketplace)
        public DbSet<RenovationRequest> RenovationRequests { get; set; }
        public DbSet<RenovationOffer> RenovationOffers { get; set; }

        // Dijital S?zle?meler Merkezi
        public DbSet<DigitalContract> DigitalContracts { get; set; }

        // Bina ve Site Y?netim Mod?l?
        public DbSet<Building> Buildings { get; set; }
        public DbSet<BuildingUnit> BuildingUnits { get; set; }
        public DbSet<UnitSpace> UnitSpaces { get; set; }
 
        public DbSet<SpaceMeasurement> SpaceMeasurements { get; set; }
        public DbSet<SpaceFixture> SpaceFixtures { get; set; }
        public DbSet<MaterialOption> MaterialOptions { get; set; }
       public DbSet<UnitTemplate> UnitTemplates { get; set; }
        public DbSet<UnitTemplateSpace> UnitTemplateSpaces { get; set; }
        public DbSet<ProjectAmenity> ProjectAmenities { get; set; }
        public DbSet<ProjectAssignment> ProjectAssignments { get; set; }
        public DbSet<BuildingExpense> BuildingExpenses { get; set; }
        public DbSet<BuildingIncome> BuildingIncomes { get; set; }
        public DbSet<BuildingContract> BuildingContracts { get; set; }
        public DbSet<BolgeEkspertizHafizasi> BolgeEkspertizHafizalari { get; set; }
        public DbSet<UnitDebt> UnitDebts { get; set; }
        public DbSet<BuildingAnnouncement> BuildingAnnouncements { get; set; }
        public DbSet<Meeting> Meetings { get; set; }
        public DbSet<DocumentArchive> DocumentArchives { get; set; }

        // Kurumsal Y?netim ?irketi ve Siteler
        public DbSet<ManagementCompany> ManagementCompanies { get; set; }
        public DbSet<HousingComplex> HousingComplexes { get; set; }

        // ?n?aat ve ?antiye Y?netimi (Kentsel D?n???m ERP)
        public DbSet<GMK360.Core.Entities.Construction.AgencyPhonebook> AgencyPhonebooks { get; set; }
        public DbSet<ConstructionProject> ConstructionProjects { get; set; }
        public DbSet<GMK360.Core.Entities.Construction.DemolitionSalvageItem> DemolitionSalvageItems { get; set; }
        public DbSet<GMK360.Core.Entities.Construction.ConstructionProjectExpense> ConstructionProjectExpenses { get; set; }
        public DbSet<GMK360.Core.Entities.Construction.ProjectStakeholder> ProjectStakeholders { get; set; }
        public DbSet<GMK360.Core.Entities.Finance.ProjectCashRequest> ProjectCashRequests { get; set; }
        public DbSet<GMK360.Core.Entities.Logistics.CompanyVehicle> CompanyVehicles { get; set; }
        public DbSet<GMK360.Core.Entities.Logistics.VehicleAssignment> VehicleAssignments { get; set; }
        public DbSet<GMK360.Core.Entities.Logistics.VehicleTask> VehicleTasks { get; set; }
        public DbSet<GMK360.Core.Entities.Logistics.VehicleExpense> VehicleExpenses { get; set; }
        public DbSet<GMK360.Core.Entities.Construction.SiteDailyLog> SiteDailyLogs { get; set; }
        public DbSet<GMK360.Core.Entities.Construction.ProjectManagementInvitation> ProjectManagementInvitations { get; set; }
        public DbSet<GMK360.Core.Entities.B2b.B2BNetworkConnection> B2BNetworkConnections { get; set; }
        public DbSet<GMK360.Core.Entities.Construction.ConstructionBudgetItem> ConstructionBudgetItems { get; set; }
        public DbSet<GMK360.Core.Entities.Construction.ProjectOwner> ProjectOwners { get; set; }
        public DbSet<GMK360.Core.Entities.Construction.ProjectOwnerDebt> ProjectOwnerDebts { get; set; }
        public DbSet<GMK360.Core.Entities.Construction.AgendaRecord> AgendaRecords { get; set; }
          public DbSet<GMK360.Core.Entities.Construction.AgendaItem> AgendaItems { get; set; }
          public DbSet<GMK360.Core.Entities.Construction.AgendaParticipant> AgendaParticipants { get; set; }

        
        public DbSet<GMK360.Core.Entities.Construction.DocumentTemplate> DocumentTemplates { get; set; }

        public DbSet<ConstructionTimesheet> ConstructionTimesheets { get; set; }
        public DbSet<GMK360.Core.Entities.Construction.CostCategory> CostCategories { get; set; }
        public DbSet<GMK360.Core.Entities.Construction.ProjectLegalDocument> ProjectLegalDocuments { get; set; }
        public DbSet<GMK360.Core.Entities.SystemLegalDocumentTemplate> SystemLegalDocumentTemplates { get; set; }
        public DbSet<GMK360.Core.Entities.SystemPhaseTemplate> SystemPhaseTemplates { get; set; }
        public DbSet<GMK360.Core.Entities.ModuleDocumentRule> ModuleDocumentRules { get; set; }
        public DbSet<GMK360.Core.Entities.ModuleDocumentRulePrerequisite> ModuleDocumentRulePrerequisites { get; set; }
        public DbSet<ProjectMaterialCatalog> ProjectMaterialCatalogs { get; set; }
        public DbSet<UnitMaterialSelection> UnitMaterialSelections { get; set; }
        public DbSet<ConstructionTask> ConstructionTasks { get; set; }
        public DbSet<ConstructionTaskInvite> ConstructionTaskInvites { get; set; }
                public DbSet<GMK360.Core.Entities.Construction.Workflows.TaskProgressLog> TaskProgressLogs { get; set; }
        public DbSet<GMK360.Core.Entities.Construction.Workflows.WorkItemSubcontractorContract> WorkItemSubcontractorContracts { get; set; }

        public DbSet<GMK360.Core.Entities.Construction.Workflows.CustomerUnit> CustomerUnits { get; set; }
        public DbSet<GMK360.Core.Entities.Construction.Workflows.CustomerSelection> CustomerSelections { get; set; }
        public DbSet<GMK360.Core.Entities.Construction.Workflows.MasterIsgQuestion> MasterIsgQuestions { get; set; }

        public DbSet<GMK360.Core.Entities.Construction.Workflows.CompanyEquipment> CompanyEquipments { get; set; }
        public DbSet<GMK360.Core.Entities.Construction.Workflows.EquipmentUsageLog> EquipmentUsageLogs { get; set; }





        // MERKEZ DEPO VE DEMİRBAŞLAR (INVENTORY)
        public DbSet<GMK360.Core.Entities.Construction.Warehouse> Warehouses { get; set; }
        public DbSet<GMK360.Core.Entities.Construction.InventoryItem> InventoryItems { get; set; }
        public DbSet<GMK360.Core.Entities.Construction.InventoryTransaction> InventoryTransactions { get; set; }
        public DbSet<GMK360.Core.Entities.Construction.InventoryReceipt> InventoryReceipts { get; set; }
        public DbSet<GMK360.Core.Entities.Construction.InventoryReceiptItem> InventoryReceiptItems { get; set; }
        public DbSet<GMK360.Core.Entities.Construction.AgencyWorker> AgencyWorkers { get; set; }
        public DbSet<GMK360.Core.Entities.Construction.DailyTimesheet> DailyTimesheets { get; set; }
        
        // --- FINANCE & CURRENT ACCOUNTS ---
        public DbSet<GMK360.Core.Entities.Finance.SupplierCurrentAccount> SupplierCurrentAccounts { get; set; }
        public DbSet<GMK360.Core.Entities.Finance.SupplierAccountTransaction> SupplierAccountTransactions { get; set; }
        public DbSet<GMK360.Core.Entities.Finance.SupplierPayment> SupplierPayments { get; set; }

        public DbSet<GMK360.Core.Entities.Finance.SubcontractorContract> SubcontractorContracts { get; set; }
        public DbSet<GMK360.Core.Entities.Finance.SubcontractorHakedis> SubcontractorHakedisler { get; set; }
        public DbSet<GMK360.Core.Entities.Finance.ContractPhase> ContractPhases { get; set; }
        public DbSet<GMK360.Core.Entities.Finance.ProgressPayment> Hakedisler { get; set; }


        public DbSet<GMK360.Core.Entities.Construction.MaterialCatalog> MaterialCatalogs { get; set; }

        // B2B ve Pazaryeri (Marketplace)
        public DbSet<SupplierTradesmanRelation> SupplierTradesmanRelations { get; set; }
        public DbSet<Quotation> Quotations { get; set; }
        public DbSet<MaterialPriceInquiry> MaterialPriceInquiries { get; set; }
        public DbSet<UniversalSurvey> UniversalSurveys { get; set; }
        public DbSet<SupplierCampaign> SupplierCampaigns { get; set; }

        // Evrensel Finans ve ?deme Altyap?s?
        public DbSet<FinancialAccount> FinancialAccounts { get; set; }
        public DbSet<PaymentTransaction> PaymentTransactions { get; set; }
        public DbSet<PlatformCommissionRate> PlatformCommissionRates { get; set; }

        // G?nl?k Kiralama
        public DbSet<Reservation> Reservations { get; set; }
        public DbSet<GuestIdentity> GuestIdentities { get; set; }
        public DbSet<FiatTransaction> FiatTransactions { get; set; }
        public DbSet<ReferenceLog> ReferenceLogs { get; set; }

        // Davet Sistemi
        
        // --- PHASE 7 B?NA Y?NET?M ROLLER? ---
        public DbSet<BuildingManager> BuildingManagers { get; set; }
        public DbSet<ResidencyPeriod> ResidencyPeriods { get; set; }
        public DbSet<ApprovalRequest> ApprovalRequests { get; set; }
        public DbSet<BuildingStaff> BuildingStaffs { get; set; }
        public DbSet<BuildingStaffDocument> BuildingStaffDocuments { get; set; }
        public DbSet<BuildingFixedExpense> BuildingFixedExpenses { get; set; }
        public DbSet<BuildingStaffLeave> BuildingStaffLeaves { get; set; }
        public DbSet<BuildingStaffMonthlyPayroll> BuildingStaffMonthlyPayrolls { get; set; }
        public DbSet<BuildingTaskTicket> BuildingTaskTickets { get; set; }
        
        // --- PHASE 8 GENERIC MEETINGS & SURVEYS ---
        public DbSet<SystemMeeting> SystemMeetings { get; set; }
        public DbSet<SystemMeetingDecision> SystemMeetingDecisions { get; set; }
        public DbSet<BuildingDecisionVote> BuildingDecisionVotes { get; set; }
        public DbSet<BoardDecisionVote> BoardDecisionVotes { get; set; }
        public DbSet<BuildingDecisionAttachment> BuildingDecisionAttachments { get; set; }
        public DbSet<MeetingSurvey> MeetingSurveys { get; set; }
        public DbSet<SurveyOption> SurveyOptions { get; set; }
        public DbSet<SurveyVote> SurveyVotes { get; set; }
        // --- PHASE 4 & PHASE 7 (YASAL Y?NET?M & D?J?TAL KARAR DEFTER?) ---
        public DbSet<LegalAgreement> LegalAgreements { get; set; }
        public DbSet<UserAgreementAcceptance> UserAgreementAcceptances { get; set; }
        public DbSet<SmsTemplate> SmsTemplates { get; set; }
        public DbSet<UserAgenda> UserAgendas { get; set; }
        public DbSet<ManagementDecision> ManagementDecisions { get; set; }
        public DbSet<GlobalObligationRule> GlobalObligationRules { get; set; }

        // PHASE 9: Finance, Escrow, and Tax
        public DbSet<GlobalFinanceSettings> GlobalFinanceSettings { get; set; } = null!;
        public DbSet<UserFinancialProfile> UserFinancialProfiles { get; set; } = null!;
        public DbSet<SystemFund> SystemFunds { get; set; } = null!;
        public DbSet<SystemFundTransaction> SystemFundTransactions { get; set; } = null!;
        public DbSet<EscrowTransaction> EscrowTransactions { get; set; } = null!;
        public DbSet<CorporateProfile> CorporateProfiles { get; set; }
        public DbSet<Institution> Institutions { get; set; }
        
        // Bildirim & Personel Muhasebesi (Phase 10 & 11)
        public DbSet<SystemNotificationLog> SystemNotificationLogs { get; set; }
        public DbSet<ManagementMember> ManagementMembers { get; set; }
        public DbSet<StaffPayroll> StaffPayrolls { get; set; }
        public DbSet<BankAccount> BankAccounts { get; set; }
        public DbSet<DocumentRegistry> DocumentRegistries { get; set; }
        public DbSet<PropertyUser> PropertyUsers { get; set; }

        // DMS (Digital Management System)
        public DbSet<DmsCabinet> DmsCabinets { get; set; }
        public DbSet<DmsShelf> DmsShelves { get; set; }
        public DbSet<DmsFolder> DmsFolders { get; set; }
        public DbSet<DmsDocument> DmsDocuments { get; set; }

        // Ak?ll? Hizmet ve Usta Mod?l?
                public DbSet<GMK360.Core.Entities.Finance.FinanceCategory> FinanceCategories { get; set; }
                public DbSet<GMK360.Core.Entities.Finance.AgencyStaffAdvance> AgencyStaffAdvances { get; set; }
        public DbSet<GMK360.Core.Entities.Finance.AgencyCashTransaction> AgencyCashTransactions { get; set; }
        public DbSet<GMK360.Core.Entities.Finance.AgencyStaffPayroll> AgencyStaffPayrolls { get; set; }
        public DbSet<GMK360.Core.Entities.Finance.CustomerCurrentAccount> CustomerCurrentAccounts { get; set; }
        public DbSet<GMK360.Core.Entities.Finance.CustomerAccountTransaction> CustomerAccountTransactions { get; set; }

        public DbSet<ServiceRequest> ServiceRequests { get; set; }
        public DbSet<ServiceOffer> ServiceOffers { get; set; }
        public DbSet<ServiceProviderSubscription> ServiceProviderSubscriptions { get; set; }

        
        private void SetGlobalQueryFilter<T>(ModelBuilder builder) where T : BaseEntity
        {
            builder.Entity<T>().HasQueryFilter(e => !e.IsDeleted);
        }

        public override int SaveChanges()
        {
            HandleSoftDeleteAndAudit();
            return base.SaveChanges();
        }

        public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            HandleSoftDeleteAndAudit();
            return base.SaveChangesAsync(cancellationToken);
        }

        private void HandleSoftDeleteAndAudit()
        {
            var entries = ChangeTracker.Entries().Where(e => e.Entity is BaseEntity && (e.State == EntityState.Added || e.State == EntityState.Modified || e.State == EntityState.Deleted)).ToList();
            
            foreach (var entry in entries)
            {
                var entity = (BaseEntity)entry.Entity;

                if (entry.State == EntityState.Added)
                {
                    entity.CreatedAt = DateTime.UtcNow;
                }
                else if (entry.State == EntityState.Modified)
                {
                    entity.UpdatedAt = DateTime.UtcNow;
                }
                else if (entry.State == EntityState.Deleted)
                {
                    entry.State = EntityState.Modified;
                    entity.IsDeleted = true;
                    entity.UpdatedAt = DateTime.UtcNow;
                    
                    // Simple Audit for Soft Delete
                    AuditLogs.Add(new AuditLog {
                        ActionType = "SOFT_DELETE",
                        EntityName = entry.Entity.GetType().Name,
                        EntityId = entity.Id.ToString(),
                        Timestamp = DateTime.UtcNow,
                        OldValues = "{}",
                        NewValues = "{\"IsDeleted\": true}",
                        AffectedColumns = "[\"IsDeleted\"]",
                        UserId = "SYSTEM"
                    });
                }
            }
        }

        
        // --- WORKFLOW ENGINE ENTITIES ---
        public DbSet<WorkflowTemplate> WorkflowTemplates { get; set; }
        public DbSet<ProjectElevation> ProjectElevations { get; set; }
        public DbSet<ProjectTask> ProjectTasks { get; set; }

        // --- YENİ EKLENEN İSG VE MALZEME REÇETESİ TABLOLARI ---
        public DbSet<MasterMaterial> MasterMaterials { get; set; }
        public DbSet<ProjectMaterialDemand> ProjectMaterialDemands { get; set; }
        public DbSet<MaterialRecipe> MaterialRecipes { get; set; }
        public DbSet<RecipeIngredient> RecipeIngredients { get; set; }
        public DbSet<IsgAuditForm> IsgAuditForms { get; set; }
        public DbSet<IsgChecklistItem> IsgChecklistItems { get; set; }

        public DbSet<WorkflowTimesheet> WorkflowTimesheets { get; set; }

        public DbSet<ProjectDnaProfile> ProjectDnaProfiles { get; set; }
        public DbSet<ProjectDnaDetail> ProjectDnaDetails { get; set; }
                public DbSet<GMK360.Core.Entities.Construction.Workflows.DnaTemplateStep> DnaTemplateSteps { get; set; }
        public DbSet<GMK360.Core.Entities.Construction.Workflows.DnaTemplateQuestion> DnaTemplateQuestions { get; set; }
        public DbSet<GMK360.Core.Entities.Construction.Workflows.DnaTemplateOption> DnaTemplateOptions { get; set; }
        public DbSet<GMK360.Core.Entities.Construction.Workflows.DnaProfession> DnaProfessions { get; set; }
        
        public DbSet<DxfUnitTypeProfile> DxfUnitTypeProfiles { get; set; }
        public DbSet<DxfUnitSpace> DxfUnitSpaces { get; set; }

        public DbSet<ProjectScheduleTask> ProjectScheduleTasks { get; set; }
        public DbSet<ProjectScheduleSubTask> ProjectScheduleSubTasks { get; set; }
        // SITE DIARY & WORKFLOW
        public DbSet<GMK360.Core.Entities.Construction.SiteDiary.TaskTemplate> TaskTemplates { get; set; }
        public DbSet<GMK360.Core.Entities.Construction.SiteDiary.TaskActionTemplate> TaskActionTemplates { get; set; }
        public DbSet<GMK360.Core.Entities.Construction.SiteDiary.TaskChecklistTemplate> TaskChecklistTemplates { get; set; }
        public DbSet<GMK360.Core.Entities.Construction.SiteDiary.SiteDiaryTask> SiteDiaryTasks { get; set; }

        // PROGRAMMABLE PROCEDURE & AGENDA ENGINE (MODULE-INDEPENDENT)
        public DbSet<GMK360.Core.Entities.ProgramAgenda.ProgramAgendaTemplate> ProgramAgendaTemplates { get; set; }
        public DbSet<GMK360.Core.Entities.ProgramAgenda.ProgramAgendaTemplateStep> ProgramAgendaTemplateSteps { get; set; }
        public DbSet<GMK360.Core.Entities.ProgramAgenda.ProgramAgendaStepRule> ProgramAgendaStepRules { get; set; }
        public DbSet<GMK360.Core.Entities.ProgramAgenda.ProgramAgendaEvent> ProgramAgendaEvents { get; set; }
        public DbSet<GMK360.Core.Entities.ProgramAgenda.ProgramAgendaTask> ProgramAgendaTasks { get; set; }
        public DbSet<GMK360.Core.Entities.ProgramAgenda.ProgramAgendaRoleAssignment> ProgramAgendaRoleAssignments { get; set; }
        public DbSet<GMK360.Core.Entities.ProgramAgenda.ProgramAgendaSiteObservation> ProgramAgendaSiteObservations { get; set; }

        protected override void OnModelCreating(ModelBuilder builder)
        {

        // ========================================================================
        // GMK360 - SEED DATA (BAŞLANGIÇ VERİLERİ VE ŞANTİYE HAFIZASI)
        // ========================================================================

        
        // ========================================================================
        
        // ========================================================================
        // 0. ANA MALZEME KATALOĞU (DXF KÖPRÜSÜ)
        // ========================================================================
        builder.Entity<MasterMaterial>().HasData(
            new MasterMaterial { Id = 1, CreatedAt = new DateTime(2024, 1, 1), MaterialCode = "MAT-YTONG-20", MaterialName = "20'lik Ytong Blok", Category = "Ince_Duvar", BaseUnit = "Adet" },
            new MasterMaterial { Id = 2, CreatedAt = new DateTime(2024, 1, 1), MaterialCode = "MAT-YAPISTIRICI", MaterialName = "Örgü Tutkalı / Yapıştırıcı", Category = "Ince_Duvar", BaseUnit = "Kg" },
            new MasterMaterial { Id = 3, CreatedAt = new DateTime(2024, 1, 1), MaterialCode = "MAT-TUGLA-13", MaterialName = "13.5'luk Harman Tuğla", Category = "Ince_Duvar", BaseUnit = "Adet" },
            new MasterMaterial { Id = 4, CreatedAt = new DateTime(2024, 1, 1), MaterialCode = "MAT-CIMENTO-50", MaterialName = "50 Kg Torba Çimento", Category = "Ince_Duvar", BaseUnit = "Torba" },
            new MasterMaterial { Id = 5, CreatedAt = new DateTime(2024, 1, 1), MaterialCode = "MAT-KUM", MaterialName = "Sıva Kumu", Category = "Ince_Duvar", BaseUnit = "Ton" }
        );

        // 1. MALZEME REÇETELERİ (1 m2 için Birim Fiyat Analizi)
        // ========================================================================
        
        builder.Entity<MaterialRecipe>().HasData(
            new MaterialRecipe { Id = 1, WorkItemCode = "DUVAR_YTONG_20", WorkItemName = "20'lik Ytong Duvar Örümü", BaseUnit = "m2", CreatedAt = new DateTime(2024, 1, 1) },
            new MaterialRecipe { Id = 2, WorkItemCode = "DUVAR_TUGLA_13", WorkItemName = "13.5'luk Harman Tuğla Örümü", BaseUnit = "m2", CreatedAt = new DateTime(2024, 1, 1) }
        );

        builder.Entity<RecipeIngredient>().HasData(
            // 1 m2 Ytong Duvar için gerekenler
            new RecipeIngredient { Id = 1, MaterialRecipeId = 1, MasterMaterialId = 1, Quantity = 6.5m, CreatedAt = new DateTime(2024, 1, 1) },
            new RecipeIngredient { Id = 2, MaterialRecipeId = 1, MasterMaterialId = 2, Quantity = 3.0m, CreatedAt = new DateTime(2024, 1, 1) },
            
            // 1 m2 Tuğla Duvar için gerekenler
            new RecipeIngredient { Id = 3, MaterialRecipeId = 2, MasterMaterialId = 3, Quantity = 35.0m, CreatedAt = new DateTime(2024, 1, 1) },
            new RecipeIngredient { Id = 4, MaterialRecipeId = 2, MasterMaterialId = 4, Quantity = 15.0m, CreatedAt = new DateTime(2024, 1, 1) },
            new RecipeIngredient { Id = 5, MaterialRecipeId = 2, MasterMaterialId = 5, Quantity = 40.0m, CreatedAt = new DateTime(2024, 1, 1) }
        );

        // ========================================================================
        // 2. İŞ AKIŞ ŞABLONLARI (DNA FİLTRELİ)
        // ========================================================================

        builder.Entity<WorkflowTemplate>().HasData(
            // --- A) TEMEL FAZI (Sadece en altta 1 kez çalışır) ---
            new WorkflowTemplate { Id = 1, PhaseCategory = "Temel", WorkflowType = "Kaba", StepOrder = 1, TaskName = "Aplikasyon ve Harita Ölçümü", IsGatekeeper = false, WaitDays = 0, ExperienceNote = "Sınır kotları haritacı tarafından net işaretlenmeden kazıya başlama!", CreatedAt = new DateTime(2024, 1, 1) },
            new WorkflowTemplate { Id = 2, PhaseCategory = "Temel", WorkflowType = "Kaba", StepOrder = 2, TaskName = "Hafriyat ve Temel Kazısı", IsGatekeeper = false, WaitDays = 0, ExperienceNote = "Hafriyat toprağını şantiye sahasında gereksiz yer kaplamayacak şekilde istifle.", CreatedAt = new DateTime(2024, 1, 1) },
            new WorkflowTemplate { Id = 3, PhaseCategory = "Temel", WorkflowType = "Kaba", StepOrder = 3, TaskName = "Grobeton ve İzolasyon (Bohçalama)", IsGatekeeper = false, WaitDays = 1, ExperienceNote = "Yalıtım yırtılmasın diye grobeton yüzeyi pürüzsüz olmalı.", CreatedAt = new DateTime(2024, 1, 1) },
            new WorkflowTemplate { Id = 4, PhaseCategory = "Temel", WorkflowType = "Kaba", StepOrder = 4, TaskName = "Temel Demiri ve Paspayı Kontrolü", IsGatekeeper = true, WaitDays = 0, ExperienceNote = "DİKKAT KİLİT NOKTASI: Yapı denetim gelip paspayı ve demir sayımını onaylamadan kesinlikle beton dökülemez!", CreatedAt = new DateTime(2024, 1, 1) },
            new WorkflowTemplate { Id = 5, PhaseCategory = "Temel", WorkflowType = "Kaba", StepOrder = 5, TaskName = "Temel Betonu Dökümü ve Kürleme", IsGatekeeper = false, WaitDays = 3, ExperienceNote = "Beton döküldükten sonra yanmaması için yaz aylarında günde en az 2 kez sulama (kürleme) yapılacak.", CreatedAt = new DateTime(2024, 1, 1) },
            new WorkflowTemplate { Id = 6, PhaseCategory = "Temel", WorkflowType = "Kaba", StepOrder = 6, TaskName = "Subasman Vizesi (Onay)", IsGatekeeper = true, WaitDays = 0, ExperienceNote = "Belediyeden subasman vize belgesi alınmadan 1. Katın kolon filizlerine başlama!", CreatedAt = new DateTime(2024, 1, 1) },

            // --- B) TİP KAT FAZI (Sistem bunu 1. kattan 15. kata kadar dinamik kopyalar) ---
            
            // Şerit 1: KABA İNŞAAT
            new WorkflowTemplate { Id = 7, PhaseCategory = "TipKat", WorkflowType = "Kaba", StepOrder = 1, TaskName = "Kolon ve Perde Kalıbı", WorkGroupCategory = "Kaba_Kalıp", IsGatekeeper = false, WaitDays = 0, ExperienceNote = "Şakül kontrollerini çift taraflı yap.", CreatedAt = new DateTime(2024, 1, 1) },
            new WorkflowTemplate { Id = 8, PhaseCategory = "TipKat", WorkflowType = "Kaba", StepOrder = 2, TaskName = "Kolon ve Perde Demiri", WorkGroupCategory = "Kaba_Demir", IsGatekeeper = true, WaitDays = 0, ExperienceNote = "Yapı denetim kolon demirlerini onaylamadan kalıbı kapatma!", CreatedAt = new DateTime(2024, 1, 1) },
            new WorkflowTemplate { Id = 9, PhaseCategory = "TipKat", WorkflowType = "Kaba", StepOrder = 3, TaskName = "Döşeme Kalıp ve Demiri", IsGatekeeper = true, WaitDays = 0, ExperienceNote = "Tesisat rezervasyon (boşluk) borularını yerleştirmeyi unutma.", CreatedAt = new DateTime(2024, 1, 1) },
            new WorkflowTemplate { Id = 10, PhaseCategory = "TipKat", WorkflowType = "Kaba", StepOrder = 4, TaskName = "Kat Betonu Dökümü", WorkGroupCategory = "Kaba_Beton", IsGatekeeper = false, WaitDays = 3, ExperienceNote = "Vibratörsüz kesinlikle döküm yapılmayacak.", CreatedAt = new DateTime(2024, 1, 1) },

            // Şerit 2: İNCE İŞLER (SABİT - Kat betonu bittiği gibi alttan başlar)
            new WorkflowTemplate { Id = 11, PhaseCategory = "TipKat", WorkflowType = "InceSabit", StepOrder = 5, TaskName = "Kaba Temizlik", IsGatekeeper = false, WaitDays = 0, ExperienceNote = "DİKKAT: Temizlikten çıkan molozları kesinlikle asansör boşluğuna veya tesisat şaftlarına dökmeyin!", CreatedAt = new DateTime(2024, 1, 1) },
            new WorkflowTemplate { Id = 12, PhaseCategory = "TipKat", WorkflowType = "InceSabit", StepOrder = 6, TaskName = "Duvar / Tuğla Örümü", IsGatekeeper = false, WaitDays = 0, ExperienceNote = "Kapı kasa boşluk ölçülerine standartlara göre dikkat et.", CreatedAt = new DateTime(2024, 1, 1) },
            new WorkflowTemplate { Id = 13, PhaseCategory = "TipKat", WorkflowType = "InceSabit", StepOrder = 7, TaskName = "Altyapı Tesisat (Elektrik & Sıhhi)", IsGatekeeper = true, WaitDays = 0, ExperienceNote = "Tesisat testi (basınç testi) yapılmadan sıva aşamasına geçilmeyecek!", CreatedAt = new DateTime(2024, 1, 1) },
            new WorkflowTemplate { Id = 21, PhaseCategory = "TipKat", WorkflowType = "InceSabit", StepOrder = 8, TaskName = "İtfaiye ve Yangın Tesisatı (Hortum/Dolap)", IsGatekeeper = true, WaitDays = 0, ExperienceNote = "DİKKAT: İtfaiye onayı için yangın dolabı ve hortum tesisatı standartlara uygun montajlanmalı!", CreatedAt = new DateTime(2024, 1, 1) },
            new WorkflowTemplate { Id = 22, PhaseCategory = "TipKat", WorkflowType = "InceSabit", StepOrder = 9, TaskName = "Islak Hacim Su Yalıtımı", IsGatekeeper = true, WaitDays = 1, ExperienceNote = "Banyo ve tuvaletlerde su izolasyonu yapılıp 24 saat su testi (göllendirme) yapılmadan şap atılmayacak.", CreatedAt = new DateTime(2024, 1, 1) },
            new WorkflowTemplate { Id = 14, PhaseCategory = "TipKat", WorkflowType = "InceSabit", StepOrder = 10, TaskName = "Kaba Sıva ve Kat Şapı", IsGatekeeper = false, WaitDays = 2, ExperienceNote = "Şap dökülmeden önce zemin temizliği tam yapılmalı.", CreatedAt = new DateTime(2024, 1, 1) },

            // Şerit 3: İNCE İŞLER (SEÇMELİ - Satış/CRM onayına kilitli)
            new WorkflowTemplate { Id = 15, PhaseCategory = "TipKat", WorkflowType = "InceSecmeli", StepOrder = 11, TaskName = "Islak Hacim Seramik/Fayans", IsGatekeeper = true, WaitDays = 0, ExperienceNote = "CRM'den müşterinin renk/desen seçimi bekleniyor! Onay gelmeden döşemeye başlama.", CreatedAt = new DateTime(2024, 1, 1) },
            new WorkflowTemplate { Id = 16, PhaseCategory = "TipKat", WorkflowType = "InceSecmeli", StepOrder = 12, TaskName = "Zemin Kaplama (Parke/Mermer)", IsGatekeeper = true, WaitDays = 0, ExperienceNote = "Müşteri tercihi teyit edilecek. Şapın tam kuruduğundan emin ol.", CreatedAt = new DateTime(2024, 1, 1) },
            new WorkflowTemplate { Id = 17, PhaseCategory = "TipKat", WorkflowType = "InceSecmeli", StepOrder = 13, TaskName = "Mutfak Dolapları ve İç Kapılar", IsGatekeeper = true, WaitDays = 0, ExperienceNote = "Müşteri aksesuar/model seçimi bekleniyor.", CreatedAt = new DateTime(2024, 1, 1) },

            // --- C) ÇATI FAZI (En tepede 1 kez çalışır) ---
            new WorkflowTemplate { Id = 18, PhaseCategory = "Cati", WorkflowType = "Kaba", StepOrder = 1, TaskName = "Çelik/Ahşap Konstrüksiyon İşleri", IsGatekeeper = false, WaitDays = 0, ExperienceNote = "Rüzgar bağlantılarını sağlamlaştır.", CreatedAt = new DateTime(2024, 1, 1) },
            new WorkflowTemplate { Id = 19, PhaseCategory = "Cati", WorkflowType = "Kaba", StepOrder = 2, TaskName = "Çatı İzolasyonu (Su ve Isı)", IsGatekeeper = true, WaitDays = 0, ExperienceNote = "Yağmur testi yapılmadan kiremit/kaplama işine geçme.", CreatedAt = new DateTime(2024, 1, 1) },
            new WorkflowTemplate { Id = 20, PhaseCategory = "Cati", WorkflowType = "Kaba", StepOrder = 3, TaskName = "Çatı Kaplama (Kiremit/Membran)", IsGatekeeper = false, WaitDays = 0, ExperienceNote = "Dere oluklarının eğimlerini son kez kontrol et.", CreatedAt = new DateTime(2024, 1, 1) },
            // --- D) YENİ EKLENEN DNA FİLTRELİ GÖREVLER ---
            new WorkflowTemplate { Id = 23, PhaseCategory = "TipKat", WorkflowType = "Kaba", StepOrder = 1, TaskName = "Tesisat Rezervasyon ve Borulama", WorkGroupCategory = "Tesisat_Mekanik", RequiredCondition = "PlumbingType_Gomme", IsGatekeeper = true, WaitDays = 0, ExperienceNote = "Beton dökülmeden gider borularını sabitle.", CreatedAt = new DateTime(2024, 1, 1) },
            new WorkflowTemplate { Id = 24, PhaseCategory = "TipKat", WorkflowType = "InceSabit", StepOrder = 3, TaskName = "Dış Cephe Ytong Örümü", WorkGroupCategory = "Ince_Duvar", RequiredCondition = "OuterWallType_Ytong", IsGatekeeper = false, WaitDays = 0, ExperienceNote = "Yapıştırıcıyı kıvamında hazırla.", CreatedAt = new DateTime(2024, 1, 1) },
            new WorkflowTemplate { Id = 25, PhaseCategory = "TipKat", WorkflowType = "InceSabit", StepOrder = 3, TaskName = "Dış Cephe Tuğla Örümü", WorkGroupCategory = "Ince_Duvar", RequiredCondition = "OuterWallType_Tugla", IsGatekeeper = false, WaitDays = 0, ExperienceNote = "Harç paylarına standartlara göre dikkat et.", CreatedAt = new DateTime(2024, 1, 1) },
            new WorkflowTemplate { Id = 26, PhaseCategory = "Cati", WorkflowType = "Kaba", StepOrder = 1, TaskName = "Asansör Makine Dairesi Betonu", WorkGroupCategory = "Kaba_Kalıp_Demir", RequiredCondition = "ElevatorType_Klasik", IsGatekeeper = true, WaitDays = 0, ExperienceNote = "Motor kanca payını projeye göre bırak.", CreatedAt = new DateTime(2024, 1, 1) }
        );

            builder.Entity<GMK360.Core.Entities.Finance.AgencyStaffAdvance>()
                .HasOne(a => a.Consultant)
                .WithMany()
                .HasForeignKey(a => a.AgencyConsultantId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<GMK360.Core.Entities.Finance.AgencyStaffAdvance>()
                .HasOne(a => a.DeductedFromPayroll)
                .WithMany(p => p.DeductedAdvances)
                .HasForeignKey(a => a.DeductedFromPayrollId)
                .OnDelete(DeleteBehavior.SetNull);

            builder.Entity<GMK360.Core.Entities.Finance.AgencyStaffPayroll>()
                .HasOne(p => p.Consultant)
                .WithMany()
                .HasForeignKey(p => p.AgencyConsultantId)
                .OnDelete(DeleteBehavior.Restrict);


            builder.Entity<GMK360.Core.Entities.Finance.SubcontractorContract>().HasOne(c => c.Project).WithMany().HasForeignKey(c => c.ProjectId).OnDelete(DeleteBehavior.Restrict);
            builder.Entity<GMK360.Core.Entities.Finance.SubcontractorContract>().HasOne(c => c.PhonebookContact).WithMany().HasForeignKey(c => c.PhonebookContactId).OnDelete(DeleteBehavior.Restrict);
            builder.Entity<GMK360.Core.Entities.Finance.SubcontractorHakedis>().HasOne(p => p.Contract).WithMany(c => c.Hakedisler).HasForeignKey(p => p.ContractId).OnDelete(DeleteBehavior.Restrict);
            builder.Entity<GMK360.Core.Entities.B2B.B2BQuoteItem>().ToTable("B2BQuoteItem");
            builder.Entity<GMK360.Core.Entities.B2B.B2BQuoteItem>()
                .HasOne(i => i.MaterialCatalog)
                .WithMany()
                .HasForeignKey(i => i.MaterialCatalogId)
                .OnDelete(DeleteBehavior.Restrict);

            
            builder.Entity<GMK360.Core.Entities.Construction.InventoryReceiptItem>()
                .HasOne(i => i.MaterialCatalog)
                .WithMany()
                .HasForeignKey(i => i.MaterialCatalogId)
                .OnDelete(DeleteBehavior.Restrict);

            
            builder.Entity<GMK360.Core.Entities.Construction.DailyTimesheet>()
                .HasOne(t => t.AgencyWorker)
                .WithMany(w => w.Timesheets)
                .HasForeignKey(t => t.AgencyWorkerId)
                .OnDelete(DeleteBehavior.Restrict);

            

            base.OnModelCreating(builder);

            builder.Entity<GMK360.Core.Entities.Construction.Workflows.EquipmentUsageLog>()
                .HasOne(e => e.ConstructionProject)
                .WithMany()
                .HasForeignKey(e => e.ConstructionProjectId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<GMK360.Core.Entities.Construction.Workflows.EquipmentUsageLog>()
                .HasOne(e => e.CompanyEquipment)
                .WithMany()
                .HasForeignKey(e => e.CompanyEquipmentId)
                .OnDelete(DeleteBehavior.Restrict);


            builder.Entity<GMK360.Core.Entities.Construction.Workflows.MasterIsgQuestion>().HasData(
                new GMK360.Core.Entities.Construction.Workflows.MasterIsgQuestion { Id = 1, PhaseCategory = "Temel", QuestionText = "Derin kazı destekleri (iksa) güvenli mi?", IsCritical = true, CreatedAt = new System.DateTime(2024, 1, 1), IsDeleted = false },
                new GMK360.Core.Entities.Construction.Workflows.MasterIsgQuestion { Id = 2, PhaseCategory = "TipKat", QuestionText = "Şaft boşluklarında düşmeyi önleyici korkuluk var mı?", IsCritical = true, CreatedAt = new System.DateTime(2024, 1, 1), IsDeleted = false },
                new GMK360.Core.Entities.Construction.Workflows.MasterIsgQuestion { Id = 3, PhaseCategory = "Cati", QuestionText = "Yaşam hatları kurulu mu?", IsCritical = true, CreatedAt = new System.DateTime(2024, 1, 1), IsDeleted = false }
            );


            builder.Entity<GMK360.Core.Entities.Construction.Workflows.CustomerSelection>()
                .HasOne(cs => cs.StandardMasterMaterial)
                .WithMany()
                .HasForeignKey(cs => cs.StandardMasterMaterialId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<GMK360.Core.Entities.Construction.Workflows.CustomerSelection>()
                .HasOne(cs => cs.SelectedMasterMaterial)
                .WithMany()
                .HasForeignKey(cs => cs.SelectedMasterMaterialId)
                .OnDelete(DeleteBehavior.Restrict);


            builder.Entity<ModuleDocumentRulePrerequisite>()
                .HasOne(x => x.ModuleDocumentRule)
                .WithMany(x => x.Prerequisites)
                .HasForeignKey(x => x.ModuleDocumentRuleId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.Entity<ModuleDocumentRulePrerequisite>()
                .HasOne(x => x.PrerequisiteTemplate)
                .WithMany()
                .HasForeignKey(x => x.PrerequisiteTemplateId)
                .OnDelete(DeleteBehavior.Restrict);


            // Document Dependencies
            /* obsolete dependencies removed */

            /* obsolete dependencies removed */


            builder.Entity<GMK360.Core.Entities.Construction.AgendaParticipant>()
                .HasOne(ap => ap.Phonebook)
                .WithMany()
                .HasForeignKey(ap => ap.PhonebookId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<GMK360.Core.Entities.Marketplace.MarketplaceBid>()
                .HasOne(b => b.BidderUser)
                .WithMany()
                .HasForeignKey(b => b.BidderUserId)
                .OnDelete(DeleteBehavior.NoAction);

            builder.Entity<GMK360.Core.Entities.Marketplace.MarketplaceBid>()
                .HasOne(b => b.MarketplaceJob)
                .WithMany(j => j.Bids)
                .HasForeignKey(b => b.MarketplaceJobId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.Entity<GMK360.Core.Entities.BuildingUnit>()
                .HasOne(u => u.ParentUnit)
                .WithMany(u => u.Attachments)
                .HasForeignKey(u => u.ParentUnitId)
                .OnDelete(Microsoft.EntityFrameworkCore.DeleteBehavior.Restrict);


            // Apply Global Query Filter for Soft Delete
            foreach (var entityType in builder.Model.GetEntityTypes())
            {
                if (typeof(GMK360.Core.Entities.BaseEntity).IsAssignableFrom(entityType.ClrType))
                {
                    var method = typeof(ApplicationDbContext).GetMethod(nameof(SetGlobalQueryFilter), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                    var genericMethod = method.MakeGenericMethod(entityType.ClrType);
                    genericMethod.Invoke(this, new object[] { builder });
                }
            }

            builder.Entity<GMK360.Core.Entities.Construction.ConstructionTimesheet>()
                .HasOne(t => t.Worker)
                .WithMany()
                .HasForeignKey(t => t.WorkerId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<GMK360.Core.Entities.Construction.ConstructionTimesheet>()
                .HasOne(t => t.RecordedBy)
                .WithMany()
                .HasForeignKey(t => t.RecordedById)
                .OnDelete(DeleteBehavior.Restrict);

            // Usta - Hizmet ?oka ?ok ?li?kisi
            builder.Entity<ServiceProviderService>()
                .HasKey(sps => new { sps.ServiceProviderId, sps.ServiceCategoryId });

            builder.Entity<ServiceProviderService>()
                .HasOne(sps => sps.ServiceProvider)
                .WithMany(sp => sp.Services)
                .HasForeignKey(sps => sps.ServiceProviderId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.Entity<ServiceProviderService>()
                .HasOne(sps => sps.ServiceCategory)
                .WithMany(sc => sc.ProviderServices)
                .HasForeignKey(sps => sps.ServiceCategoryId)
                .OnDelete(DeleteBehavior.Restrict);

            // Usta - B?lge ?oka ?ok ?li?kisi
            builder.Entity<ServiceProviderArea>()
                .HasKey(spa => new { spa.ServiceProviderId, spa.CityId, spa.DistrictId });

            builder.Entity<ServiceProviderArea>()
                .HasOne(spa => spa.ServiceProvider)
                .WithMany(sp => sp.Areas)
                .HasForeignKey(spa => spa.ServiceProviderId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.Entity<ServiceProviderArea>()
                .HasOne(spa => spa.District)
                .WithMany()
                .HasForeignKey(spa => spa.DistrictId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<ServiceProviderArea>()
                .HasOne(spa => spa.City)
                .WithMany()
                .HasForeignKey(spa => spa.CityId)
                .OnDelete(DeleteBehavior.Restrict);

            // Randevu (ServiceAppointment)
            builder.Entity<ServiceAppointment>()
                .HasOne(sa => sa.Customer)
                .WithMany()
                .HasForeignKey(sa => sa.CustomerId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<ServiceAppointment>()
                .HasOne(sa => sa.ServiceProvider)
                .WithMany(sp => sp.Appointments)
                .HasForeignKey(sa => sa.ServiceProviderId)
                .OnDelete(DeleteBehavior.Cascade);

            // Many-to-Many ili?kisi
            builder.Entity<AgencyConsultant>()
                .HasIndex(ac => new { ac.AgencyId, ac.UserId }).IsUnique();

            builder.Entity<AgencyConsultant>()
                .HasOne(ac => ac.Agency)
                .WithMany(a => a.AgencyConsultants)
                .HasForeignKey(ac => ac.AgencyId);

            builder.Entity<AgencyConsultant>()
                .HasOne(ac => ac.User)
                .WithMany(u => u.AgencyConsultants)
                .HasForeignKey(ac => ac.UserId);

            // CRM Rental Tracking Cascade Delete ??z?m?
            builder.Entity<CrmRentalTracking>()
                .HasOne(r => r.Tenant)
                .WithMany(c => c.TenantContracts)
                .HasForeignKey(r => r.TenantId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<CrmRentalTracking>()
                .HasOne(r => r.Landlord)
                .WithMany(c => c.LandlordContracts)
                .HasForeignKey(r => r.LandlordId)
                .OnDelete(DeleteBehavior.Restrict);

            // Cascade delete sorunu ??z?m? (Multiple Cascade Paths)
            builder.Entity<City>()
                .HasOne(c => c.Country)
                .WithMany(co => co.Cities)
                .HasForeignKey(c => c.CountryId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<Complex>()
                .HasOne(c => c.City)
                .WithMany()
                .HasForeignKey(c => c.CityId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<Complex>()
                .HasOne(c => c.District)
                .WithMany()
                .HasForeignKey(c => c.DistrictId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<Complex>()
                .HasOne(c => c.Neighborhood)
                .WithMany()
                .HasForeignKey(c => c.NeighborhoodId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<Complex>()
                .HasOne(c => c.Street)
                .WithMany()
                .HasForeignKey(c => c.StreetId)
                .OnDelete(DeleteBehavior.SetNull);

            builder.Entity<Property>()
                .HasOne(p => p.User)
                .WithMany()
                .HasForeignKey(p => p.UserId)
                .OnDelete(DeleteBehavior.Restrict); // ?lan? giren kullan?c? silinirse ilanlar silinmesin (Restrict)

            builder.Entity<Property>()
                .HasOne(p => p.OwnerUser)
                .WithMany() // ApplicationUser modeline ayr? bir koleksiyon eklemeye gerek yok ?imdilik
                .HasForeignKey(p => p.OwnerUserId)
                .OnDelete(DeleteBehavior.SetNull); // M?lk sahibi silinirse, ilandaki OwnerUserId null olsun

            builder.Entity<Property>()
                .HasOne(p => p.Agency)
                .WithMany()
                .HasForeignKey(p => p.AgencyId)
                .OnDelete(DeleteBehavior.Restrict);

            // ?li?kileri belirleme
            builder.Entity<DefinitionValue>()
                .HasOne(v => v.Category)
                .WithMany(c => c.Values)
                .HasForeignKey(v => v.CategoryId)
                .OnDelete(DeleteBehavior.Cascade);

            // Kategori Hiyerar?isi (Soru Grubu -> Sorular)
            builder.Entity<DefinitionCategory>()
                .HasOne(dc => dc.ParentCategory)
                .WithMany(pc => pc.SubCategories)
                .HasForeignKey(dc => dc.ParentCategoryId)
                .OnDelete(DeleteBehavior.Restrict);

            // B2B Tedarik?i (Nalbur) ?li?kileri - Cascade Delete Hatalar?n? ?nlemek ??in
            builder.Entity<B2bSupplier>()
                .HasOne(s => s.City)
                .WithMany()
                .HasForeignKey(s => s.CityId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<B2bSupplier>()
                .HasOne(s => s.District)
                .WithMany()
                .HasForeignKey(s => s.DistrictId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<MaterialListOffer>()
                .HasOne(o => o.Supplier)
                .WithMany()
                .HasForeignKey(o => o.B2bSupplierId)
                .OnDelete(DeleteBehavior.Restrict);

            // Kom?u Mahalle Self-Referencing ?li?kisi (EF Core Configuration)
            builder.Entity<NeighboringArea>()
                .HasOne(na => na.BaseNeighborhood)
                .WithMany()
                .HasForeignKey(na => na.BaseNeighborhoodId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<NeighboringArea>()
                .HasOne(na => na.NeighborNeighborhood)
                .WithMany()
                .HasForeignKey(na => na.NeighborNeighborhoodId)
                .OnDelete(DeleteBehavior.Restrict);

            // Cascade delete ayarlar?
            builder.Entity<Message>()
                .HasOne(m => m.Sender)
                .WithMany()
                .HasForeignKey(m => m.SenderId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<Message>()
                .HasOne(m => m.Receiver)
                .WithMany()
                .HasForeignKey(m => m.ReceiverId)
                .OnDelete(DeleteBehavior.Restrict);

            // Offer Configuration
            builder.Entity<Offer>()
                .HasOne(o => o.Buyer)
                .WithMany()
                .HasForeignKey(o => o.BuyerId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<Offer>()
                .HasOne(o => o.Seller)
                .WithMany()
                .HasForeignKey(o => o.SellerId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<PropertyFeature>()
                .HasOne(pf => pf.Property)
                .WithMany(p => p.Features)
                .HasForeignKey(pf => pf.PropertyId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.Entity<PropertyFeature>()
                .HasOne(pf => pf.DefinitionValue)
                .WithMany()
                .HasForeignKey(pf => pf.DefinitionValueId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<ComplexFeature>()
                .HasOne(cf => cf.Complex)
                .WithMany(c => c.Features)
                .HasForeignKey(cf => cf.ComplexId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.Entity<ComplexFeature>()
                .HasOne(cf => cf.DefinitionValue)
                .WithMany()
                .HasForeignKey(cf => cf.DefinitionValueId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<Property>()
                .HasOne(p => p.Status)
                .WithMany()
                .HasForeignKey(p => p.StatusId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<Property>()
                .HasOne(p => p.Type)
                .WithMany()
                .HasForeignKey(p => p.TypeId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<PropertyReservation>()
                .Property(pr => pr.CommissionAmount)
                .HasPrecision(18, 2);

            builder.Entity<PropertyReservation>()
                .Property(pr => pr.TotalAmount)
                .HasPrecision(18, 2);

            builder.Entity<PropertyReservation>()
                .Property(pr => pr.PaidAmount)
                .HasPrecision(18, 2);

            builder.Entity<PropertyReservation>()
                .HasOne(pr => pr.Partner)
                .WithMany(p => p.Reservations)
                .HasForeignKey(pr => pr.PartnerId)
                .OnDelete(DeleteBehavior.SetNull);



            // SEED DATA
            builder.Entity<Country>().HasData(
                new Country { Id = 1, Name = "T?rkiye", Code = "TR", CreatedAt = new System.DateTime(2024, 1, 1) }
            );

            
            // --- 81 İL SEED DATA ---
            builder.Entity<City>().HasData(
                new City { Id = 1, CountryId = 1, Name = "Adana", PlateCode = "01", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 2, CountryId = 1, Name = "Adıyaman", PlateCode = "02", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 3, CountryId = 1, Name = "Afyonkarahisar", PlateCode = "03", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 4, CountryId = 1, Name = "Ağrı", PlateCode = "04", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 5, CountryId = 1, Name = "Amasya", PlateCode = "05", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 6, CountryId = 1, Name = "Ankara", PlateCode = "06", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 7, CountryId = 1, Name = "Antalya", PlateCode = "07", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 8, CountryId = 1, Name = "Artvin", PlateCode = "08", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 9, CountryId = 1, Name = "Aydın", PlateCode = "09", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 10, CountryId = 1, Name = "Balıkesir", PlateCode = "10", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 11, CountryId = 1, Name = "Bilecik", PlateCode = "11", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 12, CountryId = 1, Name = "Bingöl", PlateCode = "12", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 13, CountryId = 1, Name = "Bitlis", PlateCode = "13", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 14, CountryId = 1, Name = "Bolu", PlateCode = "14", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 15, CountryId = 1, Name = "Burdur", PlateCode = "15", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 16, CountryId = 1, Name = "Bursa", PlateCode = "16", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 17, CountryId = 1, Name = "Çanakkale", PlateCode = "17", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 18, CountryId = 1, Name = "Çankırı", PlateCode = "18", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 19, CountryId = 1, Name = "Çorum", PlateCode = "19", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 20, CountryId = 1, Name = "Denizli", PlateCode = "20", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 21, CountryId = 1, Name = "Diyarbakır", PlateCode = "21", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 22, CountryId = 1, Name = "Edirne", PlateCode = "22", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 23, CountryId = 1, Name = "Elazığ", PlateCode = "23", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 24, CountryId = 1, Name = "Erzincan", PlateCode = "24", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 25, CountryId = 1, Name = "Erzurum", PlateCode = "25", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 26, CountryId = 1, Name = "Eskişehir", PlateCode = "26", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 27, CountryId = 1, Name = "Gaziantep", PlateCode = "27", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 28, CountryId = 1, Name = "Giresun", PlateCode = "28", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 29, CountryId = 1, Name = "Gümüşhane", PlateCode = "29", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 30, CountryId = 1, Name = "Hakkari", PlateCode = "30", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 31, CountryId = 1, Name = "Hatay", PlateCode = "31", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 32, CountryId = 1, Name = "Isparta", PlateCode = "32", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 33, CountryId = 1, Name = "Mersin", PlateCode = "33", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 34, CountryId = 1, Name = "İstanbul", PlateCode = "34", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 35, CountryId = 1, Name = "İzmir", PlateCode = "35", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 36, CountryId = 1, Name = "Kars", PlateCode = "36", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 37, CountryId = 1, Name = "Kastamonu", PlateCode = "37", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 38, CountryId = 1, Name = "Kayseri", PlateCode = "38", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 39, CountryId = 1, Name = "Kırklareli", PlateCode = "39", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 40, CountryId = 1, Name = "Kırşehir", PlateCode = "40", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 41, CountryId = 1, Name = "Kocaeli", PlateCode = "41", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 42, CountryId = 1, Name = "Konya", PlateCode = "42", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 43, CountryId = 1, Name = "Kütahya", PlateCode = "43", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 44, CountryId = 1, Name = "Malatya", PlateCode = "44", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 45, CountryId = 1, Name = "Manisa", PlateCode = "45", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 46, CountryId = 1, Name = "Kahramanmaraş", PlateCode = "46", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 47, CountryId = 1, Name = "Mardin", PlateCode = "47", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 48, CountryId = 1, Name = "Muğla", PlateCode = "48", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 49, CountryId = 1, Name = "Muş", PlateCode = "49", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 50, CountryId = 1, Name = "Nevşehir", PlateCode = "50", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 51, CountryId = 1, Name = "Niğde", PlateCode = "51", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 52, CountryId = 1, Name = "Ordu", PlateCode = "52", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 53, CountryId = 1, Name = "Rize", PlateCode = "53", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 54, CountryId = 1, Name = "Sakarya", PlateCode = "54", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 55, CountryId = 1, Name = "Samsun", PlateCode = "55", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 56, CountryId = 1, Name = "Siirt", PlateCode = "56", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 57, CountryId = 1, Name = "Sinop", PlateCode = "57", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 58, CountryId = 1, Name = "Sivas", PlateCode = "58", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 59, CountryId = 1, Name = "Tekirdağ", PlateCode = "59", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 60, CountryId = 1, Name = "Tokat", PlateCode = "60", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 61, CountryId = 1, Name = "Trabzon", PlateCode = "61", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 62, CountryId = 1, Name = "Tunceli", PlateCode = "62", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 63, CountryId = 1, Name = "Şanlıurfa", PlateCode = "63", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 64, CountryId = 1, Name = "Uşak", PlateCode = "64", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 65, CountryId = 1, Name = "Van", PlateCode = "65", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 66, CountryId = 1, Name = "Yozgat", PlateCode = "66", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 67, CountryId = 1, Name = "Zonguldak", PlateCode = "67", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 68, CountryId = 1, Name = "Aksaray", PlateCode = "68", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 69, CountryId = 1, Name = "Bayburt", PlateCode = "69", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 70, CountryId = 1, Name = "Karaman", PlateCode = "70", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 71, CountryId = 1, Name = "Kırıkkale", PlateCode = "71", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 72, CountryId = 1, Name = "Batman", PlateCode = "72", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 73, CountryId = 1, Name = "Şırnak", PlateCode = "73", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 74, CountryId = 1, Name = "Bartın", PlateCode = "74", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 75, CountryId = 1, Name = "Ardahan", PlateCode = "75", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 76, CountryId = 1, Name = "Iğdır", PlateCode = "76", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 77, CountryId = 1, Name = "Yalova", PlateCode = "77", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 78, CountryId = 1, Name = "Karabük", PlateCode = "78", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 79, CountryId = 1, Name = "Kilis", PlateCode = "79", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 80, CountryId = 1, Name = "Osmaniye", PlateCode = "80", CreatedAt = new System.DateTime(2024, 1, 1) },
                new City { Id = 81, CountryId = 1, Name = "Düzce", PlateCode = "81", CreatedAt = new System.DateTime(2024, 1, 1) }
            );

            // =========================================================================================
            // UYARI / NOT: 
            // İlçe, Mahalle ve Sokak verileri Türkiye geneli için on binlerce satır tuttuğundan dolayı
            // Entity Framework Seed Data (Migration) içine gömülmemiştir. (Sistemi hantallaştırmamak adına)
            // LÜTFEN İLK KURULUMDAN SONRA BU VERİLERİ HARİCİ BİR SQL SCRİPTİ VEYA EXCEL İLE YÜKLEYİNİZ!
            // =========================================================================================


            

            // SEED AUTH SCREEN BANNERS (Kampanyalar)
            builder.Entity<GMK360.Core.Entities.Marketing.AuthScreenBanner>().HasData(
                new GMK360.Core.Entities.Marketing.AuthScreenBanner
                {
                    Id = 1,
                    Title = "Sekt?r?n Zirvesine ??k?n.",
                    Subtitle = "Yeni nesil emlak platformuna kat?larak ilanlar?n?z? milyonlara ula?t?r?n veya hayalinizdeki evi bulun.",
                    ImageUrl = "/images/auth_bg.jpg",
                    ActionText = "Hemen ?lan Ver",
                    ActionUrl = "/Property/Create",
                    IsActive = true,
                    DisplayOrder = 1,
                    CreatedAt = new System.DateTime(2024, 1, 1)
                },
                new GMK360.Core.Entities.Marketing.AuthScreenBanner
                {
                    Id = 2,
                    Title = "?lk 3 ?yeye ?zel F?rsat!",
                    Subtitle = "Bulundu?unuz ildeki ilk 3 kurumsal ?ye aras?na girin, 1 y?ll?k Premium Vitrin paketini an?nda kap?n.",
                    ImageUrl = "https://images.unsplash.com/photo-1560518883-ce09059eeffa?ixlib=rb-4.0.3&auto=format&fit=crop&w=1000&q=80",
                    ActionText = "Kampanyaya Kat?l",
                    ActionUrl = "/Account/Register?referralCode=ILK3UYE",
                    IsActive = true,
                    DisplayOrder = 2,
                    CreatedAt = new System.DateTime(2024, 1, 1)
                }
            );

            // SEED FINANCIAL OBLIGATION TYPES (Vergi ve Yasal ?demeler)
            builder.Entity<FinancialObligationType>().HasData(
                new FinancialObligationType
                {
                    Id = 1,
                    Name = "Emlak Vergisi",
                    TargetPropertyType = TargetPropertyType.All,
                    ResponsibleRole = ResponsibleRole.Owner,
                    PaymentFrequency = PaymentFrequency.Biannual,
                    FirstInstallmentMonth = 5,  // May?s
                    SecondInstallmentMonth = 11, // Kas?m
                    IsActive = true,
                    CreatedAt = new System.DateTime(2024, 1, 1)
                },
                new FinancialObligationType
                {
                    Id = 2,
                    Name = "Kira Gelir Vergisi (GMS?)",
                    TargetPropertyType = TargetPropertyType.All,
                    ResponsibleRole = ResponsibleRole.Owner,
                    PaymentFrequency = PaymentFrequency.Biannual,
                    FirstInstallmentMonth = 3,  // Mart
                    SecondInstallmentMonth = 7, // Temmuz
                    IsActive = true,
                    CreatedAt = new System.DateTime(2024, 1, 1)
                },
                new FinancialObligationType
                {
                    Id = 3,
                    Name = "?evre Temizlik Vergisi (?TV)",
                    TargetPropertyType = TargetPropertyType.All,
                    ResponsibleRole = ResponsibleRole.Tenant,
                    PaymentFrequency = PaymentFrequency.Biannual,
                    FirstInstallmentMonth = 5,
                    SecondInstallmentMonth = 11,
                    IsActive = true,
                    CreatedAt = new System.DateTime(2024, 1, 1)
                },
                new FinancialObligationType
                {
                    Id = 4,
                    Name = "?lan ve Reklam Vergisi (Tabela)",
                    TargetPropertyType = TargetPropertyType.OnlyCommercial, // Sadece ??yeri
                    ResponsibleRole = ResponsibleRole.Tenant,
                    PaymentFrequency = PaymentFrequency.Biannual,
                    FirstInstallmentMonth = 5,  // May?s
                    SecondInstallmentMonth = 11, // Kas?m
                    IsActive = true,
                    CreatedAt = new System.DateTime(2024, 1, 1)
                },
                new FinancialObligationType
                {
                    Id = 5,
                    Name = "Kira Stopaj? (Muhtasar Beyanname)",
                    TargetPropertyType = TargetPropertyType.OnlyCommercial, // Sadece ??yeri
                    ResponsibleRole = ResponsibleRole.Tenant,
                    PaymentFrequency = PaymentFrequency.Monthly, // Genelde ayl?k veya 3 ayl?k beyan edilir, ayl?k se?iyoruz
                    FirstInstallmentMonth = null,
                    SecondInstallmentMonth = null,
                    IsActive = true,
                    CreatedAt = new System.DateTime(2024, 1, 1)
                }
            );
            builder.Entity<ConsultantRating>()
                .HasOne(cr => cr.User)
                .WithMany()
                .HasForeignKey(cr => cr.UserId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<ConsultantRating>()
                .HasOne(cr => cr.Consultant)
                .WithMany()
                .HasForeignKey(cr => cr.ConsultantId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<ContactLog>()
                .HasOne(cl => cl.User)
                .WithMany()
                .HasForeignKey(cl => cl.UserId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<ContactLog>()
                .HasOne(cl => cl.Consultant)
                .WithMany()
                .HasForeignKey(cl => cl.ConsultantId)
                .OnDelete(DeleteBehavior.Restrict);
                
            builder.Entity<ContactLog>()
                .HasOne(cl => cl.ServiceProvider)
                .WithMany()
                .HasForeignKey(cl => cl.ServiceProviderId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<ServiceProvider>()
                .HasOne(sp => sp.User)
                .WithMany()
                .HasForeignKey(sp => sp.UserId)
                .OnDelete(DeleteBehavior.Restrict);
            
            builder.Entity<ServiceProviderRating>()
                .HasOne(spr => spr.ServiceProvider)
                .WithMany(sp => sp.Ratings)
                .HasForeignKey(spr => spr.ServiceProviderId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<ServiceProviderRating>()
                .HasOne(spr => spr.User)
                .WithMany()
                .HasForeignKey(spr => spr.UserId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<WalletWithdrawalRequest>()
                .HasOne(w => w.User)
                .WithMany()
                .HasForeignKey(w => w.UserId)
                .OnDelete(DeleteBehavior.Restrict);
                
            builder.Entity<UserBillingInfo>()
                .HasOne(ubi => ubi.User)
                .WithMany()
                .HasForeignKey(ubi => ubi.UserId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<InvoiceRecord>()
                .HasOne(ir => ir.User)
                .WithMany()
                .HasForeignKey(ir => ir.UserId)
                .OnDelete(DeleteBehavior.Restrict);

            // EidsValidationLog
            builder.Entity<EidsValidationLog>()
                .HasOne(e => e.Property)
                .WithMany(p => p.EidsLogs)
                .HasForeignKey(e => e.PropertyId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<EidsValidationLog>()
                .HasOne(e => e.Consultant)
                .WithMany(u => u.EidsLogs)
                .HasForeignKey(e => e.ConsultantId)
                .OnDelete(DeleteBehavior.Restrict);

            // M?lk Muhasebesi Konfig?rasyonlar? (Masa?st?/?zel ?simlendirmeler)
            builder.Entity<LiabilityType>().ToTable("tbl_gmk_YukumlulukTipleri");
            builder.Entity<LiabilityType>().Property(l => l.Name).HasColumnName("TipAdi").HasMaxLength(100);
            builder.Entity<LiabilityType>().Property(l => l.Category).HasColumnName("Kategori").HasMaxLength(50);
            builder.Entity<LiabilityType>().Property(l => l.IsSystemType).HasColumnName("SistemTipiMi");

            builder.Entity<PropertyPayment>().ToTable("tbl_gmk_Odemeler");
            builder.Entity<PropertyPayment>().Property(p => p.PropertyId).HasColumnName("MulkId");
            builder.Entity<PropertyPayment>().Property(p => p.LiabilityTypeId).HasColumnName("YukumlulukTipId");
            builder.Entity<PropertyPayment>().Property(p => p.Period).HasColumnName("Donem").HasMaxLength(20);
            builder.Entity<PropertyPayment>().Property(p => p.Amount).HasColumnName("Tutar").HasColumnType("decimal(18,2)");
            builder.Entity<PropertyPayment>().Property(p => p.DueDate).HasColumnName("SonOdemeTarihi").HasColumnType("date");
            builder.Entity<PropertyPayment>().Property(p => p.IsPaid).HasColumnName("OdendiMi");
            builder.Entity<PropertyPayment>().Property(p => p.PaymentDate).HasColumnName("OdemeTarihi");
            builder.Entity<PropertyPayment>().Property(p => p.Description).HasColumnName("Aciklama");
            
            builder.Entity<PropertyPayment>()
                .HasOne(p => p.Property)
                .WithMany()
                .HasForeignKey(p => p.PropertyId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.Entity<PropertyPayment>()
                .HasOne(p => p.LiabilityType)
                .WithMany(l => l.Payments)
                .HasForeignKey(p => p.LiabilityTypeId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<DigitalDocument>().ToTable("tbl_gmk_Dokumanlar");
            builder.Entity<DigitalDocument>().Property(d => d.RelatedTable).HasColumnName("BagliTablo").HasMaxLength(50);
            builder.Entity<DigitalDocument>().Property(d => d.RelatedRecordId).HasColumnName("BagliKayitId");
            builder.Entity<DigitalDocument>().Property(d => d.FilePath).HasColumnName("DosyaYolu");
            builder.Entity<DigitalDocument>().Property(d => d.Extension).HasColumnName("Uzanti").HasMaxLength(10);
            builder.Entity<DigitalDocument>().Property(d => d.CreatedAt).HasColumnName("YuklenmeTarihi");

            // Paket ve Abonelik Konfig?rasyonlar?
            builder.Entity<SubscriptionPackage>().ToTable("tbl_gmk_AbonelikPaketleri");
            builder.Entity<UserSubscription>().ToTable("tbl_gmk_KullaniciAbonelikleri");

            builder.Entity<UserSubscription>()
                .HasOne(us => us.User)
                .WithMany(u => u.Subscriptions)
                .HasForeignKey(us => us.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.Entity<UserSubscription>()
                .HasOne(us => us.Package)
                .WithMany(p => p.UserSubscriptions)
                .HasForeignKey(us => us.PackageId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<UserSubscription>()
                .HasOne(us => us.DiscountPolicy)
                .WithMany()
                .HasForeignKey(us => us.DiscountPolicyId)
                .OnDelete(DeleteBehavior.SetNull);

            // Dijital S?zle?meler
            builder.Entity<DigitalContract>().ToTable("tbl_gmk_DijitalSozlesmeler");
            
            builder.Entity<DigitalContract>()
                .HasOne(dc => dc.CreatorUser)
                .WithMany()
                .HasForeignKey(dc => dc.CreatorUserId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<DigitalContract>()
                .HasOne(dc => dc.SecondPartyUser)
                .WithMany()
                .HasForeignKey(dc => dc.SecondPartyUserId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<DigitalContract>()
                .HasOne(dc => dc.Property)
                .WithMany()
                .HasForeignKey(dc => dc.PropertyId)
                .OnDelete(DeleteBehavior.SetNull);

            // Bina ve Site Y?netim Mod?l? ?li?kileri ve Decimal Hassasiyetleri
            builder.Entity<BuildingExpense>()
                .Property(be => be.TotalAmount)
                .HasPrecision(18, 2);

            builder.Entity<Building>()
                .HasOne(b => b.ManagerUser)
                .WithMany()
                .HasForeignKey(b => b.ManagerUserId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<Building>()
                .HasOne(b => b.District)
                .WithMany()
                .HasForeignKey(b => b.DistrictId)
                .OnDelete(DeleteBehavior.Restrict);
                
            builder.Entity<Building>()
                .HasOne(b => b.City)
                .WithMany()
                .HasForeignKey(b => b.CityId)
                .OnDelete(DeleteBehavior.Restrict);
                
            builder.Entity<Building>()
                .HasOne(b => b.Neighborhood)
                .WithMany()
                .HasForeignKey(b => b.NeighborhoodId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<BuildingUnit>()
                .HasOne(bu => bu.OwnerUser)
                .WithMany()
                .HasForeignKey(bu => bu.OwnerUserId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<BuildingUnit>()
                .HasOne(bu => bu.TenantUser)
                .WithMany()
                .HasForeignKey(bu => bu.TenantUserId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<HousingComplex>()
                .HasOne(hc => hc.ManagementCompany)
                .WithMany(mc => mc.ManagedComplexes)
                .HasForeignKey(hc => hc.ManagementCompanyId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<HousingComplex>()
                .HasOne(hc => hc.City)
                .WithMany()
                .HasForeignKey(hc => hc.CityId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<HousingComplex>()
                .HasOne(hc => hc.District)
                .WithMany()
                .HasForeignKey(hc => hc.DistrictId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<HousingComplex>()
                .HasOne(hc => hc.Neighborhood)
                .WithMany()
                .HasForeignKey(hc => hc.NeighborhoodId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<HousingComplex>()
                .HasOne(hc => hc.Street)
                .WithMany()
                .HasForeignKey(hc => hc.StreetId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<Building>()
                .HasOne(b => b.HousingComplex)
                .WithMany(hc => hc.Buildings)
                .HasForeignKey(b => b.HousingComplexId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<BuildingExpense>()
                .HasOne(be => be.HousingComplex)
                .WithMany()
                .HasForeignKey(be => be.HousingComplexId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<UnitDebt>()
                .Property(ud => ud.Amount)
                .HasPrecision(18, 2);

            builder.Entity<UnitDebt>()
                .HasOne(ud => ud.BuildingUnit)
                .WithMany(bu => bu.Debts)
                .HasForeignKey(ud => ud.BuildingUnitId)
                .OnDelete(DeleteBehavior.Restrict); // Cascade delete loop'u engellemek i?in

            builder.Entity<UnitDebt>()
                .HasOne(ud => ud.BuildingExpense)
                .WithMany()
                .HasForeignKey(ud => ud.BuildingExpenseId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.Entity<UnitDebt>()
                .HasOne(ud => ud.ResidencyPeriod)
                .WithMany(rp => rp.Debts)
                .HasForeignKey(ud => ud.ResidencyPeriodId)
                .OnDelete(DeleteBehavior.SetNull);

            builder.Entity<ResidencyPeriod>()
                .HasOne(rp => rp.BuildingUnit)
                .WithMany()
                .HasForeignKey(rp => rp.BuildingUnitId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<ResidencyPeriod>()
                .HasOne(rp => rp.ResidentUser)
                .WithMany()
                .HasForeignKey(rp => rp.ResidentUserId)
                .OnDelete(DeleteBehavior.SetNull);

            builder.Entity<ApprovalRequest>()
                .HasOne(ar => ar.Building)
                .WithMany()
                .HasForeignKey(ar => ar.BuildingId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<BuildingStaff>()
                .HasOne(bs => bs.Building)
                .WithMany()
                .HasForeignKey(bs => bs.BuildingId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<BuildingFixedExpense>()
                .HasOne(bfe => bfe.Building)
                .WithMany()
                .HasForeignKey(bfe => bfe.BuildingId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<BuildingStaffLeave>()
                .HasOne(bsl => bsl.Staff)
                .WithMany(s => s.Leaves)
                .HasForeignKey(bsl => bsl.BuildingStaffId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.Entity<BuildingStaffMonthlyPayroll>()
                .HasOne(bsp => bsp.Staff)
                .WithMany(s => s.MonthlyPayrolls)
                .HasForeignKey(bsp => bsp.BuildingStaffId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.Entity<BuildingTaskTicket>()
                .HasOne(t => t.Building)
                .WithMany()
                .HasForeignKey(t => t.BuildingId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<BuildingTaskTicket>()
                .HasOne(t => t.BuildingUnit)
                .WithMany()
                .HasForeignKey(t => t.BuildingUnitId)
                .OnDelete(DeleteBehavior.SetNull);

            builder.Entity<BuildingTaskTicket>()
                .HasOne(t => t.AssignedStaff)
                .WithMany()
                .HasForeignKey(t => t.AssignedStaffId)
                .OnDelete(DeleteBehavior.SetNull);

            // ?n?aat Y?netimi ?li?kileri (Cascade Delete Loop ?nleme)
            builder.Entity<UnitMaterialSelection>()
                .HasOne(ums => ums.SelectedByUser)
                .WithMany()
                .HasForeignKey(ums => ums.SelectedByUserId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<ConstructionTask>()
                .HasOne(ct => ct.AssignedToUser)
                .WithMany()
                .HasForeignKey(ct => ct.AssignedToUserId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<ProjectMaterialCatalog>()
                .Property(pmc => pmc.PriceDifference)
                .HasPrecision(18, 2);

            builder.Entity<Building>()
                .HasOne(b => b.ConstructionProject)
                .WithMany(p => p.Blocks)
                .HasForeignKey(b => b.ConstructionProjectId)
                .OnDelete(DeleteBehavior.SetNull);

            // ConstructionProject Hiyerarşi (Master / Sub-Projects)
            builder.Entity<ConstructionProject>()
                .HasOne(p => p.ParentProject)
                .WithMany(p => p.SubProjects)
                .HasForeignKey(p => p.ParentProjectId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<ConstructionProject>()
                .HasOne(p => p.RelatedAmenity)
                .WithMany()
                .HasForeignKey(p => p.RelatedAmenityId)
                .OnDelete(DeleteBehavior.Restrict);

            // Renovation Relationships (Cascade loop ?nleme)
            builder.Entity<RenovationRequest>()
                .HasOne(rr => rr.User)
                .WithMany()
                .HasForeignKey(rr => rr.UserId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<RenovationOffer>()
                .HasOne(ro => ro.ServiceProvider)
                .WithMany()
                .HasForeignKey(ro => ro.ServiceProviderId)
                .OnDelete(DeleteBehavior.SetNull);

            builder.Entity<RenovationOffer>()
                .Property(ro => ro.Price)
                .HasPrecision(18, 2);

            // B2B MarketPlace Decimal Precision & Relations
            builder.Entity<Quotation>().Property(q => q.LaborCost).HasPrecision(18, 2);
            builder.Entity<Quotation>().Property(q => q.MaterialCost).HasPrecision(18, 2);
            builder.Entity<MaterialPriceInquiry>().Property(m => m.QuotedPrice).HasPrecision(18, 2);
            
            // Financial Architecture Decimal Precision
            builder.Entity<PaymentTransaction>().Property(p => p.Amount).HasPrecision(18, 2);
            builder.Entity<PaymentTransaction>().Property(p => p.PlatformCommissionAmount).HasPrecision(18, 2);
            builder.Entity<PaymentTransaction>().Property(p => p.NetReceiverAmount).HasPrecision(18, 2);
            
            builder.Entity<PlatformCommissionRate>().Property(p => p.Percentage).HasPrecision(18, 2);
            builder.Entity<PlatformCommissionRate>().Property(p => p.FixedFee).HasPrecision(18, 2);
            
            // Short-Term Rental Decimal Precision
            builder.Entity<Reservation>().Property(r => r.TotalPrice).HasPrecision(18, 2);

            // Cascade rules for B2B relations
            builder.Entity<SupplierTradesmanRelation>()
                .HasOne(str => str.SupplierUser)
                .WithMany()
                .HasForeignKey(str => str.SupplierUserId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<SupplierTradesmanRelation>()
                .HasOne(str => str.TradesmanUser)
                .WithMany()
                .HasForeignKey(str => str.TradesmanUserId)
                .OnDelete(DeleteBehavior.Restrict);

            // PHASE 8: Support Tickets Cascade rules
            builder.Entity<SupportTicket>()
                .HasOne(st => st.CreatorUser)
                .WithMany()
                .HasForeignKey(st => st.CreatorUserId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<SupportTicket>()
                .HasOne(st => st.AssignedToUser)
                .WithMany()
                .HasForeignKey(st => st.AssignedToUserId)
                .OnDelete(DeleteBehavior.Restrict);

            // PHASE 9: Escrow and Financial configurations
            builder.Entity<EscrowTransaction>()
                .HasOne(e => e.SellerUser)
                .WithMany()
                .HasForeignKey(e => e.SellerUserId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<EscrowTransaction>()
                .HasOne(e => e.ReferrerUser)
                .WithMany()
                .HasForeignKey(e => e.ReferrerUserId)
                .OnDelete(DeleteBehavior.Restrict);

            // Ensure decimal precision for financial tables
            builder.Entity<EscrowTransaction>().Property(e => e.TotalAmount).HasColumnType("decimal(18,2)");
            builder.Entity<EscrowTransaction>().Property(e => e.PlatformCommissionGross).HasColumnType("decimal(18,2)");
            builder.Entity<EscrowTransaction>().Property(e => e.SellerGrossAmount).HasColumnType("decimal(18,2)");
            builder.Entity<EscrowTransaction>().Property(e => e.SellerTaxAmount).HasColumnType("decimal(18,2)");
            builder.Entity<EscrowTransaction>().Property(e => e.SellerNetAmount).HasColumnType("decimal(18,2)");
            builder.Entity<EscrowTransaction>().Property(e => e.ReferrerGrossAmount).HasColumnType("decimal(18,2)");
            builder.Entity<EscrowTransaction>().Property(e => e.ReferrerTaxAmount).HasColumnType("decimal(18,2)");
            builder.Entity<EscrowTransaction>().Property(e => e.ReferrerNetAmount).HasColumnType("decimal(18,2)");

            builder.Entity<SystemFund>().Property(f => f.Percentage).HasColumnType("decimal(5,2)");
            builder.Entity<SystemFund>().Property(f => f.Balance).HasColumnType("decimal(18,2)");
            
            builder.Entity<SystemFundTransaction>().Property(t => t.Amount).HasColumnType("decimal(18,2)");
            
            builder.Entity<GlobalFinanceSettings>().Property(s => s.DefaultWithholdingTaxRate).HasColumnType("decimal(5,2)");
            builder.Entity<GlobalFinanceSettings>().Property(s => s.MinimumWithdrawalAmount).HasColumnType("decimal(18,2)");
            
            builder.Entity<UserFinancialProfile>().Property(p => p.CustomWithholdingTaxRate).HasColumnType("decimal(5,2)");

            builder.Entity<PaymentTransaction>()
                .HasOne(pt => pt.SenderUser)
                .WithMany()
                .HasForeignKey(pt => pt.SenderUserId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<UniversalSurvey>()
                .HasOne(us => us.SenderUser)
                .WithMany()
                .HasForeignKey(us => us.SenderUserId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<UniversalSurvey>()
                .HasOne(us => us.TargetUser)
                .WithMany()
                .HasForeignKey(us => us.TargetUserId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<MaterialPriceInquiry>()
                .HasOne(m => m.TradesmanUser)
                .WithMany()
                .HasForeignKey(m => m.TradesmanUserId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<MaterialPriceInquiry>()
                .HasOne(m => m.SupplierUser)
                .WithMany()
                .HasForeignKey(m => m.SupplierUserId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<Quotation>()
                .HasOne(q => q.TradesmanUser)
                .WithMany()
                .HasForeignKey(q => q.TradesmanUserId)
                .OnDelete(DeleteBehavior.Restrict);

            
            // SupplierCurrentAccount relationships
            builder.Entity<GMK360.Core.Entities.Finance.SupplierCurrentAccount>()
                .HasOne(s => s.Agency)
                .WithMany()
                .HasForeignKey(s => s.AgencyId)
                .OnDelete(DeleteBehavior.Restrict);
                
            builder.Entity<GMK360.Core.Entities.Finance.SupplierCurrentAccount>()
                .HasOne(s => s.PhonebookContact)
                .WithMany()
                .HasForeignKey(s => s.PhonebookContactId)
                .OnDelete(DeleteBehavior.Restrict);
                
                        // B2BQuoteInvite
            builder.Entity<GMK360.Core.Entities.B2B.B2BQuoteInvite>()
                .HasOne(i => i.QuoteRequest)
                .WithMany(qr => qr.Invites)
                .HasForeignKey(i => i.QuoteRequestId)
                .OnDelete(DeleteBehavior.Restrict);
                
            // B2BQuoteInviteItem relationships
            builder.Entity<GMK360.Core.Entities.B2B.B2BQuoteInviteItem>()
                .HasOne(i => i.QuoteInvite)
                .WithMany(inv => inv.InviteItems)
                .HasForeignKey(i => i.B2BQuoteInviteId)
                .OnDelete(DeleteBehavior.Cascade);
                
            builder.Entity<GMK360.Core.Entities.B2B.B2BQuoteInviteItem>()
                .HasOne(i => i.QuoteItem)
                .WithMany()
                .HasForeignKey(i => i.B2BQuoteItemId)
                .OnDelete(DeleteBehavior.Restrict);

            // ============================================================
            // DECIMAL PRECISION CONFIGURATION (COPILOT)
            
            // SupplierCurrentAccount relationships
            builder.Entity<GMK360.Core.Entities.Finance.SupplierCurrentAccount>()
                .HasOne(s => s.Agency)
                .WithMany()
                .HasForeignKey(s => s.AgencyId)
                .OnDelete(DeleteBehavior.Restrict);
                
            builder.Entity<GMK360.Core.Entities.Finance.SupplierCurrentAccount>()
                .HasOne(s => s.PhonebookContact)
                .WithMany()
                .HasForeignKey(s => s.PhonebookContactId)
                .OnDelete(DeleteBehavior.Restrict);
                
                        // B2BQuoteInvite
            builder.Entity<GMK360.Core.Entities.B2B.B2BQuoteInvite>()
                .HasOne(i => i.QuoteRequest)
                .WithMany(qr => qr.Invites)
                .HasForeignKey(i => i.QuoteRequestId)
                .OnDelete(DeleteBehavior.Restrict);
                
            // B2BQuoteInviteItem relationships
            builder.Entity<GMK360.Core.Entities.B2B.B2BQuoteInviteItem>()
                .HasOne(i => i.QuoteInvite)
                .WithMany(inv => inv.InviteItems)
                .HasForeignKey(i => i.B2BQuoteInviteId)
                .OnDelete(DeleteBehavior.Cascade);
                
            builder.Entity<GMK360.Core.Entities.B2B.B2BQuoteInviteItem>()
                .HasOne(i => i.QuoteItem)
                .WithMany()
                .HasForeignKey(i => i.B2BQuoteItemId)
                .OnDelete(DeleteBehavior.Restrict);

            // ============================================================
            builder.Entity<Property>().Property(p => p.Price).HasPrecision(18, 2);
            builder.Entity<Property>().Property(p => p.Dues).HasPrecision(18, 2);
            builder.Entity<WalletTransaction>().Property(w => w.Amount).HasPrecision(18, 2);
            builder.Entity<UserWalletTransaction>().Property(w => w.Amount).HasPrecision(18, 2);
            builder.Entity<ExchangeRate>().Property(e => e.UsdRate).HasPrecision(18, 4);
            builder.Entity<ExchangeRate>().Property(e => e.EurRate).HasPrecision(18, 4);

            
            // SupplierCurrentAccount relationships
            builder.Entity<GMK360.Core.Entities.Finance.SupplierCurrentAccount>()
                .HasOne(s => s.Agency)
                .WithMany()
                .HasForeignKey(s => s.AgencyId)
                .OnDelete(DeleteBehavior.Restrict);
                
            builder.Entity<GMK360.Core.Entities.Finance.SupplierCurrentAccount>()
                .HasOne(s => s.PhonebookContact)
                .WithMany()
                .HasForeignKey(s => s.PhonebookContactId)
                .OnDelete(DeleteBehavior.Restrict);
                
                        // B2BQuoteInvite
            builder.Entity<GMK360.Core.Entities.B2B.B2BQuoteInvite>()
                .HasOne(i => i.QuoteRequest)
                .WithMany(qr => qr.Invites)
                .HasForeignKey(i => i.QuoteRequestId)
                .OnDelete(DeleteBehavior.Restrict);
                
            // B2BQuoteInviteItem relationships
            builder.Entity<GMK360.Core.Entities.B2B.B2BQuoteInviteItem>()
                .HasOne(i => i.QuoteInvite)
                .WithMany(inv => inv.InviteItems)
                .HasForeignKey(i => i.B2BQuoteInviteId)
                .OnDelete(DeleteBehavior.Cascade);
                
            builder.Entity<GMK360.Core.Entities.B2B.B2BQuoteInviteItem>()
                .HasOne(i => i.QuoteItem)
                .WithMany()
                .HasForeignKey(i => i.B2BQuoteItemId)
                .OnDelete(DeleteBehavior.Restrict);

            // ============================================================
            // PERFORMANCE INDEXES (COPILOT)
            
            // SupplierCurrentAccount relationships
            builder.Entity<GMK360.Core.Entities.Finance.SupplierCurrentAccount>()
                .HasOne(s => s.Agency)
                .WithMany()
                .HasForeignKey(s => s.AgencyId)
                .OnDelete(DeleteBehavior.Restrict);
                
            builder.Entity<GMK360.Core.Entities.Finance.SupplierCurrentAccount>()
                .HasOne(s => s.PhonebookContact)
                .WithMany()
                .HasForeignKey(s => s.PhonebookContactId)
                .OnDelete(DeleteBehavior.Restrict);
                
                        // B2BQuoteInvite
            builder.Entity<GMK360.Core.Entities.B2B.B2BQuoteInvite>()
                .HasOne(i => i.QuoteRequest)
                .WithMany(qr => qr.Invites)
                .HasForeignKey(i => i.QuoteRequestId)
                .OnDelete(DeleteBehavior.Restrict);
                
            // B2BQuoteInviteItem relationships
            builder.Entity<GMK360.Core.Entities.B2B.B2BQuoteInviteItem>()
                .HasOne(i => i.QuoteInvite)
                .WithMany(inv => inv.InviteItems)
                .HasForeignKey(i => i.B2BQuoteInviteId)
                .OnDelete(DeleteBehavior.Cascade);
                
            builder.Entity<GMK360.Core.Entities.B2B.B2BQuoteInviteItem>()
                .HasOne(i => i.QuoteItem)
                .WithMany()
                .HasForeignKey(i => i.B2BQuoteItemId)
                .OnDelete(DeleteBehavior.Restrict);

            // ============================================================
            builder.Entity<Property>().HasIndex(p => new { p.IsDeleted, p.StatusId, p.CreatedAt }).HasDatabaseName("IX_Property_Status_Created");
            builder.Entity<Property>().HasIndex(p => new { p.UserId, p.IsDeleted }).HasDatabaseName("IX_Property_User");
            builder.Entity<Property>().HasIndex(p => new { p.BuildingId, p.IsDeleted }).HasDatabaseName("IX_Property_Building");
            builder.Entity<Property>().HasIndex(p => new { p.Price, p.StatusId, p.IsDeleted }).HasDatabaseName("IX_Property_Price_Status");
            
            builder.Entity<Building>().HasIndex(b => new { b.CityId, b.DistrictId, b.NeighborhoodId }).HasDatabaseName("IX_Building_Location");
            builder.Entity<Building>().HasIndex(b => b.StreetId).HasDatabaseName("IX_Building_Street");
            
            builder.Entity<PropertyImage>().HasIndex(p => new { p.PropertyId, p.SortOrder }).HasDatabaseName("IX_PropertyImage_Property_Sort");
            builder.Entity<PropertyImage>().HasIndex(p => p.PropertyId).HasDatabaseName("IX_PropertyImage_Property");
            
            builder.Entity<UserFavorite>().HasIndex(u => new { u.UserId, u.CreatedAt }).HasDatabaseName("IX_UserFavorite_User_Created");

            // ProgramAgenda Engine Relations (Avoid SQL Server multiple cascade paths)
            builder.Entity<GMK360.Core.Entities.ProgramAgenda.ProgramAgendaTemplateStep>()
                .HasOne(s => s.Template)
                .WithMany(t => t.Steps)
                .HasForeignKey(s => s.TemplateId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.Entity<GMK360.Core.Entities.ProgramAgenda.ProgramAgendaStepRule>()
                .HasOne(r => r.TemplateStep)
                .WithMany(s => s.Rules)
                .HasForeignKey(r => r.TemplateStepId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.Entity<GMK360.Core.Entities.ProgramAgenda.ProgramAgendaEvent>()
                .HasOne(e => e.Template)
                .WithMany()
                .HasForeignKey(e => e.TemplateId)
                .OnDelete(DeleteBehavior.SetNull);

            builder.Entity<GMK360.Core.Entities.ProgramAgenda.ProgramAgendaTask>()
                .HasOne(t => t.Event)
                .WithMany(e => e.Tasks)
                .HasForeignKey(t => t.EventId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.Entity<GMK360.Core.Entities.ProgramAgenda.ProgramAgendaTask>()
                .HasOne(t => t.TemplateStep)
                .WithMany()
                .HasForeignKey(t => t.TemplateStepId)
                .OnDelete(DeleteBehavior.NoAction);
        }
    }
}






























