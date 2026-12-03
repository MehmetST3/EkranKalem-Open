using System.IO;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using EkranKalem.Streaming;

namespace EkranKalem.ControlPanel;

internal sealed class HostIdentity
{
    internal const int Port = 37981;
    private const int TokenLength = 16;
    private const string IdentityFile = "pairing-v2.dat";
    private readonly string _directory;

    public HostIdentity() => _directory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EkranKalem");

    public bool HasIdentity => File.Exists(Path.Combine(_directory, IdentityFile));

    public bool AllowPen => File.Exists(Path.Combine(_directory, "allow-pen"));

    public (bool Extended, string? Name) ReadDisplayPreference()
    {
        try
        {
            var fields = File.ReadAllText(Path.Combine(_directory, "last-display")).Split('|', 2);
            if (fields.Length == 2 && fields[0] is "mirror" or "extend")
                return (fields[0] == "extend", fields[1]);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return (false, null);
    }

    public void RememberDisplay(bool extended, string name)
    {
        Directory.CreateDirectory(_directory);
        var path = Path.Combine(_directory, "last-display");
        var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(temporary, $"{(extended ? "extend" : "mirror")}|{name}");
            File.Move(temporary, path, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }

    public void SetAllowPen(bool allow)
    {
        Directory.CreateDirectory(_directory);
        var path = Path.Combine(_directory, "allow-pen");
        if (allow)
            using (File.Open(path, FileMode.OpenOrCreate, FileAccess.Write)) { }
        else
            File.Delete(path);
    }

    public void Reset()
    {
        SetAllowPen(false);
        File.Delete(Path.Combine(_directory, IdentityFile));
    }

    // The server takes ownership of the returned certificate.
    public (X509Certificate2 Certificate, string Token) Open()
    {
        Directory.CreateDirectory(_directory);
        var path = Path.Combine(_directory, IdentityFile);
        if (!File.Exists(path))
            Create(path);

        var clear = ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser);
        try
        {
            if (clear.Length <= TokenLength)
                throw new CryptographicException("Eşleşme dosyası geçersiz.");

            var token = Convert.ToHexStringLower(clear.AsSpan(0, TokenLength));
            var certificate = X509CertificateLoader.LoadPkcs12(clear.AsSpan(TokenLength), ReadOnlySpan<char>.Empty,
                X509KeyStorageFlags.UserKeySet);
            if (DateTime.UtcNow >= certificate.NotAfter.ToUniversalTime())
            {
                certificate.Dispose();
                throw new CryptographicException("Eşleşme sertifikasının süresi doldu.");
            }

            return (certificate, token);
        }
        finally { CryptographicOperations.ZeroMemory(clear); }
    }

    private static void Create(string path)
    {
        using var certificate = DisplayServer.CreateCertificate(null, TimeSpan.FromDays(1095));
        var bundle = certificate.Export(X509ContentType.Pkcs12, string.Empty);
        var clear = new byte[TokenLength + bundle.Length];
        RandomNumberGenerator.Fill(clear.AsSpan(0, TokenLength));
        bundle.CopyTo(clear.AsSpan(TokenLength));
        var scratch = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllBytes(scratch, ProtectedData.Protect(clear, null, DataProtectionScope.CurrentUser));
            try { File.Move(scratch, path); }
            catch (IOException) when (File.Exists(path)) { /* Another launch created the identity first. */ }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(clear);
            CryptographicOperations.ZeroMemory(bundle);
            File.Delete(scratch);
        }
    }
}
