using System;
using System.Linq;
using System.Threading.Tasks;
using GMK360.Core.Entities.Identity;
using GMK360.Data.Contexts;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace GMK360.Web.Helpers
{
    /// <summary>
    /// Resolves role- and module-aware landing routes for Login and PWA start_url,
    /// and repairs stale InsaatFirmasi roles on non-construction Corporate accounts.
    /// </summary>
    public static class RoleLandingHelper
    {
        private static readonly string[] ConstructionModules = { "construction", "demolition", "excavation" };

        public static bool HasConstructionModule(string? activeModules)
        {
            if (string.IsNullOrWhiteSpace(activeModules)) return false;
            var tokens = ParseModules(activeModules);
            return tokens.Any(t => ConstructionModules.Contains(t));
        }

        public static string[] ParseModules(string? activeModules)
        {
            if (string.IsNullOrWhiteSpace(activeModules)) return Array.Empty<string>();
            return activeModules
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(m => m.ToLowerInvariant())
                .Distinct()
                .ToArray();
        }

        public static async Task NormalizeCorporateRolesAsync(UserManager<ApplicationUser> userManager, ApplicationUser user)
        {
            if (user.UserType != UserType.Corporate) return;

            if (!await userManager.IsInRoleAsync(user, "Corporate"))
            {
                await userManager.AddToRoleAsync(user, "Corporate");
            }

            // Daha once Login bug'i ile BinaYoneticisi/Tedarikci hesaplarina yanlis eklenmis InsaatFirmasi rolunu temizle
            if (!HasConstructionModule(user.ActiveModules)
                && !string.IsNullOrWhiteSpace(user.ActiveModules)
                && await userManager.IsInRoleAsync(user, "InsaatFirmasi")
                && !await userManager.IsInRoleAsync(user, "Admin")
                && !await userManager.IsInRoleAsync(user, "SuperAdmin"))
            {
                await userManager.RemoveFromRoleAsync(user, "InsaatFirmasi");
            }
        }

        public static async Task<string> ResolveLandingUrlAsync(
            UserManager<ApplicationUser> userManager,
            ApplicationDbContext context,
            ApplicationUser user)
        {
            if (await userManager.IsInRoleAsync(user, "SuperAdmin") || await userManager.IsInRoleAsync(user, "Admin"))
            {
                return "/Admin";
            }

            var modules = ParseModules(user.ActiveModules);
            bool hasConstruction = HasConstructionModule(user.ActiveModules);
            bool hasConstructionRole = hasConstruction || await userManager.IsInRoleAsync(user, "InsaatFirmasi");
            bool hasFacility = modules.Contains("facility") || await userManager.IsInRoleAsync(user, "BinaYoneticisi");
            bool hasSupplier = modules.Contains("supplier") || modules.Contains("b2b");
            bool hasService = modules.Contains("service") || modules.Contains("subcontractor") || await userManager.IsInRoleAsync(user, "Usta");
            bool hasRealEstate = modules.Contains("realestate") || await userManager.IsInRoleAsync(user, "Emlakci");
            bool hasStaff = await userManager.IsInRoleAsync(user, "Personel") || await context.BuildingStaffs.AnyAsync(s => s.UserId == user.Id && s.IsActive && !s.IsDeleted);
            bool hasResidentOrBoard = await userManager.IsInRoleAsync(user, "Sakin")
                || await context.BuildingManagers.AnyAsync(m => m.UserId == user.Id && m.IsActive && m.Role != GMK360.Core.Entities.BuildingManagerRole.HeadManager)
                || await context.BuildingUnits.AnyAsync(u => !(u.Category ?? "").StartsWith("OrtakAlan")
                    && (u.OwnerUserId == user.Id || u.TenantUserId == user.Id
                        || (!string.IsNullOrEmpty(user.Email) && (u.OwnerEmail == user.Email || u.TenantEmail == user.Email))));

            // Birden fazla is kolu / rolu olan her kullanici kendi ana sayfasina (Hub) dusup alanini secer
            int activeStreamCount = (hasConstructionRole ? 1 : 0)
                + (hasFacility ? 1 : 0)
                + (hasSupplier ? 1 : 0)
                + (hasService ? 1 : 0)
                + (hasRealEstate ? 1 : 0)
                + ((hasResidentOrBoard || hasStaff) ? 1 : 0);
            if (activeStreamCount > 1)
            {
                return "/Dashboard/Hub";
            }

            if (hasFacility)
            {
                return "/BuildingManager/Index";
            }

            if (hasConstructionRole)
            {
                return "/ConstructionProject";
            }

            if (hasSupplier)
            {
                return "/B2BPurchasing";
            }

            if (hasService)
            {
                return "/SubcontractorContract";
            }

            if (hasStaff || hasResidentOrBoard)
            {
                return "/FacilityPortal/Index";
            }

            if (await userManager.IsInRoleAsync(user, "Corporate"))
            {
                return "/Dashboard/Corporate";
            }

            if (user.UserType == UserType.Individual || user.UserType == UserType.PropertyOwner)
            {
                bool hasCompletedWizard = await context.Properties.AnyAsync(p => p.UserId == user.Id);
                if (!hasCompletedWizard)
                {
                    var latestGuestToken = await context.AgendaParticipants
                        .Where(ap => ap.UserId == user.Id && ap.AccessToken != null)
                        .OrderByDescending(ap => ap.Id)
                        .Select(ap => ap.AccessToken)
                        .FirstOrDefaultAsync();
                    if (!string.IsNullOrWhiteSpace(latestGuestToken))
                    {
                        return $"/Agenda/Guest?token={latestGuestToken}";
                    }
                }
                return hasCompletedWizard ? "/Dashboard/PropertyOwner" : "/DigitalHome/SetupWizard";
            }

            return "/Dashboard/PropertyOwner";
        }

        /// <summary>
        /// Kişisel daire/üyelik bağlantısı olmayan, tek bir operasyonel kurum modülüne bağlı hesapları tespit eder.
        /// Bu hesaplarda kişisel /Profile veya Hub yerine doğrudan kendi iş paneli açılır.
        /// </summary>
        public static async Task<(bool IsPureCorporate, string DirectPanelUrl)> IsPureCorporateOperatorAsync(
            UserManager<ApplicationUser> userManager,
            ApplicationDbContext context,
            ApplicationUser user)
        {
            if (await userManager.IsInRoleAsync(user, "SuperAdmin") || await userManager.IsInRoleAsync(user, "Admin"))
            {
                return (false, "/Admin");
            }

            bool hasPersonalLinks = await context.BuildingUnits.AnyAsync(u => !(u.Category ?? "").StartsWith("OrtakAlan")
                    && (u.OwnerUserId == user.Id || u.TenantUserId == user.Id
                        || (!string.IsNullOrEmpty(user.Email) && (u.OwnerEmail == user.Email || u.TenantEmail == user.Email))))
                || await context.BuildingManagers.AnyAsync(m => m.UserId == user.Id && m.IsActive && m.Role != GMK360.Core.Entities.BuildingManagerRole.HeadManager)
                || await context.Properties.AnyAsync(p => !p.IsDeleted && (p.UserId == user.Id || p.OwnerUserId == user.Id));

            if (hasPersonalLinks)
            {
                return (false, "/Dashboard/Hub");
            }

            var modules = ParseModules(user.ActiveModules);
            bool hasConstruction = HasConstructionModule(user.ActiveModules) || await userManager.IsInRoleAsync(user, "InsaatFirmasi");
            bool hasFacility = modules.Contains("facility") || await userManager.IsInRoleAsync(user, "BinaYoneticisi")
                || await context.BuildingManagers.AnyAsync(m => m.UserId == user.Id && m.IsActive && m.Role == GMK360.Core.Entities.BuildingManagerRole.HeadManager);
            bool hasSupplier = modules.Contains("supplier") || modules.Contains("b2b");
            bool hasService = modules.Contains("service") || modules.Contains("subcontractor");
            bool hasRealEstate = modules.Contains("realestate") || await userManager.IsInRoleAsync(user, "Emlakci");

            int streamCount = (hasConstruction ? 1 : 0)
                + (hasFacility ? 1 : 0)
                + (hasSupplier ? 1 : 0)
                + (hasService ? 1 : 0)
                + (hasRealEstate ? 1 : 0);

            if (user.UserType != UserType.Corporate && streamCount == 0)
            {
                return (false, "/Dashboard/Hub");
            }

            if (streamCount == 1)
            {
                if (hasFacility) return (true, "/BuildingManager/Index");
                if (hasConstruction) return (true, "/ConstructionProject");
                if (hasRealEstate) return (true, "/Dashboard/Corporate");
                if (hasSupplier) return (true, "/B2BPurchasing");
                if (hasService) return (true, "/SubcontractorContract");
            }

            return (false, "/Dashboard/Hub");
        }

        private static readonly HashSet<string> CorporateModules = new(StringComparer.OrdinalIgnoreCase)
        {
            "construction", "demolition", "excavation", "facility", "realestate", "supplier", "b2b"
        };

        public static async Task SyncCorporateModulesAndRolesAsync(
            UserManager<ApplicationUser> userManager,
            RoleManager<ApplicationRole>? roleManager,
            SignInManager<ApplicationUser>? signInManager,
            ApplicationUser user,
            IEnumerable<string>? modulesToApply,
            bool mergeExisting,
            bool forceCorporateType = false)
        {
            var merged = mergeExisting
                ? ParseModules(user.ActiveModules).ToList()
                : new List<string>();

            if (modulesToApply != null)
            {
                foreach (var mod in modulesToApply)
                {
                    var clean = (mod ?? string.Empty).Trim().ToLowerInvariant();
                    if (!string.IsNullOrEmpty(clean) && !merged.Contains(clean))
                    {
                        merged.Add(clean);
                    }
                }
            }

            user.ActiveModules = string.Join(",", merged.Distinct());
            bool hasCorpModule = merged.Any(m => CorporateModules.Contains(m));
            if ((forceCorporateType || hasCorpModule) && user.UserType != UserType.Corporate)
            {
                user.UserType = UserType.Corporate;
            }

            await userManager.UpdateAsync(user);

            async Task EnsureRoleAsync(string roleName)
            {
                if (roleManager != null && !await roleManager.RoleExistsAsync(roleName))
                {
                    await roleManager.CreateAsync(new ApplicationRole { Name = roleName });
                }
                if (!await userManager.IsInRoleAsync(user, roleName))
                {
                    await userManager.AddToRoleAsync(user, roleName);
                }
            }

            if (forceCorporateType || hasCorpModule)
            {
                await EnsureRoleAsync("Corporate");
            }
            if (HasConstructionModule(user.ActiveModules))
            {
                await EnsureRoleAsync("InsaatFirmasi");
            }
            if (merged.Contains("facility"))
            {
                await EnsureRoleAsync("BinaYoneticisi");
            }
            if (merged.Contains("realestate"))
            {
                await EnsureRoleAsync("Emlakci");
            }

            if (signInManager != null)
            {
                await signInManager.RefreshSignInAsync(user);
            }
        }
    }
}
