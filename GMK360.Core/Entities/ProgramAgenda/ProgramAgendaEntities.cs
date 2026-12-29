using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace GMK360.Core.Entities.ProgramAgenda
{
    /// <summary>
    /// Modüllerden bağımsız programlanabilir iş / prosedür şablonu (Beton Dökümü, Genel Kurul, Kiracı Takibi vb.).
    /// </summary>
    public class ProgramAgendaTemplate : BaseEntity
    {
        public int AgencyId { get; set; }

        [Required]
        [MaxLength(160)]
        public string Name { get; set; } = "";

        /// <summary>
        /// "Santiye", "BinaYonetimi", "KiraciTakibi", "Genel"
        /// </summary>
        [Required]
        [MaxLength(40)]
        public string ModuleCategory { get; set; } = "Santiye";

        [MaxLength(500)]
        public string? Description { get; set; }

        /// <summary>
        /// İsteğe bağlı Faz 1..8 etiketi (ör: "Faz 1: Yıkım & Zemin")
        /// </summary>
        [MaxLength(60)]
        public string? PhaseTag { get; set; }

        /// <summary>
        /// Bu aşama tamamlandığında önerilecek/başlatılacak bir sonraki prosedür şablonu (ör: Yıkım Hazırlık -> Yıkıma Başlanacak)
        /// </summary>
        public int? NextTemplateId { get; set; }

        public bool IsActive { get; set; } = true;

        public virtual ICollection<ProgramAgendaTemplateStep> Steps { get; set; } = new List<ProgramAgendaTemplateStep>();
    }

    /// <summary>
    /// Şablona bağlı T-X / T=0 / T+Y bağıl zamanlı görev veya kontrol adımı.
    /// </summary>
    public class ProgramAgendaTemplateStep : BaseEntity
    {
        public int TemplateId { get; set; }

        [ForeignKey(nameof(TemplateId))]
        public virtual ProgramAgendaTemplate Template { get; set; } = null!;

        public int StepOrder { get; set; }

        [Required]
        [MaxLength(220)]
        public string Title { get; set; } = "";

        /// <summary>
        /// Ana tarihe (T-0) göre gün farkı (-4, -3, -1, 0, +1, +7, +28 vb.)
        /// </summary>
        public int OffsetDays { get; set; }

        /// <summary>
        /// "Operasyon", "ISG", "Ekipman", "KaliteTest", "ResmiIzin", "Idari"
        /// </summary>
        [Required]
        [MaxLength(40)]
        public string CategoryName { get; set; } = "Operasyon";

        /// <summary>
        /// "Gorev" (Task) veya "Kontrol" (Checklist / Gate)
        /// </summary>
        [Required]
        [MaxLength(30)]
        public string StepType { get; set; } = "Gorev";

        /// <summary>
        /// Kritik uyarı / kapı bayrağı (esnek saha uyarısı veya isteğe bağlı kilit)
        /// </summary>
        public bool IsMandatoryGate { get; set; } = false;

        [Required]
        [MaxLength(100)]
        public string DefaultRoleName { get; set; } = "Şantiye Şefi";

        [MaxLength(300)]
        public string? RequiredEquipmentOrAsset { get; set; }

        [MaxLength(300)]
        public string? WeatherConditionRule { get; set; }

        public bool RequiresResult { get; set; } = false;

        public int? ExpectedResultDays { get; set; }

        [MaxLength(600)]
        public string? Instructions { get; set; }

        [MaxLength(10)]
        public string? ScheduledTime { get; set; }

        // İsteğe bağlı alt prosedür / zincirleme kural bağlantısı (örn. "Demir teste gönderilecek" kendi alt şablonunu tetikleyebilir)
        public int? LinkedSubTemplateId { get; set; }

        public virtual ICollection<ProgramAgendaStepRule> Rules { get; set; } = new List<ProgramAgendaStepRule>();
    }

    /// <summary>
    /// Bir adımın sonucu "Olumsuz" veya "Gecikti" olduğunda otomatik açılacak takip / düzeltme aksiyonu.
    /// </summary>
    public class ProgramAgendaStepRule : BaseEntity
    {
        public int TemplateStepId { get; set; }

        [ForeignKey(nameof(TemplateStepId))]
        public virtual ProgramAgendaTemplateStep TemplateStep { get; set; } = null!;

        /// <summary>
        /// "Olumsuz", "Olumlu", "Gecikti"
        /// </summary>
        [Required]
        [MaxLength(30)]
        public string TriggerOutcome { get; set; } = "Olumsuz";

        /// <summary>
        /// "YeniGorevAc", "KritikUyari", "SonrakiAdimiDurdur"
        /// </summary>
        [Required]
        [MaxLength(40)]
        public string ActionType { get; set; } = "YeniGorevAc";

        [Required]
        [MaxLength(220)]
        public string ActionTitle { get; set; } = "";

        /// <summary>
        /// Kural tetiklendiği günden kaç gün sonraya görev açılacağı (+1, +21 vb.)
        /// </summary>
        public int ActionOffsetDays { get; set; } = 1;

        [Required]
        [MaxLength(100)]
        public string TargetRoleName { get; set; } = "Şantiye Şefi";

        [MaxLength(500)]
        public string? ActionNotes { get; set; }
    }

    /// <summary>
    /// Takvime tarih girilerek başlatılmış gerçek olay (örn. "A Blok 3. Kat Beton Dökümü").
    /// TargetModule ve ReferenceId ile tüm GMK360 modüllerinden bağımsız bağlanabilir.
    /// </summary>
    public class ProgramAgendaEvent : BaseEntity
    {
        public int AgencyId { get; set; }

        public int? TemplateId { get; set; }

        [ForeignKey(nameof(TemplateId))]
        public virtual ProgramAgendaTemplate? Template { get; set; }

        [Required]
        [MaxLength(200)]
        public string EventTitle { get; set; } = "";

        /// <summary>
        /// "Santiye", "BinaYonetimi", "KiraciTakibi", "Genel"
        /// </summary>
        [Required]
        [MaxLength(40)]
        public string TargetModule { get; set; } = "Santiye";

        public int? ReferenceId { get; set; }

        [MaxLength(200)]
        public string? ReferenceLabel { get; set; }

        /// <summary>
        /// Ana olay tarihi (T-0)
        /// </summary>
        public DateTime AnchorDate { get; set; }

        [MaxLength(500)]
        public string? AssignedCrewSummary { get; set; }

        [MaxLength(120)]
        public string? WeatherNote { get; set; }

        /// <summary>
        /// "Aktif", "Tamamlandi", "Iptal"
        /// </summary>
        [Required]
        [MaxLength(30)]
        public string Status { get; set; } = "Aktif";

        /// <summary>
        /// Şablonsuz / tekil hızlı saha kaydı veya günlük masraf olayı mı?
        /// </summary>
        public bool IsAdHoc { get; set; } = false;

        public virtual ICollection<ProgramAgendaTask> Tasks { get; set; } = new List<ProgramAgendaTask>();
    }

    /// <summary>
    /// Şablondan T-0'a göre otomatik tarihlenmiş (veya kural tarafından üretilmiş) gerçek ajanda görevi.
    /// </summary>
    public class ProgramAgendaTask : BaseEntity
    {
        public int EventId { get; set; }

        [ForeignKey(nameof(EventId))]
        public virtual ProgramAgendaEvent Event { get; set; } = null!;

        public int? TemplateStepId { get; set; }

        [ForeignKey(nameof(TemplateStepId))]
        public virtual ProgramAgendaTemplateStep? TemplateStep { get; set; }

        [Required]
        [MaxLength(220)]
        public string Title { get; set; } = "";

        public int OffsetDays { get; set; }

        public DateTime DueDate { get; set; }

        [Required]
        [MaxLength(40)]
        public string CategoryName { get; set; } = "Operasyon";

        [Required]
        [MaxLength(30)]
        public string StepType { get; set; } = "Gorev";

        public bool IsMandatoryGate { get; set; }

        [Required]
        [MaxLength(100)]
        public string AssignedRoleName { get; set; } = "Şantiye Şefi";

        [MaxLength(160)]
        public string? AssignedPersonOrTeam { get; set; }

        [MaxLength(300)]
        public string? RequiredEquipmentOrAsset { get; set; }

        [MaxLength(300)]
        public string? WeatherConditionRule { get; set; }

        public bool RequiresResult { get; set; }

        public int? ExpectedResultDays { get; set; }

        /// <summary>
        /// "Bekliyor", "Tamamlandi", "Olumlu", "Olumsuz", "MazeretleGecildi", "Ertelendi"
        /// </summary>
        [Required]
        [MaxLength(30)]
        public string Status { get; set; } = "Bekliyor";

        [MaxLength(600)]
        public string? ResultNote { get; set; }

        public DateTime? CompletedAt { get; set; }

        public bool IsAutoTriggeredByRule { get; set; } = false;

        // Ekip, Akşamdan Atama, Erken Bildirim, Süre & Devir
        [Required]
        [MaxLength(30)]
        public string TeamType { get; set; } = "KendiEkibimiz";

        [Required]
        [MaxLength(40)]
        public string DispatchStatus { get; set; } = "Atandi";

        [MaxLength(400)]
        public string? DispatchNote { get; set; }

        public DateTime? StartedAt { get; set; }

        public int? DurationMinutes { get; set; }

        public int CarryOverCount { get; set; } = 0;

        // Kök Neden ("Bu iş neden çıktı?")
        [MaxLength(60)]
        public string? RootCauseCategory { get; set; }

        [MaxLength(400)]
        public string? RootCauseNote { get; set; }

        // PWA Önce / Sonra Fotoğraf Kanıtları
        [MaxLength(400)]
        public string? BeforePhotoPath { get; set; }

        [MaxLength(400)]
        public string? AfterPhotoPath { get; set; }

        // Günlük Masraf & Ödeme Talimatı
        [Column(TypeName = "decimal(18,2)")]
        public decimal? CostAmount { get; set; }

        [MaxLength(40)]
        public string? CostType { get; set; }

        [MaxLength(150)]
        public string? PaymentRecipient { get; set; }

        [MaxLength(30)]
        public string? PaymentStatus { get; set; }

        // Saat (ör. "08:00"), Öncelik Sırası (aynı saatte birden fazla kişi) & Mesai
        [MaxLength(10)]
        public string? ScheduledTime { get; set; }

        public int SortOrder { get; set; } = 1;

        public bool IsOvertime { get; set; } = false;

        // Seçmeli Google Takvim tipi hatırlatıcı (dakika: 0=saatinde, 60=1 saat önce, 1440=1 gün önce, 4320=3 gün önce)
        public int? ReminderMinutesBefore { get; set; }

        // Rehber / Personel / İşçi bağlantısı ("Personel", "Isci", "Taseron", "Makam")
        [MaxLength(30)]
        public string? AssignedTargetType { get; set; }

        public int? AssignedTargetId { get; set; }

        // Şefin bitiş/öneri fotoğrafını görüp onaylaması
        public bool ChefReviewed { get; set; } = false;
        public DateTime? ChefReviewedAt { get; set; }

        // İş bitmeden sahadan gelen karşılıklı iletişim (malzeme yok / hata var / soru)
        [MaxLength(30)]
        public string? FieldIssueStatus { get; set; } // null, "CevapBekliyor", "Cevaplandi"

        [MaxLength(500)]
        public string? FieldQuestionNote { get; set; }

        [MaxLength(400)]
        public string? FieldQuestionPhotoPath { get; set; }

        [MaxLength(500)]
        public string? ChefReplyNote { get; set; }

        public DateTime? ChefRepliedAt { get; set; }

        // Toplantı & Karar Masası bağlantısı (AgendaRecord.Id)
        public int? LinkedMeetingRecordId { get; set; }

        // Yazdıkça büyüyen uzun hatırlatma / talimat notu
        [MaxLength(1500)]
        public string? TaskNote { get; set; }

        // Tarihsiz (başlangıç tarihi konana kadar şef ajandasında sabit kalan işler)
        public bool IsUnscheduled { get; set; } = false;

        public int? PendingTemplateId { get; set; }

        [MaxLength(120)]
        public string? HandoffSource { get; set; }

        // Araç / Vinç / Loder Kiralama, Acil Yevmiye ve Kasa / Finans Köprüsü
        [MaxLength(30)]
        public string? OperationMode { get; set; } // null, "AracKiralama", "AracBulunacak", "AcilYevmiye"

        public int? LinkedVehicleId { get; set; }

        [MaxLength(50)]
        public string? LinkedRentalLogId { get; set; }

        [MaxLength(30)]
        public string? VehiclePlate { get; set; }

        [MaxLength(100)]
        public string? MachineType { get; set; }

        [MaxLength(150)]
        public string? SupplierCompanyName { get; set; }

        [MaxLength(40)]
        public string? SupplierPhone { get; set; }

        [Column(TypeName = "decimal(10,2)")]
        public decimal? RentalDurationValue { get; set; }

        [MaxLength(20)]
        public string? RentalDurationUnit { get; set; }

        [Column(TypeName = "decimal(18,2)")]
        public decimal? RentalUnitRate { get; set; }

        public int? LinkedExpenseId { get; set; }

        public int? LinkedTimesheetId { get; set; }

        // Taşeron Kişi Sayısı, Acil Alım / Fiş, Mal Kabul İrsaliye & Hurda Geliri
        public int? WorkerCount { get; set; }

        [MaxLength(60)]
        public string? PurchaseCategory { get; set; }

        [MaxLength(60)]
        public string? DocumentNumber { get; set; }

        public int? LinkedReceiptId { get; set; }

        [Column(TypeName = "decimal(18,2)")]
        public decimal? IncomeAmount { get; set; }
    }

    /// <summary>
    /// Prosedürlerdeki Makam / Pozisyonu (ör. "İSG Uzmanı", "Kalıpçıbaşı") belirli bir şantiyede
    /// mevcut Firma Personeli, Saha İşçisi veya Rehberdeki Taşeron ile eşleştirir.
    /// </summary>
    public class ProgramAgendaRoleAssignment : BaseEntity
    {
        public int AgencyId { get; set; }

        public int? ReferenceId { get; set; }

        [Required]
        [MaxLength(100)]
        public string RoleName { get; set; } = "";

        [Required]
        [MaxLength(30)]
        public string AssigneeType { get; set; } = "Personel"; // "Personel", "Isci", "Taseron"

        public int? AssigneeId { get; set; }

        [Required]
        [MaxLength(160)]
        public string AssigneeName { get; set; } = "";

        [MaxLength(128)]
        public string? AssigneeUserId { get; set; }
    }

    /// <summary>
    /// İSG Uzmanı, Yapı Denetim veya Saha Ustasının asıl deftere yazmadan sahada gezerken
    /// fotoğraflayıp Şefe / Patrona veya Karar Masasına gönderdiği tespit ve uygunsuzluk bildirimi.
    /// </summary>
    public class ProgramAgendaSiteObservation : BaseEntity
    {
        public int AgencyId { get; set; }

        public int? ReferenceId { get; set; }

        [Required]
        [MaxLength(120)]
        public string ReportedByName { get; set; } = "";

        [Required]
        [MaxLength(40)]
        public string ReporterRole { get; set; } = "ISG"; // "ISG", "YapiDenetim", "Usta", "EkipBasi"

        [Required]
        [MaxLength(40)]
        public string Category { get; set; } = "ISGRiski"; // "ISGRiski", "KaliteHata", "MalzemeEksik", "Oneri"

        [MaxLength(160)]
        public string? LocationNote { get; set; }

        [Required]
        [MaxLength(600)]
        public string Description { get; set; } = "";

        [MaxLength(400)]
        public string? PhotoPath { get; set; }

        [Required]
        [MaxLength(30)]
        public string Urgency { get; set; } = "Normal"; // "Normal", "Acil", "Durdurma"

        [Required]
        [MaxLength(30)]
        public string Status { get; set; } = "Bekliyor"; // "Bekliyor", "DeftereAlindi", "KararMasasinda", "Reddedildi"

        public int? ConvertedTaskId { get; set; }

        public int? LinkedMeetingRecordId { get; set; }
    }
}
