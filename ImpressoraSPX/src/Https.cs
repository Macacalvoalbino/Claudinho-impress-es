// HTTPS sem senha de administrador: cria uma "raiz" própria + um certificado para
// printproxy.wms.shopeemobile.com, localhost e 127.0.0.1, e confia na raiz só para este usuário
// (repositório "Raiz" do usuário atual: o Windows pergunta "Sim/Não", sem pedir senha).
using System;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace ImpressoraSpx
{
    public static class Https
    {
        public static readonly string[] Nomes = { "printproxy.wms.shopeemobile.com", "localhost" };

        static string ArqPfx { get { return Path.Combine(Pastas.Dados, "https.pfx"); } }
        static string ArqSenha { get { return Path.Combine(Pastas.Dados, "https.senha"); } }
        static string ArqRaiz { get { return Path.Combine(Pastas.Dados, "https-raiz.cer"); } }

        static readonly object trava = new object();
        static X509Certificate2 carregado;

        public static bool Existe { get { return File.Exists(ArqPfx) && File.Exists(ArqSenha); } }

        // Certificado para o servidor (null = HTTPS não ativado)
        public static X509Certificate2 Certificado()
        {
            lock (trava)
            {
                if (carregado != null) return carregado;
                if (!Existe) return null;
                try
                {
                    byte[] senhaCifrada = File.ReadAllBytes(ArqSenha);
                    string senha = Encoding.UTF8.GetString(ProtectedData.Unprotect(senhaCifrada, null, DataProtectionScope.CurrentUser));
                    carregado = new X509Certificate2(File.ReadAllBytes(ArqPfx), senha, X509KeyStorageFlags.UserKeySet | X509KeyStorageFlags.PersistKeySet);
                    if (carregado.NotAfter < DateTime.Now.AddDays(7))
                        Log.Info("Atenção: o certificado HTTPS vence em " + carregado.NotAfter.ToString("dd/MM/yyyy") + ". Use --https-criar e --https-confiar de novo.");
                    return carregado;
                }
                catch (Exception ex)
                {
                    Log.Info("Não consegui carregar o certificado HTTPS: " + ex.Message);
                    return null;
                }
            }
        }

        public static void Criar()
        {
            lock (trava)
            {
                DateTimeOffset agora = DateTimeOffset.Now.AddDays(-1);
                using (RSA chaveRaiz = RSA.Create(2048))
                using (RSA chave = RSA.Create(2048))
                {
                    CertificateRequest pedRaiz = new CertificateRequest("CN=Impressora SPX (raiz local), O=Impressora SPX", chaveRaiz, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                    pedRaiz.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, true, 0, true));
                    pedRaiz.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
                    pedRaiz.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(pedRaiz.PublicKey, false));
                    using (X509Certificate2 raiz = pedRaiz.CreateSelfSigned(agora, agora.AddYears(10)))
                    {
                        CertificateRequest ped = new CertificateRequest("CN=printproxy.wms.shopeemobile.com, O=Impressora SPX", chave, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                        SubjectAlternativeNameBuilder san = new SubjectAlternativeNameBuilder();
                        foreach (string n in Nomes) san.AddDnsName(n);
                        san.AddIpAddress(IPAddress.Loopback);
                        san.AddIpAddress(IPAddress.IPv6Loopback);
                        ped.CertificateExtensions.Add(san.Build());
                        ped.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, false));
                        ped.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, true));
                        OidCollection usos = new OidCollection();
                        usos.Add(new Oid("1.3.6.1.5.5.7.3.1"));   // autenticação de servidor
                        ped.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(usos, false));
                        ped.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(ped.PublicKey, false));

                        byte[] serie = new byte[16];
                        using (RandomNumberGenerator rng = RandomNumberGenerator.Create()) rng.GetBytes(serie);
                        serie[0] &= 0x7F;
                        using (X509Certificate2 semChave = ped.Create(raiz, agora, agora.AddYears(2), serie))
                        using (X509Certificate2 comChave = semChave.CopyWithPrivateKey(chave))
                        {
                            byte[] senhaBytes = new byte[24];
                            using (RandomNumberGenerator rng = RandomNumberGenerator.Create()) rng.GetBytes(senhaBytes);
                            string senha = Convert.ToBase64String(senhaBytes);
                            File.WriteAllBytes(ArqPfx, comChave.Export(X509ContentType.Pfx, senha));
                            File.WriteAllBytes(ArqSenha, ProtectedData.Protect(Encoding.UTF8.GetBytes(senha), null, DataProtectionScope.CurrentUser));
                            File.WriteAllBytes(ArqRaiz, raiz.Export(X509ContentType.Cert));
                        }
                    }
                }
                carregado = null;
                Log.Info("Certificado HTTPS criado em " + Pastas.Dados);
            }
        }

        // Põe a raiz no repositório "Autoridades de Certificação Raiz Confiáveis" do usuário (o Windows pergunta)
        public static bool Confiar()
        {
            if (!File.Exists(ArqRaiz)) Criar();
            X509Certificate2 raiz = new X509Certificate2(File.ReadAllBytes(ArqRaiz));
            X509Store loja = new X509Store(StoreName.Root, StoreLocation.CurrentUser);
            try
            {
                loja.Open(OpenFlags.ReadWrite);
                loja.Add(raiz);   // aqui aparece a janela do Windows; "Não" gera erro
            }
            catch (CryptographicException ex)
            {
                Log.Info("A pessoa não confirmou o certificado (ou o Windows recusou): " + ex.Message);
                return false;
            }
            finally { loja.Close(); }
            bool ok = Confiado();
            Log.Info(ok ? "Certificado HTTPS confiado para este usuário." : "Certificado HTTPS não ficou confiado.");
            return ok;
        }

        public static bool Confiado()
        {
            if (!File.Exists(ArqRaiz)) return false;
            try
            {
                X509Certificate2 raiz = new X509Certificate2(File.ReadAllBytes(ArqRaiz));
                X509Store loja = new X509Store(StoreName.Root, StoreLocation.CurrentUser);
                loja.Open(OpenFlags.ReadOnly);
                try { return loja.Certificates.Find(X509FindType.FindByThumbprint, raiz.Thumbprint, false).Count > 0; }
                finally { loja.Close(); }
            }
            catch { return false; }
        }

        public static void Remover()
        {
            lock (trava)
            {
                if (File.Exists(ArqRaiz))
                {
                    try
                    {
                        X509Certificate2 raiz = new X509Certificate2(File.ReadAllBytes(ArqRaiz));
                        X509Store loja = new X509Store(StoreName.Root, StoreLocation.CurrentUser);
                        loja.Open(OpenFlags.ReadWrite);
                        try
                        {
                            foreach (X509Certificate2 c in loja.Certificates.Find(X509FindType.FindByThumbprint, raiz.Thumbprint, false))
                                loja.Remove(c);
                        }
                        finally { loja.Close(); }
                    }
                    catch (Exception ex) { Log.Info("Remover certificado da raiz: " + ex.Message); }
                }
                try
                {
                    if (carregado != null) { carregado.Reset(); carregado = null; }
                }
                catch { }
                foreach (string a in new string[] { ArqPfx, ArqSenha, ArqRaiz })
                    try { File.Delete(a); } catch { }
                Log.Info("HTTPS removido.");
            }
        }
    }
}
