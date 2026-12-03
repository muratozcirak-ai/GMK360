using System;
using System.Linq;
using System.Threading.Tasks;
using GMK360.Data.Contexts;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace GMK360.Web.Middleware
{
    public class SubdomainRoutingMiddleware(RequestDelegate next)
    {
        private static readonly string[] IgnoredHosts =
        {
            "localhost", "127.0.0.1", "emlakburada.com", "www.emlakburada.com", "gmk360.com", "www.gmk360.com"
        };

        private static readonly string[] ReservedSubdomains = { "www", "admin", "api", "mail", "ftp", "cdn" };

        public async Task InvokeAsync(HttpContext context, ApplicationDbContext db)
        {
            var host = context.Request.Host.Host ?? string.Empty;
            var path = context.Request.Path.Value ?? string.Empty;

            // Statik dosyalar için DB sorgusu yapma
            if (path.StartsWith("/css/", StringComparison.OrdinalIgnoreCase)
                || path.StartsWith("/js/", StringComparison.OrdinalIgnoreCase)
                || path.StartsWith("/lib/", StringComparison.OrdinalIgnoreCase)
                || path.StartsWith("/uploads/", StringComparison.OrdinalIgnoreCase)
                || path.StartsWith("/images/", StringComparison.OrdinalIgnoreCase)
                || path.StartsWith("/icons/", StringComparison.OrdinalIgnoreCase)
                || path.Equals("/sw.js", StringComparison.OrdinalIgnoreCase)
                || path.Equals("/favicon.ico", StringComparison.OrdinalIgnoreCase))
            {
                await next(context);
                return;
            }

            if (!string.IsNullOrEmpty(host) && !IgnoredHosts.Contains(host, StringComparer.OrdinalIgnoreCase))
            {
                var hostParts = host.Split('.');
                string? subdomain = null;

                if (hostParts.Length >= 3)
                {
                    if (host.EndsWith(".emlakburada.com", StringComparison.OrdinalIgnoreCase)
                        || host.EndsWith(".gmk360.com", StringComparison.OrdinalIgnoreCase))
                    {
                        subdomain = hostParts[0];
                    }
                }
                else if (hostParts.Length == 2 && hostParts[1].Equals("localhost", StringComparison.OrdinalIgnoreCase))
                {
                    subdomain = hostParts[0];
                }

                context.Items["FullHost"] = host;

                if (!string.IsNullOrEmpty(subdomain) && !ReservedSubdomains.Contains(subdomain, StringComparer.OrdinalIgnoreCase))
                {
                    subdomain = subdomain.Trim().ToLowerInvariant();
                    context.Items["Subdomain"] = subdomain;

                    var match = await GMK360.Web.Helpers.PropertyPortfolioHelper.ResolveSubdomainTenantAsync(db, subdomain, host);
                    if (match != null)
                    {
                        context.Items["TenantType"] = match.TenantType;
                        context.Items["TenantName"] = match.TenantName;
                        context.Items["TenantThemeColor"] = match.ThemeColor;
                        if (match.ComplexId.HasValue) context.Items["TenantComplexId"] = match.ComplexId.Value;
                        if (match.BuildingId.HasValue) context.Items["TenantBuildingId"] = match.BuildingId.Value;
                        if (match.ManagementCompanyId.HasValue) context.Items["TenantManagementCompanyId"] = match.ManagementCompanyId.Value;
                        if (match.AgencyId.HasValue) context.Items["TenantAgencyId"] = match.AgencyId.Value;
                    }
                }
                else if (string.IsNullOrEmpty(subdomain) && !string.IsNullOrWhiteSpace(host))
                {
                    var match = await GMK360.Web.Helpers.PropertyPortfolioHelper.ResolveSubdomainTenantAsync(db, null, host);
                    if (match != null)
                    {
                        context.Items["Subdomain"] = !string.IsNullOrEmpty(match.Subdomain) ? match.Subdomain : host.ToLowerInvariant();
                        context.Items["IsCustomDomain"] = true;
                        context.Items["TenantType"] = match.TenantType;
                        context.Items["TenantName"] = match.TenantName;
                        context.Items["TenantThemeColor"] = match.ThemeColor;
                        if (match.ComplexId.HasValue) context.Items["TenantComplexId"] = match.ComplexId.Value;
                        if (match.BuildingId.HasValue) context.Items["TenantBuildingId"] = match.BuildingId.Value;
                        if (match.ManagementCompanyId.HasValue) context.Items["TenantManagementCompanyId"] = match.ManagementCompanyId.Value;
                        if (match.AgencyId.HasValue) context.Items["TenantAgencyId"] = match.AgencyId.Value;
                    }
                }

                // Kök istekte kuruma özgü karşılama kapısına yönlendir ve diğer modüllere sızmayı kilitle
                var tenantType = context.Items["TenantType"] as string;
                if (string.IsNullOrEmpty(path) || path == "/")
                {
                    if (tenantType == "Site" || tenantType == "ManagementCompany")
                    {
                        context.Request.Path = "/TenantPortal/Site";
                    }
                    else if (tenantType == "Construction")
                    {
                        context.Request.Path = "/TenantPortal/Construction";
                    }
                    else
                    {
                        context.Request.Path = "/AgencyStore/Index";
                    }
                }
                else if (!string.IsNullOrEmpty(tenantType))
                {
                    bool isAllowedAuthOrShared = path.StartsWith("/Account", StringComparison.OrdinalIgnoreCase)
                        || path.StartsWith("/Profile", StringComparison.OrdinalIgnoreCase)
                        || path.StartsWith("/Pwa", StringComparison.OrdinalIgnoreCase)
                        || path.Equals("/manifest.webmanifest", StringComparison.OrdinalIgnoreCase)
                        || path.StartsWith("/TenantPortal", StringComparison.OrdinalIgnoreCase)
                        || path.StartsWith("/api/", StringComparison.OrdinalIgnoreCase)
                        || path.StartsWith("/Error", StringComparison.OrdinalIgnoreCase);

                    if (!isAllowedAuthOrShared)
                    {
                        bool isCrossModuleBlocked = false;
                        if (tenantType == "Site" || tenantType == "ManagementCompany")
                        {
                            isCrossModuleBlocked = path.StartsWith("/Dashboard", StringComparison.OrdinalIgnoreCase)
                                || path.StartsWith("/DigitalHome", StringComparison.OrdinalIgnoreCase)
                                || path.StartsWith("/Landlord", StringComparison.OrdinalIgnoreCase)
                                || path.StartsWith("/ConstructionProject", StringComparison.OrdinalIgnoreCase)
                                || path.StartsWith("/CustomerDashboard", StringComparison.OrdinalIgnoreCase)
                                || path.StartsWith("/AgencyStore", StringComparison.OrdinalIgnoreCase)
                                || path.StartsWith("/Admin", StringComparison.OrdinalIgnoreCase)
                                || path.StartsWith("/Usta", StringComparison.OrdinalIgnoreCase)
                                || path.StartsWith("/Taseron", StringComparison.OrdinalIgnoreCase)
                                || path.StartsWith("/Tedarikci", StringComparison.OrdinalIgnoreCase);
                        }
                        else if (tenantType == "Construction")
                        {
                            isCrossModuleBlocked = path.StartsWith("/Dashboard/Hub", StringComparison.OrdinalIgnoreCase)
                                || path.Equals("/Dashboard", StringComparison.OrdinalIgnoreCase)
                                || path.Equals("/Dashboard/Index", StringComparison.OrdinalIgnoreCase)
                                || path.StartsWith("/DigitalHome", StringComparison.OrdinalIgnoreCase)
                                || path.StartsWith("/Landlord", StringComparison.OrdinalIgnoreCase)
                                || path.StartsWith("/BuildingManager", StringComparison.OrdinalIgnoreCase)
                                || path.StartsWith("/FacilityPortal", StringComparison.OrdinalIgnoreCase)
                                || path.StartsWith("/AgencyStore", StringComparison.OrdinalIgnoreCase)
                                || path.StartsWith("/Admin", StringComparison.OrdinalIgnoreCase);
                        }
                        else if (tenantType == "Agency")
                        {
                            isCrossModuleBlocked = path.StartsWith("/Dashboard/Hub", StringComparison.OrdinalIgnoreCase)
                                || path.StartsWith("/DigitalHome", StringComparison.OrdinalIgnoreCase)
                                || path.StartsWith("/Landlord", StringComparison.OrdinalIgnoreCase)
                                || path.StartsWith("/BuildingManager", StringComparison.OrdinalIgnoreCase)
                                || path.StartsWith("/FacilityPortal", StringComparison.OrdinalIgnoreCase)
                                || path.StartsWith("/ConstructionProject", StringComparison.OrdinalIgnoreCase)
                                || path.StartsWith("/Admin", StringComparison.OrdinalIgnoreCase);
                        }

                        if (isCrossModuleBlocked)
                        {
                            var safeTarget = GMK360.Web.Helpers.PropertyPortfolioHelper.GetSubdomainLandingPath(context) ?? "/";
                            context.Response.Redirect(safeTarget);
                            return;
                        }
                    }
                }
            }

            await next(context);
        }
    }
}
