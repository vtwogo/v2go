using System.Net.Security;
using System.Security.Cryptography.X509Certificates;

namespace V2Go.Core;

/// <summary>Certificate authorities that an old system doesn't know yet.</summary>
public static class TrustedRoots
{
    /// <summary>Null when the system's own list is enough.</summary>
    public static X509Certificate2Collection? Extra { get; set; }

    /// <summary>Accepts what the system accepts and, besides, valid chains that end in <see cref="Extra"/>.</summary>
    public static SocketsHttpHandler WithExtraRoots(this SocketsHttpHandler handler)
    {
        if (Extra is { } roots) handler.SslOptions.RemoteCertificateValidationCallback = (_, certificate, chain, errors) => Accepts(roots, certificate, chain, errors);
        return handler;
    }

    public static bool Accepts(X509Certificate2Collection roots, X509Certificate? certificate, X509Chain? sent, SslPolicyErrors errors)
    {
        if (errors == SslPolicyErrors.None) return true;
        if (errors != SslPolicyErrors.RemoteCertificateChainErrors || certificate is null) return false; // a wrong name stays wrong
        using var chain = new X509Chain();
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.CustomTrustStore.AddRange(roots);
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck; // as by default for HTTPS in .NET
        chain.ChainPolicy.ApplicationPolicy.Add(new("1.3.6.1.5.5.7.3.1")); // for servers
        if (sent is not null)
        {
            chain.ChainPolicy.ExtraStore.AddRange(sent.ChainPolicy.ExtraStore);
            foreach (var element in sent.ChainElements) chain.ChainPolicy.ExtraStore.Add(element.Certificate);
        }
        using var leaf = new X509Certificate2(certificate);
        return chain.Build(leaf);
    }
}
