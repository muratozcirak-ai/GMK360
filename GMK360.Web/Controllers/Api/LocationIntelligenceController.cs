using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using GMK360.Core.Entities;
using GMK360.Core.Enums;
using GMK360.Data.Contexts;

namespace GMK360.Web.Controllers.Api
{
    [Route("api/[controller]")]
    [ApiController]
    public class LocationIntelligenceController : ControllerBase
    {
        private readonly ApplicationDbContext _context;
        private readonly IHttpClientFactory _httpClientFactory;

        public LocationIntelligenceController(ApplicationDbContext context, IHttpClientFactory httpClientFactory)
        {
            _context = context;
            _httpClientFactory = httpClientFactory;
        }

        [HttpGet("GetNearbyPlaces")]
        public async Task<IActionResult> GetNearbyPlaces(int neighborhoodId, string? lat = null, string? lng = null, bool refresh = false)
        {
            var existing = await _context.NeighborhoodPOIs
                .Where(p => p.NeighborhoodId == neighborhoodId && !p.IsDeleted)
                .OrderBy(p => p.DistanceInMeters)
                .ToListAsync();

            if (!refresh && existing.Count > 0)
            {
                return Ok(MapPoiDto(existing));
            }

            var scanned = await TryScanAndSavePoisAsync(neighborhoodId, lat, lng, replaceExisting: refresh && existing.Count > 0, existing);
            var finalRows = scanned.Count > 0 ? scanned : existing;
            return Ok(MapPoiDto(finalRows));
        }

        private static IEnumerable<object> MapPoiDto(IEnumerable<NeighborhoodPOI> rows)
        {
            return rows
                .OrderBy(p => p.DistanceInMeters)
                .Select(p => new
                {
                    p.Id,
                    p.PoiName,
                    Category = p.PoiCategory.ToString(),
                    p.SubCategory,
                    p.DistanceInMeters
                });
        }

        private async Task<List<NeighborhoodPOI>> TryScanAndSavePoisAsync(
            int neighborhoodId,
            string? rawLat,
            string? rawLng,
            bool replaceExisting,
            List<NeighborhoodPOI> existingRows)
        {
            var result = new List<NeighborhoodPOI>();
            if (neighborhoodId <= 0) return result;

            try
            {
                double? targetLat = ParseCoord(rawLat, 90);
                double? targetLng = ParseCoord(rawLng, 180);

                var neighborhood = await _context.Neighborhoods
                    .Include(n => n.District).ThenInclude(d => d.City)
                    .FirstOrDefaultAsync(n => n.Id == neighborhoodId);

                if (neighborhood == null) return result;

                if (!targetLat.HasValue || !targetLng.HasValue)
                {
                    targetLat = ParseCoord(neighborhood.Latitude, 90);
                    targetLng = ParseCoord(neighborhood.Longitude, 180);
                }

                var client = _httpClientFactory.CreateClient();
                client.Timeout = TimeSpan.FromSeconds(15);
                client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "GMK360-LocationIntelligence/1.0");

                if ((!targetLat.HasValue || !targetLng.HasValue) && neighborhood.District != null)
                {
                    var q = $"{neighborhood.Name}, {neighborhood.District.Name}, {neighborhood.District.City?.Name ?? "Türkiye"}";
                    var nomUrl = $"https://nominatim.openstreetmap.org/search?q={Uri.EscapeDataString(q)}&format=json&limit=1";
                    var nomJson = await client.GetStringAsync(nomUrl);
                    using var nomDoc = JsonDocument.Parse(nomJson);
                    if (nomDoc.RootElement.ValueKind == JsonValueKind.Array && nomDoc.RootElement.GetArrayLength() > 0)
                    {
                        var first = nomDoc.RootElement[0];
                        targetLat = ParseCoord(first.GetProperty("lat").GetString(), 90);
                        targetLng = ParseCoord(first.GetProperty("lon").GetString(), 180);
                        if (targetLat.HasValue && targetLng.HasValue)
                        {
                            neighborhood.Latitude = targetLat.Value.ToString("F6", CultureInfo.InvariantCulture);
                            neighborhood.Longitude = targetLng.Value.ToString("F6", CultureInfo.InvariantCulture);
                        }
                    }
                }

                if (!targetLat.HasValue || !targetLng.HasValue) return result;

                string latStr = targetLat.Value.ToString("F6", CultureInfo.InvariantCulture);
                string lngStr = targetLng.Value.ToString("F6", CultureInfo.InvariantCulture);

                string overpassQuery = $@"[out:json][timeout:14];
(
  nwr[""amenity""~""^(school|kindergarten|university|hospital|clinic|pharmacy|police|bus_station)$""](around:1500,{latStr},{lngStr});
  nwr[""railway""~""^(station|subway_entrance|tram_stop)$""](around:1500,{latStr},{lngStr});
  nwr[""leisure""~""^(park|playground)$""](around:1500,{latStr},{lngStr});
  nwr[""shop""~""^(mall|supermarket)$""](around:1500,{latStr},{lngStr});
);
out center tags;";

                using var resp = await client.PostAsync("https://overpass-api.de/api/interpreter", new StringContent(overpassQuery));
                if (!resp.IsSuccessStatusCode) return result;

                var body = await resp.Content.ReadAsStringAsync();
                using var doc = JsonDocument.Parse(body);
                if (!doc.RootElement.TryGetProperty("elements", out var elements) || elements.ValueKind != JsonValueKind.Array)
                    return result;

                var deduped = new Dictionary<string, NeighborhoodPOI>(StringComparer.OrdinalIgnoreCase);
                foreach (var el in elements.EnumerateArray())
                {
                    if (!el.TryGetProperty("tags", out var tags)) continue;
                    string? name = TryTag(tags, "name") ?? TryTag(tags, "name:tr");
                    if (string.IsNullOrWhiteSpace(name)) continue;

                    double? pLat = null, pLng = null;
                    if (el.TryGetProperty("lat", out var latProp) && el.TryGetProperty("lon", out var lonProp))
                    {
                        pLat = latProp.GetDouble();
                        pLng = lonProp.GetDouble();
                    }
                    else if (el.TryGetProperty("center", out var centerProp) &&
                             centerProp.TryGetProperty("lat", out var cLat) &&
                             centerProp.TryGetProperty("lon", out var cLon))
                    {
                        pLat = cLat.GetDouble();
                        pLng = cLon.GetDouble();
                    }
                    if (!pLat.HasValue || !pLng.HasValue) continue;

                    var (category, subCategory) = ClassifyOsmTags(tags);
                    if (!category.HasValue) continue;

                    double dist = HaversineMeters(targetLat.Value, targetLng.Value, pLat.Value, pLng.Value);
                    string key = $"{(int)category.Value}:{name.Trim()}";
                    if (deduped.TryGetValue(key, out var existingItem) && existingItem.DistanceInMeters <= dist)
                        continue;

                    deduped[key] = new NeighborhoodPOI
                    {
                        NeighborhoodId = neighborhoodId,
                        PoiName = name.Trim(),
                        PoiCategory = category.Value,
                        SubCategory = subCategory,
                        DistanceInMeters = dist,
                        DurationInMinutes = Math.Max(1, (int)Math.Round(dist / 80.0)),
                        Latitude = pLat.Value.ToString("F6", CultureInfo.InvariantCulture),
                        Longitude = pLng.Value.ToString("F6", CultureInfo.InvariantCulture)
                    };
                }

                // Keep up to 8 nearest per category so the UI stays crisp and relevant
                result = deduped.Values
                    .GroupBy(x => x.PoiCategory)
                    .SelectMany(g => g.OrderBy(x => x.DistanceInMeters).Take(8))
                    .OrderBy(x => x.DistanceInMeters)
                    .ToList();

                if (result.Count > 0)
                {
                    if (replaceExisting && existingRows.Count > 0)
                    {
                        _context.NeighborhoodPOIs.RemoveRange(existingRows);
                    }
                    _context.NeighborhoodPOIs.AddRange(result);
                    await _context.SaveChangesAsync();
                }
            }
            catch
            {
                // Graceful fallback if Overpass or Nominatim times out
            }

            return result;
        }

        private static string? TryTag(JsonElement tags, string key)
        {
            return tags.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        }

        private static (POICategory? Category, string SubCategory) ClassifyOsmTags(JsonElement tags)
        {
            var amenity = TryTag(tags, "amenity");
            if (!string.IsNullOrEmpty(amenity))
            {
                return amenity switch
                {
                    "school" => (POICategory.Education, "Okul"),
                    "kindergarten" => (POICategory.Education, "Anaokulu"),
                    "university" => (POICategory.Education, "Üniversite"),
                    "hospital" => (POICategory.Health, "Hastane"),
                    "clinic" => (POICategory.Health, "Poliklinik / Sağlık Merkezi"),
                    "pharmacy" => (POICategory.Health, "Eczane"),
                    "police" => (POICategory.Security, "Polis Merkezi"),
                    "bus_station" => (POICategory.Transport, "Otobüs Durağı / Terminali"),
                    _ => (null, string.Empty)
                };
            }

            var railway = TryTag(tags, "railway");
            if (!string.IsNullOrEmpty(railway))
            {
                return railway switch
                {
                    "subway_entrance" => (POICategory.Transport, "Metro Girişi"),
                    "station" => (POICategory.Transport, "Metro / Tren İstasyonu"),
                    "tram_stop" => (POICategory.Transport, "Tramvay Durağı"),
                    _ => (null, string.Empty)
                };
            }

            var leisure = TryTag(tags, "leisure");
            if (!string.IsNullOrEmpty(leisure))
            {
                return leisure switch
                {
                    "park" => (POICategory.SocialAndPark, "Park & Yeşil Alan"),
                    "playground" => (POICategory.SocialAndPark, "Çocuk Parkı"),
                    _ => (null, string.Empty)
                };
            }

            var shop = TryTag(tags, "shop");
            if (!string.IsNullOrEmpty(shop))
            {
                return shop switch
                {
                    "mall" => (POICategory.Shopping, "Alışveriş Merkezi (AVM)"),
                    "supermarket" => (POICategory.Shopping, "Süpermarket"),
                    _ => (null, string.Empty)
                };
            }

            return (null, string.Empty);
        }

        private static double? ParseCoord(string? raw, double maxDeg)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            var s = raw.Trim().Replace(',', '.');
            if (double.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var val) &&
                !double.IsNaN(val) && !double.IsInfinity(val) && Math.Abs(val) <= maxDeg)
            {
                return val;
            }
            return null;
        }

        private static double HaversineMeters(double lat1, double lon1, double lat2, double lon2)
        {
            const double R = 6371e3;
            double phi1 = lat1 * Math.PI / 180.0;
            double phi2 = lat2 * Math.PI / 180.0;
            double dPhi = (lat2 - lat1) * Math.PI / 180.0;
            double dLambda = (lon2 - lon1) * Math.PI / 180.0;
            double a = Math.Sin(dPhi / 2.0) * Math.Sin(dPhi / 2.0) +
                       Math.Cos(phi1) * Math.Cos(phi2) *
                       Math.Sin(dLambda / 2.0) * Math.Sin(dLambda / 2.0);
            double c = 2.0 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1.0 - a));
            return Math.Round(R * c);
        }

        [HttpGet("GetLocalProfessionals")]
        public async Task<IActionResult> GetLocalProfessionals(int neighborhoodId)
        {
            var professionals = await _context.LocalProfessionals
                .Where(p => p.NeighborhoodId == neighborhoodId)
                .OrderByDescending(p => p.IsPremium) // Premium ustalar en üstte çıkar
                .ThenBy(p => p.ProfessionType)
                .Select(p => new
                {
                    p.Id,
                    p.Name,
                    p.ProfessionType,
                    p.PhoneNumber,
                    p.IsPremium
                })
                .ToListAsync();

            return Ok(professionals);
        }

        [HttpGet("GetNeighboringNeighborhoods")]
        public async Task<IActionResult> GetNeighboringNeighborhoods(int neighborhoodId)
        {
            var neighbors = await _context.NeighboringAreas
                .Include(na => na.NeighborNeighborhood)
                .Where(na => na.BaseNeighborhoodId == neighborhoodId)
                .Select(na => new
                {
                    NeighborId = na.NeighborNeighborhoodId,
                    NeighborName = na.NeighborNeighborhood.Name,
                    DistanceInKm = na.DistanceInKilometers
                })
                .ToListAsync();

            return Ok(neighbors);
        }
    }
}
