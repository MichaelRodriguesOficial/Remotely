using Monitaris.Shared.Models;
using Monitaris.Shared.Services;

namespace Monitaris.Shared.Tests;

[TestClass]
public class EmbeddedServerDataProviderTests
{
    private readonly EmbeddedServerDataProvider _provider = EmbeddedServerDataProvider.Instance;

    [TestMethod]
    [DataRow("https://suporte.empresa.com.br", "")]
    [DataRow("http://10.0.0.5:5000", "0ca90fd7-1943-4970-a3d1-04f33d56de5f")]
    public void Trailer_AppendedToExecutable_RoundTrips(string serverUrl, string orgId)
    {
        var dir = Directory.CreateTempSubdirectory("monitaris-trailer");
        try
        {
            // Nome simples, sem nenhum dado do servidor.
            var filePath = Path.Combine(dir.FullName, "Monitaris_Desktop_x64.exe");
            var fakeExe = new byte[4096];
            Random.Shared.NextBytes(fakeExe);

            var data = new EmbeddedServerData(new Uri(serverUrl), orgId);
            File.WriteAllBytes(filePath, [.. fakeExe, .. _provider.CreateTrailer(data)]);

            var result = _provider.TryGetEmbeddedData(filePath);
            Assert.IsTrue(result.IsSuccess);
            Assert.AreEqual(new Uri(serverUrl), result.Value.ServerUrl);
            Assert.AreEqual(orgId, result.Value.OrganizationId);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [TestMethod]
    public void Trailer_Missing_FileNameIsIgnored()
    {
        var dir = Directory.CreateTempSubdirectory("monitaris-trailer");
        try
        {
            var filePath = Path.Combine(dir.FullName, "Monitaris_Desktop_x64 (suporte.empresa.com.br).exe");
            File.WriteAllBytes(filePath, new byte[2048]);

            // Renomear o arquivo não pode escolher o servidor.
            Assert.IsFalse(_provider.TryGetEmbeddedData(filePath).IsSuccess);

            var plain = Path.Combine(dir.FullName, "Monitaris_Desktop_x64.exe");
            File.WriteAllBytes(plain, new byte[2048]);
            Assert.IsFalse(_provider.TryGetEmbeddedData(plain).IsSuccess);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }
}
