using System.Security.Cryptography.X509Certificates;
using Booking.Web.Data;
using Microsoft.AspNetCore.DataProtection;

namespace Booking.Web.Security;

/// <summary>
/// Where the keys behind sign-in cookies and form tokens live. A folder if one is named, otherwise
/// the database, encrypted with a certificate so a copy of the database alone can't forge a sign-in.
/// </summary>
public static class KeyStorage
{
    public static void AddKeyStorage(this IServiceCollection services, IConfiguration configuration, bool production)
    {
        var keys = services.AddDataProtection().SetApplicationName("Booking");
        if (configuration["DataProtection:KeyPath"] is { Length: > 0 } path)
        {
            keys.PersistKeysToFileSystem(new DirectoryInfo(path));
            return;
        }

        keys.PersistKeysToDbContext<BookingDbContext>();
        if (configuration["DataProtection:Certificate"] is { Length: > 0 } certificate)
        {
            var loaded = X509CertificateLoader.LoadPkcs12(Convert.FromBase64String(certificate), password: null);
            // The second call is what lets a certificate that is not in a system store decrypt.
            keys.ProtectKeysWithCertificate(loaded).UnprotectKeysWithAnyCertificate(loaded);
        }
        else if (production)
        {
            throw new InvalidOperationException(
                "Set DataProtection__Certificate (or DataProtection__KeyPath). See the deploy guide.");
        }
    }
}
