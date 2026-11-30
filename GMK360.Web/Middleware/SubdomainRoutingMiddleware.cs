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

                // Kök istekte kuruma özgü karşılama kapısına yönlendir
                if (string.IsNullOrEmpty(path) || path == "/")
                {
                    var tenantType = context.Items["TenantType"] as string;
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
            }

            await next(context);
        }
    }
}
