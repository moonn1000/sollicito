using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;

namespace Sollicito.Api.Tests.Outils;

/// <summary>
/// La fabrique de l'API des tests, qui rend toujours l'erreur vraie d'un lancement qui échoue (#169). <c>Program</c> tourne
/// sur son propre fil, et continue dès son hôte construit : s'il échoue aussitôt, il libère cet hôte, parfois avant que la
/// fabrique n'en lise les services pour attendre la fin du démarrage. Elle lève alors ObjectDisposedException, qui masque
/// l'erreur. Ici, l'hôte ne commence à démarrer qu'une fois la fabrique à l'écoute : la course n'a plus lieu.
/// </summary>
/// <param name="avantLEcoute">Appelé entre la construction de l'hôte et l'écoute de la fabrique : un test y force la course.</param>
internal sealed class UsineDeLApi(Action? avantLEcoute) : WebApplicationFactory<Program>
{
    private readonly TaskCompletionSource _feuVert = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder) =>
        builder.ConfigureTestServices(services => services
            .AddSingleton<ConsoleLifetime>()
            .AddSingleton<IHostLifetime>(fournisseur => new DemarrageRetenu(fournisseur.GetRequiredService<ConsoleLifetime>(), _feuVert.Task)));

    // Comme la méthode d'origine (construire, démarrer, attendre), le feu vert en plus. Le port imposé, qu'elle règle
    // aussi, ne sert pas : UseKestrel est appelé sans port.
    protected override IHost CreateHost(IHostBuilder builder)
    {
        IHost hote;
        Task demarrage;
        try
        {
            hote = builder.Build();
            avantLEcoute?.Invoke();
            // Rend la main une fois à l'écoute du démarrage, les services de l'hôte déjà lus.
            demarrage = hote.StartAsync();
        }
        finally
        {
            _feuVert.TrySetResult();
        }

        demarrage.GetAwaiter().GetResult();
        return hote;
    }

    // La durée de vie ordinaire de l'hôte, que l'hôte attend avant toute autre étape de son démarrage. L'attente bloque le
    // fil de Program, jamais un fil du pool (#130).
    private sealed class DemarrageRetenu(ConsoleLifetime dureeDeVie, Task feuVert) : IHostLifetime
    {
        public Task WaitForStartAsync(CancellationToken cancellationToken)
        {
            feuVert.Wait(cancellationToken);
            return dureeDeVie.WaitForStartAsync(cancellationToken);
        }

        public Task StopAsync(CancellationToken cancellationToken) => dureeDeVie.StopAsync(cancellationToken);
    }
}
