using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using V2Go.Core;

namespace V2Go.Core.Tests;

public class TrustedRootsTests
{
    static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;

    static X509Certificate2 Root(string name)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest($"CN={name}", key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        return request.CreateSelfSigned(Now.AddYears(-2), Now.AddYears(2));
    }

    static X509Certificate2 Site(X509Certificate2 root, int endsInDays, string purpose = "1.3.6.1.5.5.7.3.1")
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=example.com", key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new(purpose)], false));
        return request.Create(root, Now.AddDays(-90), Now.AddDays(endsInDays), RandomNumberGenerator.GetBytes(8));
    }

    [Fact]
    public void Only_valid_certificates_of_the_added_roots_are_accepted()
    {
        using var root = Root("Ours");
        using var other = Root("Other");
        bool Accepts(X509Certificate2? site, SslPolicyErrors errors = SslPolicyErrors.RemoteCertificateChainErrors) => TrustedRoots.Accepts([root], site, null, errors);

        Assert.True(Accepts(Site(root, 30)));
        Assert.True(Accepts(Site(other, 30), SslPolicyErrors.None)); // the system knows it
        Assert.False(Accepts(Site(other, 30)));
        Assert.False(Accepts(Site(root, -1))); // expired
        Assert.False(Accepts(Site(root, 30, "1.3.6.1.5.5.7.3.2"))); // not for servers
        Assert.False(Accepts(Site(root, 30), SslPolicyErrors.RemoteCertificateNameMismatch));
        Assert.False(Accepts(Site(root, 30), SslPolicyErrors.RemoteCertificateNameMismatch | SslPolicyErrors.RemoteCertificateChainErrors));
        Assert.False(Accepts(null, SslPolicyErrors.RemoteCertificateNotAvailable));
    }
}
