using System.Linq;
using System.Threading.Tasks;
using GMK360.Core.Interfaces;
using GMK360.Core.Services;
using GMK360.Core.Settings;
using GMK360.Data.Contexts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace GMK360.Web.Services
{
    /// <summary>
    /// Veritabanında tanımlı aktif SMTP ayarını (SystemEmailSettings) appsettings fallback'i ile birleştirerek e-posta gönderir.
    /// </summary>
    public class DbAwareEmailService : IEmailService
    {
        private readonly ApplicationDbContext _context;
        private readonly IOptions<MailSettings> _fallbackOptions;
        private readonly ILogger<DbAwareEmailService> _logger;

        public DbAwareEmailService(
            ApplicationDbContext context,
            IOptions<MailSettings> fallbackOptions,
            ILogger<DbAwareEmailService> logger)
        {
            _context = context;
            _fallbackOptions = fallbackOptions;
            _logger = logger;
        }

        public async Task SendEmailAsync(string to, string subject, string body)
        {
            await SendEmailWithResultAsync(to, subject, body, null);
        }

        public async Task<EmailSendResult> SendEmailWithResultAsync(string to, string subject, string body, MailSettings? overrideSettings = null, string? senderNameOverride = null)
        {
            if (overrideSettings != null)
            {
                if (!string.IsNullOrWhiteSpace(senderNameOverride))
                {
                    overrideSettings = new MailSettings
                    {
                        Host = overrideSettings.Host,
                        Port = overrideSettings.Port,
                        Mail = overrideSettings.Mail,
                        Password = overrideSettings.Password,
                        SenderName = senderNameOverride.Trim(),
                        EnableSsl = overrideSettings.EnableSsl,
                        IgnoreCertificateErrors = overrideSettings.IgnoreCertificateErrors
                    };
                }
                return await EmailService.SendWithSettingsAsync(overrideSettings, to, subject, body, _logger);
            }

            var fb = _fallbackOptions.Value ?? new MailSettings();
            var dbSetting = await _context.SystemEmailSettings
                .AsNoTracking()
                .Where(s => s.IsActive && !s.IsDeleted)
                .OrderByDescending(s => s.Id)
                .FirstOrDefaultAsync();

            string effectiveSender = !string.IsNullOrWhiteSpace(senderNameOverride)
                ? senderNameOverride.Trim()
                : (dbSetting != null && !string.IsNullOrWhiteSpace(dbSetting.SenderName) ? dbSetting.SenderName : fb.SenderName);

            var effective = dbSetting != null
                ? new MailSettings
                {
                    Host = !string.IsNullOrWhiteSpace(dbSetting.Host) ? dbSetting.Host : fb.Host,
                    Port = dbSetting.Port > 0 ? dbSetting.Port : (fb.Port > 0 ? fb.Port : 587),
                    Mail = !string.IsNullOrWhiteSpace(dbSetting.Mail) ? dbSetting.Mail : fb.Mail,
                    Password = !string.IsNullOrWhiteSpace(dbSetting.Password) ? dbSetting.Password : fb.Password,
                    SenderName = effectiveSender,
                    EnableSsl = dbSetting.EnableSsl,
                    IgnoreCertificateErrors = dbSetting.IgnoreCertificateErrors
                }
                : new MailSettings
                {
                    Host = fb.Host,
                    Port = fb.Port,
                    Mail = fb.Mail,
                    Password = fb.Password,
                    SenderName = effectiveSender,
                    EnableSsl = fb.EnableSsl,
                    IgnoreCertificateErrors = fb.IgnoreCertificateErrors
                };

            return await EmailService.SendWithSettingsAsync(effective, to, subject, body, _logger);
        }
    }
}
