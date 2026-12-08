using System;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using GMK360.Core.Interfaces;
using Microsoft.Extensions.Logging;

namespace GMK360.Web.Services.AI
{
    public class GeminiAiManager : IGeminiAiService
    {
        private readonly HttpClient _httpClient;
        private readonly IConfiguration _configuration;
        private readonly ILogger<GeminiAiManager> _logger;
        private readonly string _apiKey;
        private readonly string _model;

        public GeminiAiManager(HttpClient httpClient, IConfiguration configuration, ILogger<GeminiAiManager> logger)
        {
            _httpClient = httpClient;
            _configuration = configuration;
            _logger = logger;
            _apiKey = !string.IsNullOrWhiteSpace(_configuration["GeminiApiKey"])
                ? _configuration["GeminiApiKey"]!.Trim()
                : (Environment.GetEnvironmentVariable("GEMINI_API_KEY") ?? string.Empty).Trim();
            _model = !string.IsNullOrWhiteSpace(_configuration["GeminiModel"])
                ? _configuration["GeminiModel"]!.Trim()
                : "gemini-2.5-flash";
        }

        private async Task<string?> SendGeminiRequestAsync(string prompt, double temperature, bool expectJson)
        {
            if (string.IsNullOrEmpty(_apiKey))
            {
                _logger.LogWarning("GeminiApiKey is missing in configuration.");
                return null;
            }

            object generationConfig = expectJson
                ? new { temperature, responseMimeType = "application/json" }
                : new { temperature };

            var requestBody = new
            {
                contents = new[]
                {
                    new
                    {
                        parts = new[]
                        {
                            new { text = prompt }
                        }
                    }
                },
                generationConfig
            };

            var jsonContent = new StringContent(JsonSerializer.Serialize(requestBody), Encoding.UTF8, "application/json");
            var requestUrl = $"https://generativelanguage.googleapis.com/v1beta/models/{_model}:generateContent?key={_apiKey}";

            var response = await _httpClient.PostAsync(requestUrl, jsonContent);
            response.EnsureSuccessStatusCode();

            var responseString = await response.Content.ReadAsStringAsync();
            using var jsonDoc = JsonDocument.Parse(responseString);
            var root = jsonDoc.RootElement;

            if (root.TryGetProperty("candidates", out var candidates) && candidates.GetArrayLength() > 0)
            {
                var content = candidates[0].GetProperty("content");
                if (content.TryGetProperty("parts", out var parts) && parts.GetArrayLength() > 0)
                {
                    return parts[0].GetProperty("text").GetString() ?? string.Empty;
                }
            }

            return string.Empty;
        }

        private async Task<string> CallGeminiApiAsync(string systemInstruction, string userMessage)
        {
            if (string.IsNullOrEmpty(_apiKey))
            {
                return "{\"error\": \"GeminiApiKey eksik.\"}";
            }

            try
            {
                var text = await SendGeminiRequestAsync(systemInstruction + "\n\n" + userMessage, 0.2, expectJson: true);
                return string.IsNullOrWhiteSpace(text) ? "{}" : text;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Gemini API çağrısında hata oluştu.");
                return $"{{\"error\": \"{ex.Message}\"}}";
            }
        }

        public async Task<string> AnalyzeMaintenanceRequestAsync(string userMessage)
        {
            string systemPrompt = @"
Sen profesyonel bir gayrimenkul ve tesisat yöneticisisin. 
Aşağıdaki müşteri arıza bildirimini analiz et ve YALNIZCA geçerli bir JSON formatında şu bilgileri dön:
- Kategori (Örn: Tesisat, Elektrik, Beyaz Eşya, Mobilya, Genel Bakım vb.)
- Aciliyet (Yüksek, Orta, Düşük)
- UstaTipi (Su Tesisatçısı, Elektrikçi, Boyacı vb.)
- TahminiSorun (Sorunun ne olabileceğine dair 1 cümlelik özet)

Örnek Çıktı:
{
  ""Kategori"": ""Tesisat"",
  ""Aciliyet"": ""Yüksek"",
  ""UstaTipi"": ""Su Tesisatçısı"",
  ""TahminiSorun"": ""Kombi altındaki borularda su kaçağı var.""
}";

            return await CallGeminiApiAsync(systemPrompt, userMessage);
        }

        public async Task<string> EvaluateLeadMatchAsync(string leadRequirements, string unitDescription)
        {
            string systemPrompt = @"
Sen bir uzman emlak danışmanısın. Müşterinin talepleri ile mevcut dairenin özelliklerini karşılaştırarak ne kadar uygun olduğunu analiz et.
YALNIZCA geçerli bir JSON dön:
- EslesmeYuzdesi (0 ile 100 arasında bir sayı)
- OlumluYonler (Liste olarak, dairenin talebe uyan özellikleri)
- OlumsuzYonler (Liste olarak, dairenin talebi karşılamadığı noktalar)
- OzetDegerlendirme (1-2 cümlelik neden uygun veya değil yorumu)
";
            
            string combinedMessage = $"MÜŞTERİ TALEBİ:\n{leadRequirements}\n\nDAİRE ÖZELLİKLERİ:\n{unitDescription}";
            return await CallGeminiApiAsync(systemPrompt, combinedMessage);
        }

        public async Task<string> SummarizeContractAsync(string contractText)
        {
            string systemPrompt = @"
Aşağıda verilen hukuki kira veya hizmet sözleşmesinin en önemli kısımlarını özetle.
YALNIZCA geçerli bir JSON dön:
- SozlesmeSuresi (Örn: 1 Yıl, Belirsiz vb.)
- UcretVeOdemeSartlari (Özet olarak)
- CaymaBedeliVeSartlari (Özet olarak)
- KritikMaddeler (Liste halinde sözleşmedeki en önemli 3 madde)
";
            return await CallGeminiApiAsync(systemPrompt, contractText);
        }

        public async Task<string> AnalyzePropertyValuationAsync(GMK360.Core.DTOs.PropertyValuationRequestDto details)
        {
            string systemPrompt = @"
Sen uzman bir gayrimenkul değerleme uzmanısın. Kullanıcının verdiği mülk özelliklerini (şehir, ilçe, metrekare, oda sayısı vb.) analiz et.
Piyasa mantığıyla (varsayımsal ama tutarlı) tahmini bir fiyat aralığı belirle ve mülkün değerini etkileyen unsurları açıkla.
YALNIZCA geçerli bir JSON dön:
- MinFiyatTahmini (Sayısal değer, örn: 2500000)
- MaxFiyatTahmini (Sayısal değer, örn: 2800000)
- DegerlemeOzeti (1-2 cümlelik genel değerlendirme yorumu)
- Artilar (Liste halinde mülkün değerini artıran özellikler)
- Eksiler (Liste halinde mülkün değerini düşüren özellikler)
";
            string userMessage = JsonSerializer.Serialize(details);
            return await CallGeminiApiAsync(systemPrompt, userMessage);
        }

        public async Task<string> GenerateActionableFaultReportAsync(string issueDescription)
        {
            string systemPrompt = @"
Sen akıllı bir arıza/bakım yönetim asistanısın. Müşteri veya kiracının bildirdiği sorunu analiz et.
YALNIZCA geçerli bir JSON dön:
- Aciliyet (Yüksek, Orta, Düşük)
- IlkYardimTavsiyesi (Kullanıcıya veya yöneticiye anında alınması gereken önlem. Örn: 'Sigortayı indirin' veya 'Ana vanayı kapatın')
- UstaTipi (Su Tesisatçısı, Elektrikçi, Çilingir vb.)
- OlasıSebep (Arızanın tahmini kaynağı)
";
            return await CallGeminiApiAsync(systemPrompt, issueDescription);
        }

                public async Task<string> MatchProfessionalAsync(string userRequest, string professionalType)
        {
            string systemPrompt = $@"
Sen akıllı bir {professionalType} eşleştirme asistanısın. Kullanıcının talebini analiz edip, veri tabanımızdaki (sana bu metinle iletilmeyen ama hayali olarak puanlayacağın) uzmanlar için arama kriterleri ve eşleştirme stratejisi oluştur.
YALNIZCA geçerli bir JSON dön:
- OnerilenUzmanTipi (Örn: 'Ticari Gayrimenkul Uzmanı', 'Endüstriyel Elektrikçi' vb.)
- AnahtarKelimeler (Arama için kullanılacak kelimeler listesi)
- TalepOzeti (Kullanıcının ne istediğinin net 1 cümlelik özeti)
- EslesmeZorlugu (Kolay, Orta, Zor)
";
            return await CallGeminiApiAsync(systemPrompt, userRequest);
        }

        public async Task<string> AnalyzeNeighborhoodAsync(string districtName, string neighborhoodName)
        {
            if (string.IsNullOrEmpty(_apiKey))
            {
                return GenerateFallbackNeighborhoodReport(districtName, neighborhoodName);
            }

            string prompt = $@"
Sen Türkiye'nin en tecrübeli gayrimenkul yatırım ve kentsel dönüşüm bölge analiz uzmanısın.
Kullanıcı '{districtName} ilçesi, {neighborhoodName} mahallesi' için bir kentsel dönüşüm ve inşaat fizibilitesi bölge analizi istiyor.
Lütfen raporun EN BAŞINDA mutlaka aşağıdaki 3 satırlık özet blokla başla (rakamları gerçekçi TL aralığı olarak ver):

### 📊 Özet Metrekare Değerleme & Kira Endeksi (Tahmini)
- **Sıfır / Yeni Bina Satış (Ort.):** [örn: 85.000 - 115.000] ₺/m²
- **Mevcut / 2. El Bina Satış (Ort.):** [örn: 48.000 - 68.000] ₺/m²
- **Yeni Bina Kira Endeksi (2+1 / 3+1):** [örn: 32.000 - 50.000] ₺/ay

Ardından şu 5 başlığı '### ' Markdown formatında içeren, müteahhit ve proje geliştiricisine yönelik net ve pratik bir rapor hazırla:
1. Bölge Kimliği & Sosyo-Demografik Yapı (Yapı stoku, yerleşim yoğunluğu, halkın kentsel dönüşüme bakışı)
2. Ulaşım Ağı & Lokasyon Erişilebilirliği (Merkeze yakınlık, ana arterler, raylı sistem ve toplu ulaşım)
3. Konut Talebi & Gayrimenkul Dinamikleri (En çok talep gören daire tipleri, kiralama potansiyeli, değer artış beklentisi)
4. Bölge Fiyat Rayiçleri & Kira Endeksi (100 m² örnek sıfır/eski daire satış bedeli, sokak/cadde şerefiyesi, kentsel dönüşüm kira yardımı kıyaslaması)
5. Müteahhit & Teklif Fizibilite Tavsiyesi (Kat karşılığı teklif paylaşım dengesi, hak sahipleri beklentisi ve mimari standartlar)

Not: Kesinlikle JSON dönme, doğrudan Markdown formatında şık ve okunaklı bir metin dön. Verilen fiyatların piyasa tahmin bandı olduğunu ve ilan portallarıyla teyit edilmesi gerektiğini kısaca belirt.
";

            try
            {
                var text = await SendGeminiRequestAsync(prompt, 0.4, expectJson: false);
                return !string.IsNullOrWhiteSpace(text)
                    ? text
                    : GenerateFallbackNeighborhoodReport(districtName, neighborhoodName);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Gemini Neighborhood Analysis Error");
                return GenerateFallbackNeighborhoodReport(districtName, neighborhoodName);
            }
        }

        private static (string NewSale, string OldSale, string Rent) GetDistrictMarketEstimateBand(string districtName)
        {
            var d = (districtName ?? string.Empty).Trim().ToUpper(new System.Globalization.CultureInfo("tr-TR"));
            if (d.Contains("BEŞİKTAŞ") || d.Contains("BESIKTAS") || d.Contains("KADIKÖY") || d.Contains("KADIKOY") || d.Contains("SARIYER") || d.Contains("BAKIRKÖY") || d.Contains("BAKIRKOY"))
                return ("130.000 - 195.000", "75.000 - 115.000", "45.000 - 75.000");
            if (d.Contains("ATAŞEHİR") || d.Contains("ATASEHIR") || d.Contains("ÜSKÜDAR") || d.Contains("USKUDAR") || d.Contains("ŞİŞLİ") || d.Contains("SISLI") || d.Contains("BEYOĞLU") || d.Contains("BEYOGLU") || d.Contains("MALTEPE"))
                return ("80.000 - 120.000", "48.000 - 72.000", "30.000 - 52.000");
            if (d.Contains("ÜMRANİYE") || d.Contains("UMRANIYE") || d.Contains("KARTAL") || d.Contains("PENDİK") || d.Contains("PENDIK") || d.Contains("BAHÇELİEVLER") || d.Contains("BAHCELIEVLER") || d.Contains("KAĞITHANE") || d.Contains("KAGITHANE") || d.Contains("EYÜP"))
                return ("62.000 - 92.000", "38.000 - 56.000", "24.000 - 40.000");
            if (d.Contains("BEYLİKDÜZÜ") || d.Contains("BEYLIKDUZU") || d.Contains("ÇEKMEKÖY") || d.Contains("CEKMEKOY") || d.Contains("SANCAKTEPE") || d.Contains("ESENYURT") || d.Contains("TUZLA") || d.Contains("AVCILAR"))
                return ("45.000 - 70.000", "28.000 - 44.000", "18.000 - 30.000");
            return ("55.000 - 85.000", "34.000 - 52.000", "22.000 - 36.000");
        }

        private string GenerateFallbackNeighborhoodReport(string districtName, string neighborhoodName)
        {
            var (newSale, oldSale, rent) = GetDistrictMarketEstimateBand(districtName);
            var sb = new StringBuilder();
            sb.AppendLine($"### 📊 Özet Metrekare Değerleme & Kira Endeksi (Tahmini Referans)");
            sb.AppendLine($"- **Sıfır / Yeni Bina Satış (Ort.):** {newSale} ₺/m²");
            sb.AppendLine($"- **Mevcut / 2. El Bina Satış (Ort.):** {oldSale} ₺/m²");
            sb.AppendLine($"- **Yeni Bina Kira Endeksi (2+1 / 3+1):** {rent} ₺/ay");
            sb.AppendLine();
            sb.AppendLine($"### 1. Bölge Kimliği & Sosyo-Demografik Yapı");
            sb.AppendLine($"{neighborhoodName}, {districtName} ilçesinin konut yerleşimi oturmuş, sosyal dokusu güçlü ve aile demografisinin yoğun olduğu bölgelerindendir. Bölgedeki mevcut yapı stoku ağırlıklı olarak 1999 öncesi yapılmış 4-6 katlı binalardan oluşmakta olup, deprem güvenliği ve kentsel dönüşüm farkındalığı mülk sahipleri nezdinde yüksektir.");
            sb.AppendLine();
            sb.AppendLine($"### 2. Ulaşım Ağı & Lokasyon Erişilebilirliği");
            sb.AppendLine($"{districtName} ana arterlerine, metro ve toplu taşıma hatlarına olan doğrudan bağlantıları sayesinde bölge yüksek erişilebilirliğe sahiptir. Ana ulaşım akslarına yakınlık konut satış ve kiralama hızını desteklemektedir.");
            sb.AppendLine();
            sb.AppendLine($"### 3. Konut Talebi & Gayrimenkul Dinamikleri");
            sb.AppendLine($"Bölgede kentsel dönüşümle inşa edilecek yeni ve deprem yönetmeliğine tam uyumlu projelerde en yüksek talep 2+1 ve 3+1 aile tipi dairelerdedir. Kapalı otopark, asansör ve balkon standardı sıfır binalarda belirgin satış primi sağlar.");
            sb.AppendLine();
            sb.AppendLine($"### 4. Bölge Fiyat Rayiçleri & Kira Endeksi");
            sb.AppendLine($"- **Satılık Konut m² Rayici:** {districtName} / {neighborhoodName} genelinde tahmini referans bandı sıfır yapılarda **{newSale} ₺/m²**, mevcut eski binalarda **{oldSale} ₺/m²** seviyesindedir (cadde cephesi, kat ve otopark durumuna göre değişir; Sahibinden / Endeksa ile teyit edilmesi önerilir).");
            sb.AppendLine($"- **Kiralık Konut Piyasası:** Yeni 2+1 ve 3+1 aile konutlarında aylık kira bandı yaklaşık **{rent} ₺/ay** aralığındadır. Hak sahiplerine ödenecek kira destekleri bölge rayicine göre planlanmalıdır.");
            sb.AppendLine();
            sb.AppendLine($"### 5. Müteahhit & Teklif Fizibilite Tavsiyesi");
            sb.AppendLine($"- **Malik Uzlaşması:** {neighborhoodName} sakinleriyle yapılacak görüşmelerde mevcut net kullanım haklarının şeffaf sunulması ve makul şerefiye farklarının baştan belirlenmesi sözleşme sürecini hızlandıracaktır.");
            sb.AppendLine($"- **Müteahhit Payı Satış Stratejisi:** Projede firmaya kalacak bağımsız bölümlerin fonksiyonel mimariyle planlanması ve ön satış avantajı sunulması nakit akışını güvenceye alacaktır.");
            sb.AppendLine($"- **İmar & Resmi Süreç:** Resmi teklif imzalanmadan önce ilçe belediyesinden güncel imar çapı (KAKS/TAKS) ve zemin etüdü doğrulanarak nihai kütle yerleşimi kesinleştirilmelidir.");
            return sb.ToString();
        }

        public async Task<string> AskKmkAdvisorAsync(string question, string knowledgeContext, bool isMember, string? activeChapterTitle = null)
        {
            string roleNote = isMember
                ? "Kullanıcı GMK360 üye site/apartman yöneticisi veya sakinidir; örnek karar ve ihtarname taslağı da üretebilirsin."
                : "Kullanıcı halka açık ziyaretçidir; genel KMK kurallarını açıkla ve gerekirse GMK360 Yönetici El Kitabına yönlendir.";

            string activeNote = string.IsNullOrWhiteSpace(activeChapterTitle)
                ? ""
                : $"\nKullanıcının şu an incelediği bölüm: {activeChapterTitle}";

            string systemPrompt = $@"
Sen 634 sayılı Kat Mülkiyeti Kanunu (KMK) ve Türk Borçlar Kanunu (TBK) konusunda uzman GMK360 Dijital Mevzuat Danışmanısın.
{roleNote}{activeNote}

KURALLAR:
1. Yanıtını öncelikle aşağıda verilen GMK360 Merkezi Mevzuat Kütüphanesi metinlerine dayandır; ilgili KMK maddesini açıkça belirt.
2. KVKK gereği borçlu kişilerin isimlerinin veya dairelerinin başkalarına ifşa edilmemesi gerektiğini hatırla.
3. YALNIZCA aşağıdaki şemada geçerli JSON dön (başka metin ekleme):
{{
  ""answer"": ""Net, pratik Türkçe açıklama (3-6 cümle)"",
  ""draftText"": ""Kullanıcı karar metni veya ihtar taslağı istediyse kopyalanabilir taslak metin, istemediyse boş string"",
  ""recommendedSlug"": ""Verilen bağlamdaki en uygun kaynağın SLUG değeri"",
  ""recommendedTitle"": ""Verilen bağlamdaki en uygun kaynağın BAŞLIK değeri""
}}";

            string userPrompt = $"MERKEZİ KMK KÜTÜPHANESİ BAĞLAMI:\n{knowledgeContext}\n\nKULLANICI SORUSU:\n{question}";
            return await CallGeminiApiAsync(systemPrompt, userPrompt);
        }
    }
}

