using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Sollicito.Api.Tests.Outils;

namespace Sollicito.Api.Tests;

/// <summary>Un lancement qui échoue rend son erreur, jamais ObjectDisposedException à sa place (#169).</summary>
public sealed class UsineDeLApiTests
{
    [Fact]
    public async Task Un_lancement_qui_echoue_avant_que_la_fabrique_n_ecoute_rend_son_erreur()
    {
        // La course, forcée : sans la retenue du démarrage, la pause laisse à l'API le temps d'échouer et de libérer son hôte.
        var erreur = await Assert.ThrowsAsync<InvalidOperationException>(() => ApiLancee.LancerAsync(
            builder => builder.ConfigureAppConfiguration((_, configuration) =>
                configuration.AddInMemoryCollection([new("preferHostingUrls", "true")])),
            avantLEcoute: () => Thread.Sleep(TimeSpan.FromSeconds(1))));

        Assert.Contains("preferHostingUrls", erreur.Message, StringComparison.Ordinal);
    }
}
