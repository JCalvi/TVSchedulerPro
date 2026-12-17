using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.DataProtection;

partial record State
{
    // A dedicated protection purpose keeps this credential separate from ordinary settings.
    static IDataProtector CertificateVault=>Vault.Value.CreateProtector("Recorder.HTTPS.v1");

    internal static string ProtectServerCertificate(X509Certificate2 cert)
    {
        var bytes=cert.Export(X509ContentType.Pkcs12);
        try { return Convert.ToBase64String(CertificateVault.Protect(bytes)); }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    internal static X509Certificate2 OpenServerCertificate(string value)
    {
        var bytes=CertificateVault.Unprotect(Convert.FromBase64String(value));
        // Schannel needs a key container. Its lifetime follows the loaded certificate.
        try { return X509CertificateLoader.LoadPkcs12(bytes,null,X509KeyStorageFlags.MachineKeySet); }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }
}

sealed partial record Listener
{
    internal const string Automatic="auto";
    internal static X509Certificate2 CreateCertificate(string[] addresses)
    {
        using var rsa=RSA.Create(2048);
        var request=new CertificateRequest("CN=TV Scheduler Pro",rsa,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false,false,0,true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(
            X509KeyUsageFlags.DigitalSignature|X509KeyUsageFlags.KeyEncipherment,true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
            new OidCollection { new Oid("1.3.6.1.5.5.7.3.1") },false));
        var names=new SubjectAlternativeNameBuilder();
        names.AddDnsName(ComputerName);
        foreach(string address in addresses)names.AddIpAddress(IPAddress.Parse(address));
        request.CertificateExtensions.Add(names.Build());
        var now=DateTimeOffset.UtcNow;
        return request.CreateSelfSigned(now.AddMinutes(-5),now.AddDays(365));
    }

    internal X509Certificate2? SavedAutomaticCertificate()
    {
        if(Thumbprint!=Automatic || Address=="")return null;
        try { return ServerCertificate(); }
        catch(Exception e) when(CertificateError(e)) { return null; }
    }

    Listener PrepareCertificate(Listener previous)
    {
        if(Thumbprint!=Automatic)
        {
            if(!Certificates().ContainsKey(Thumbprint))
                throw new InvalidDataException("Select an installed server certificate or use automatic setup.");
            return this;
        }
        if(previous.Thumbprint==Automatic && Addresses().ToHashSet().SetEquals(previous.Addresses()))
        {
            using var existing=previous.SavedAutomaticCertificate();
            if(existing!=null && existing.HasPrivateKey && existing.NotBefore<=DateTime.Now && Addresses().All(a=>existing.MatchesHostname(a,false,false)) && existing.NotAfter>DateTime.Now.AddDays(30) && existing.MatchesHostname(ComputerName,false,false))
                return this with {ProtectedCertificate=previous.ProtectedCertificate};
        }
        using var created=CreateCertificate(Addresses());
        return this with {ProtectedCertificate=State.ProtectServerCertificate(created)};
    }
}
