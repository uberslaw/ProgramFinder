using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace ProgramFinder.Core;

internal static class SignatureReader
{
    public static void Apply(ProgramRecord record)
    {
        try
        {
#pragma warning disable SYSLIB0057
            using var certificate = new X509Certificate2(X509Certificate.CreateFromSignedFile(record.FullPath));
#pragma warning restore SYSLIB0057
            record.IsSigned = true;
            record.SignerSubject = EvidenceText.Clean(certificate.Subject);
            record.Signer = EvidenceText.CommonName(certificate.Subject) ?? record.SignerSubject;
            record.SignerThumbprint = EvidenceText.Clean(certificate.Thumbprint);
            record.SignerNotAfterUtc = new DateTimeOffset(certificate.NotAfter);
        }
        catch (CryptographicException)
        {
            record.IsSigned = false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            record.SignatureError = ex.Message;
        }
    }
}
