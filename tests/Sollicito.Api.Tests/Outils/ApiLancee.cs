using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Sollicito.Api.Securite;
using Sollicito.Infrastructure.IA.EnLigne;
using Sollicito.Infrastructure.Persistance;

namespace Sollicito.Api.Tests.Outils;

/// <summary>
/// L'API lancée dans le processus des tests, telle que <c>Program</c> la construit, sur un vrai Kestrel :
/// 127.0.0.1 et un port choisi au lancement. Le serveur de test en mémoire (TestServer) ne convient pas : il
/// n'ouvre aucune adresse, et c'est sur l'adresse réellement ouverte que l'API contrôle Host et Origin. Sa base
/// vit dans un dossier temporaire propre à ce lancement, jamais dans le dossier de données de l'utilisateur, et
/// disparaît avec lui.
/// </summary>
public sealed class ApiLancee : IAsyncLifetime
{
    private readonly UsineDeLApi _racine;
    private readonly WebApplicationFactory<Program> _usine;

    /// <summary>L'API telle qu'elle se lance, en environnement de développement (celui des tests).</summary>
    public ApiLancee()
        : this(_ => { })
    {
    }

    private ApiLancee(Action<IWebHostBuilder> ajuster, Action? avantLEcoute = null)
    {
        _racine = new UsineDeLApi(avantLEcoute);
        _usine = _racine.WithWebHostBuilder(builder =>
        {
            // Avant les réglages du test, qui peuvent encore le remplacer.
            builder.ConfigureTestServices(services => services.AddSingleton(new DossierDeLaBase(DossierDeDonnees)));
            ajuster(builder);
            // Après eux : la garde voit le dossier qui servira.
            builder.ConfigureTestServices(GarderLeDossierDeLUtilisateur);
            // Après eux aussi : les fournisseurs d'IA en ligne passent toujours par le faux, jamais par le réseau (#48, ADR-0002).
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<TransportDeLIA>();
                services.AddSingleton(new TransportDeLIA(() => FauxFournisseur));
            });
        });
    }

    /// <summary>
    /// Le faux des fournisseurs d'IA en ligne, posé à la place du transport : le test y prévoit les réponses, et y lit les
    /// requêtes reçues. Sans réponse prévue, un appel échoue, et l'API refuse de se fermer sans le dire.
    /// </summary>
    public FauxFournisseurEnLigne FauxFournisseur { get; } = new();

    // Garde (#28) : aucun test ne construit l'API sur le dossier de données de l'utilisateur, où une restauration
    // remplacerait sa vraie base. Elle joue pendant la construction, avant que la préparation de la base ne démarre.
    private static void GarderLeDossierDeLUtilisateur(IServiceCollection services)
    {
        var dossier = services.LastOrDefault(service => service.ServiceType == typeof(DossierDeLaBase))?.ImplementationInstance as DossierDeLaBase
            ?? throw new InvalidOperationException("Un test donne toujours son propre dossier de données à l'API.");
        var chemin = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dossier.Chemin));
        var deLUtilisateur = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Donnees.DossierDeDonnees.DeLUtilisateur()));
        if (string.Equals(chemin, deLUtilisateur, StringComparison.OrdinalIgnoreCase)
            || chemin.StartsWith(deLUtilisateur + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Un test ne démarre jamais l'API sur le dossier de données de l'utilisateur.");
        }
    }

    /// <summary>Le dossier temporaire où vit la base de ce lancement.</summary>
    public string DossierDeDonnees { get; } = Directory.CreateTempSubdirectory("sollicito-tests-").FullName;

    /// <summary>Origine de l'interface et adresse de l'API : « http://127.0.0.1:port ».</summary>
    public Uri Adresse { get; private set; } = null!;

    /// <summary>Port choisi au lancement.</summary>
    public int Port => Adresse.Port;

    /// <summary>Client HTTP qui envoie les en-têtes tels qu'écrits : ni cookies gérés, ni redirections suivies.</summary>
    public HttpClient Client { get; private set; } = null!;

    /// <summary>Services de l'API lancée.</summary>
    public IServiceProvider Services => _usine.Services;

    /// <summary>Jeton du lancement, lu dans les services comme le fera la fenêtre hôte.</summary>
    public string Jeton => Services.GetRequiredService<JetonDeLancement>().Valeur();

    /// <summary>Origine de l'interface, telle que le navigateur l'écrit dans l'en-tête <c>Origin</c>.</summary>
    public string Origine => Adresse.GetLeftPart(UriPartial.Authority);

    /// <summary>Remplace « {port} », « {origine} » et « {jeton} » par leur valeur pour ce lancement.</summary>
    public string Remplir(string modele) => modele
        .Replace("{port}", Port.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)
        .Replace("{origine}", Origine, StringComparison.Ordinal)
        .Replace("{jeton}", Jeton, StringComparison.Ordinal);

    /// <summary>
    /// Lance l'API après avoir ajusté sa construction (environnement, configuration, journaux). Un lancement qui échoue rend
    /// son erreur (<see cref="UsineDeLApi"/>) ; <paramref name="avantLEcoute"/> ne sert qu'au test de cette garantie.
    /// </summary>
    public static async Task<ApiLancee> LancerAsync(Action<IWebHostBuilder> ajuster, Action? avantLEcoute = null)
    {
        var api = new ApiLancee(ajuster, avantLEcoute);
        try
        {
            await api.InitializeAsync();
            return api;
        }
        catch
        {
            await api.DisposeAsync();
            throw;
        }
    }

    // L'hôte démarre sur un fil à lui, jamais sur un fil du pool (#130). StartServer est synchrone : WebApplicationFactory y
    // attend la fin du démarrage de l'hôte (host.Start()), alors que ce démarrage a lui-même besoin de fils du pool pour ses
    // suites asynchrones. Quatre tests qui démarrent ensemble sur un runner à quatre processeurs peuvent y bloquer tous les
    // fils de départ du pool : la CI a montré la famine (alertes « heartbeat » de Kestrel, un lancement de plus de 30 s).
    public async ValueTask InitializeAsync()
    {
        await Task.Factory.StartNew(
            () =>
            {
                _usine.UseKestrel();
                _usine.StartServer();
            },
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);
        Adresse = new Uri(Services.GetRequiredService<AdresseDEcoute>().Origine);
        Client = new HttpClient(new SocketsHttpHandler { UseCookies = false, AllowAutoRedirect = false })
        {
            BaseAddress = Adresse,
        };
    }

    /// <summary>
    /// Envoie une requête. Avec <paramref name="jeton"/> à vrai, elle porte le jeton dans son en-tête dédié ;
    /// <paramref name="preparer"/> ajoute ensuite ce que le test veut (Host, Origin, cookie, corps…).
    /// </summary>
    public async Task<HttpResponseMessage> EnvoyerAsync(
        HttpMethod methode,
        string chemin,
        bool jeton,
        Action<HttpRequestMessage>? preparer = null)
    {
        using var requete = new HttpRequestMessage(methode, new Uri(chemin, UriKind.Relative));
        if (jeton)
        {
            requete.Headers.Add(JetonDeLancement.EnTete, Jeton);
        }

        preparer?.Invoke(requete);
        return await Client.SendAsync(requete, TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// Envoie une requête écrite à la main sur une connexion TCP, pour ce qu'un client HTTP ne sait pas
    /// envoyer (HTTP/1.0 sans Host, adresse absolue, en-tête répété), et rend la ligne d'état de la réponse.
    /// </summary>
    public async Task<string> EnvoyerBrutAsync(string requete)
    {
        var annulation = TestContext.Current.CancellationToken;
        using var tcp = new TcpClient(AddressFamily.InterNetwork);
        await tcp.ConnectAsync(IPAddress.Loopback, Port, annulation);
        var flux = tcp.GetStream();
        await flux.WriteAsync(Encoding.ASCII.GetBytes(requete), annulation);
        using var lecteur = new StreamReader(flux, Encoding.ASCII);
        return await lecteur.ReadLineAsync(annulation) ?? "";
    }

    public async ValueTask DisposeAsync()
    {
        Client?.Dispose();
        await _racine.DisposeAsync();
        // La base est refermée : sans regroupement des connexions, plus rien ne tient son fichier. Un outil du poste
        // (antivirus, indexation) peut encore l'ouvrir un instant : on réessaie, sans jamais masquer l'erreur du test.
        for (var essai = 1; Directory.Exists(DossierDeDonnees); essai++)
        {
            try
            {
                Directory.Delete(DossierDeDonnees, recursive: true);
            }
            catch (IOException) when (essai < 20)
            {
                await Task.Delay(100);
            }
            catch (IOException)
            {
                // Le dossier temporaire reste : le système le videra.
                break;
            }
        }

        if (FauxFournisseur.AppelsSansReponsePrevue > 0)
        {
            throw new InvalidOperationException("Un test a demandé l'IA en ligne sans réponse prévue : il n'atteint jamais le réseau.");
        }
    }
}
