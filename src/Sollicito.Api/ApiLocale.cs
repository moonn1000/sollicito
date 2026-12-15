using System.Net;
using System.Text.Json.Serialization;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.FileProviders;
using Sollicito.Api.Candidatures;
using Sollicito.Api.Contacts;
using Sollicito.Api.Donnees;
using Sollicito.Api.Erreurs;
using Sollicito.Api.Export;
using Sollicito.Api.IA;
using Sollicito.Api.Interface;
using Sollicito.Api.Journaux;
using Sollicito.Api.Offres;
using Sollicito.Api.Relances;
using Sollicito.Api.Sauvegardes;
using Sollicito.Api.Securite;
using Sollicito.Application.Candidatures;
using Sollicito.Application.Contacts;
using Sollicito.Application.Offres;
using Sollicito.Application.Relances;
using Sollicito.Infrastructure;
using Sollicito.Infrastructure.IA;
using Sollicito.Infrastructure.IA.EnLigne;
using Sollicito.Infrastructure.Persistance;

namespace Sollicito.Api;

/// <summary>
/// La Web API locale (ADR-0001, D2 et D9 ; ADR-0003) : elle n'écoute que sur 127.0.0.1, exige le jeton du
/// lancement sur chaque route et refuse elle-même les en-têtes <c>Host</c> et les origines inattendus. Aucune
/// politique CORS ne l'ouvre à une autre origine : CORS assouplit la règle de même origine, il ne protège pas
/// le serveur. La fenêtre hôte (src/Sollicito.Fenetre) la construit par <see cref="ConstruirePourLaFenetre"/>,
/// puis lit dans ses services l'adresse d'écoute et le jeton à remettre à l'interface.
/// </summary>
public static class ApiLocale
{
    /// <summary>
    /// La borne du corps d'une requête, faute d'une borne propre à sa route : 256 Kio, au-delà des plus longues saisies
    /// que l'interface envoie hors d'un long texte, ses champs s'arrêtant à 10 000 caractères (#98, point 3). Les routes
    /// qui lisent un long texte, ou qui veulent moins, posent la leur.
    /// </summary>
    public const long BorneDuCorpsParDefaut = 256 * 1024;

    /// <summary>
    /// Construit l'API seule, prête à démarrer, sans les fichiers de l'interface. Sa base vit dans le dossier de
    /// données de l'utilisateur (<see cref="DossierDeDonnees"/>), développement compris.
    /// </summary>
    public static WebApplication Construire(string[] args) =>
        Construire(new WebApplicationOptions { Args = args }, DossierDeDonnees.DeLUtilisateur(), ajuster: null);

    /// <summary>
    /// Construit l'API de la fenêtre hôte, qui sert aussi les fichiers de l'interface. L'environnement de production
    /// est imposé, quelles que soient les variables d'environnement, car la page d'exception du développement
    /// afficherait les en-têtes d'une requête, jeton compris. La ligne de commande de l'exe ne lui est pas transmise,
    /// et aucun fichier de configuration n'est lu, ni à côté de l'exe ni dans le dossier courant. Les variables
    /// d'environnement gardent leur effet ordinaire sur le reste (journaux, limites de Kestrel) : seul un programme
    /// du même compte Windows peut les poser.
    /// </summary>
    /// <param name="fichiersDeLInterface">Les fichiers de l'interface React construite (index.html, assets).</param>
    /// <param name="dossierDeDonnees">Le dossier de données de l'utilisateur, déjà créé : la racine du contenu et le dossier de la base.</param>
    /// <param name="etapesDeLaRestauration">Ce qui voit passer les étapes d'une restauration : la version de test seule en donne (#28).</param>
    /// <param name="faussesReponsesDeLIA">
    /// Ce qui répond à la place des fournisseurs d'IA en ligne, sans jamais toucher le réseau : la version de test seule en
    /// donne (#48). Sans lui, le transport de production sert, vers les adresses fixées dans le code.
    /// </param>
    /// <param name="etapesDeLExport">Ce qui voit passer les étapes d'un export : la version de test seule en donne (#118).</param>
    /// <param name="avisDesRelances">Ce qui affiche la notification d'une relance échue : la fenêtre (#31) ; sans lui, rien.</param>
    /// <param name="departDuRappel">Le dernier jour traité au départ du rappel : la version de test seule en donne (#31).</param>
    public static WebApplication ConstruirePourLaFenetre(
        IFileProvider fichiersDeLInterface,
        string dossierDeDonnees,
        IEtapesDeLaRestauration? etapesDeLaRestauration = null,
        Func<HttpMessageHandler>? faussesReponsesDeLIA = null,
        IEtapesDeLExport? etapesDeLExport = null,
        IAvisDesRelances? avisDesRelances = null,
        DepartDuRappel? departDuRappel = null)
    {
        ArgumentNullException.ThrowIfNull(fichiersDeLInterface);
        ArgumentException.ThrowIfNullOrEmpty(dossierDeDonnees);

        return Construire(
            new WebApplicationOptions
            {
                // Aucun fichier de configuration à surveiller : sans ce réglage, la racine du contenu, donc tout le
                // dossier de données et le profil du navigateur, resterait observée pendant toute la session.
                Args = ["--hostBuilder:reloadConfigOnChange=false"],
                EnvironmentName = Environments.Production,
                ContentRootPath = dossierDeDonnees,
            },
            dossierDeDonnees,
            builder =>
            {
                // appsettings.json et ses variantes : un fichier déposé à côté de l'exe, par exemple par un
                // téléchargement dans le même dossier, ne doit rien régler.
                foreach (var source in builder.Configuration.Sources.OfType<FileConfigurationSource>().ToArray())
                {
                    builder.Configuration.Sources.Remove(source);
                }

                builder.Services.AddSingleton(new FichiersDeLInterface(fichiersDeLInterface));
                if (etapesDeLaRestauration is not null)
                {
                    builder.Services.AddSingleton(etapesDeLaRestauration);
                }

                if (faussesReponsesDeLIA is not null)
                {
                    builder.Services.AddSingleton(_ => new TransportDeLIA(faussesReponsesDeLIA));
                }

                if (etapesDeLExport is not null)
                {
                    builder.Services.AddSingleton(etapesDeLExport);
                }

                if (avisDesRelances is not null)
                {
                    builder.Services.AddSingleton(avisDesRelances);
                }

                if (departDuRappel is not null)
                {
                    builder.Services.AddSingleton(departDuRappel);
                }
            });
    }

    private static WebApplication Construire(WebApplicationOptions options, string dossierDeDonnees, Action<WebApplicationBuilder>? ajuster)
    {
        var builder = WebApplication.CreateBuilder(options);
        ajuster?.Invoke(builder);

        // 127.0.0.1 et un port libre choisi au lancement, jamais une interface réseau. L'écoute ne se règle que
        // dans le code : la section Kestrel de la configuration est ignorée, et rien ne la relit à chaud.
        // ControleDeLEcoute refuse le reste.
        builder.WebHost.ConfigureKestrel(kestrel =>
        {
            kestrel.Configure(new ConfigurationBuilder().Build(), reloadOnChange: false);
            kestrel.Listen(IPAddress.Loopback, 0);
            kestrel.Limits.MaxRequestBodySize = BorneDuCorpsParDefaut;
        });
        ReglesDesJournaux.Appliquer(builder.Logging);
        // Ni « Content root path » ni « Hosting environment » : le premier écrit un chemin du profil Windows, donc le
        // nom du compte. « Now listening on », qui vient du serveur web, reste écrit.
        builder.Services.Configure<ConsoleLifetimeOptions>(options => options.SuppressStatusMessages = true);

        builder.Services.AddSingleton<JetonDeLancement>();
        builder.Services.AddSingleton<AdresseDEcoute>();
        builder.Services.AddHostedService<ControleDeLEcoute>();
        builder.Services.AddOpenApi();

        // La base, créée ou mise à jour au lancement, après les contrôles de l'écoute et avant que Kestrel n'écoute.
        builder.Services.AjouterLaBase(new DossierDeLaBase(dossierDeDonnees));
        builder.Services.AddHostedService<PreparationDeLaBase>();
        builder.Services.AddSingleton(TimeProvider.System);
        // Les copies du jour (#26), une fois la base prête : leur dossier se lit dans celui de la base, au premier usage.
        // Enregistrées après la préparation de la base, elles s'arrêtent avant elle : la copie de la fermeture se fait
        // sous le verrou du dossier.
        builder.Services.AddSingleton<SauvegardesDeLaBase>();
        builder.Services.AddHostedService<SauvegardesAutomatiques>();
        // La restauration d'une copie (#28), que seule la fenêtre hôte demande, et la porte de la base qu'elle ferme : les
        // routes et les brouillons y passent. Les étapes ne servent qu'aux tests et à la version de test de la fenêtre.
        builder.Services.AddSingleton<PorteDeLaBase>();
        builder.Services.AddSingleton<RestaurationDeLaBase>();
        builder.Services.TryAddSingleton<IEtapesDeLaRestauration>(AucuneEtape.Instance);
        builder.Services.AddScoped<EnregistrementDesCandidatures>();
        builder.Services.AddScoped<SuiviDesCandidatures>();
        builder.Services.AddScoped<ModificationDesCandidatures>();
        // L'import du suivi de career-ops (#64, ADR-0022).
        builder.Services.AddScoped<ImportDuSuiviCareerOps>();
        // Les relances et les contacts (#14) ; le délai par défaut se lit dans les réglages, et le brouillon ne s'ouvre
        // que par la fenêtre hôte, qui le prépare par BrouillonsDesRelances (ADR-0011).
        builder.Services.AddScoped<ContactsDesEntreprises>();
        builder.Services.AddScoped<RelancesDesCandidatures>();
        builder.Services.AddSingleton<ReglageDesRelances>();
        builder.Services.AddSingleton<BrouillonsDesRelances>();
        // Le premier jet de l'IA (#47, ADR-0019) et le texte relu, gardé en mémoire pour la fenêtre hôte.
        builder.Services.AddSingleton<BrouillonsRelus>();
        builder.Services.AddSingleton<PremiersJetsDesRelances>();
        // Le rappel des relances échues (#31, ADR-0023) : une notification au plus par jour, que la fenêtre affiche.
        builder.Services.TryAddSingleton<IAvisDesRelances>(AucunAvis.Instance);
        builder.Services.TryAddSingleton(DepartDuRappel.AuLancement);
        builder.Services.AddSingleton<RappelDesRelances>();
        builder.Services.AddHostedService<RappelsAutomatiques>();
        // Les offres collées (#36) et importées d'un fichier CSV (#40) : les deux connecteurs, le cœur qui dédoublonne et
        // enregistre, son témoin dans le journal, et leurs fiches.
        builder.Services.AddSingleton<ConnecteurDuTexteColle>();
        builder.Services.AddSingleton<ConnecteurDuFichierCsv>();
        builder.Services.AddSingleton<ITemoinDeLImport, JournalDeLImport>();
        builder.Services.AddScoped<IImportDesOffres, ImportDesOffres>();
        builder.Services.AddScoped<OffresEnregistrees>();
        // L'IA facultative (#43, ADR-0016) : le fournisseur choisi, dans les réglages, et sa clé, chiffrée à part. La garde
        // de la clé prend le dossier de la base des services, celui d'un test compris, et ne construit Data Protection
        // qu'au premier usage : rien ne s'écrit au lancement.
        builder.Services.AddSingleton<GardeDeLaCle>();
        builder.Services.AddSingleton<ISourceDeLaCle>(services => services.GetRequiredService<GardeDeLaCle>());
        builder.Services.AddSingleton<ReglageDeLIA>();
        // Les fournisseurs en ligne (#48, ADR-0017) : leurs adresses sont fixées dans leur code, et le transport ne se règle
        // que dans le code, jamais par la configuration ; seul le proxy du système s'y applique. La fenêtre de la version de
        // test, et les tests, le remplacent par un faux, qui ne touche jamais le réseau. Une demande à la fois, pour tous
        // les fournisseurs.
        builder.Services.TryAddSingleton(_ => new TransportDeLIA());
        builder.Services.AddSingleton<PorteDesDemandes>();
        builder.Services.AddSingleton<ClaudeEnLigne>();
        builder.Services.AddSingleton<OpenAIEnLigne>();
        // L'extraction d'une offre collée (#46, ADR-0018) : sur un clic, par le port ; elle ne touche pas la base.
        builder.Services.AddSingleton<ExtractionDesOffres>();
        // L'export de toutes les données (#49, ADR-0020), que seule la fenêtre hôte demande, dans le fichier choisi dans son
        // dialogue : aucune route ne le sert. Les étapes ne servent qu'aux tests.
        builder.Services.AddSingleton<ExportDesDonnees>();
        builder.Services.TryAddSingleton<IEtapesDeLExport>(AucuneEtapeDExport.Instance);

        // Les statuts s'écrivent en toutes lettres. Un champ inconnu du corps rend la requête illisible plutôt que
        // d'être ignoré : le statut, par exemple, ne vient jamais de l'interface. Un champ répété aussi (#36) : sans
        // ce réglage, le dernier l'emporterait, et le corps strict se contournerait.
        builder.Services.ConfigureHttpJsonOptions(json =>
        {
            json.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
            json.SerializerOptions.UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow;
            json.SerializerOptions.AllowDuplicateProperties = false;
            // Un nombre s'écrit en nombre, comme le délai d'une relance (#14) : les réglages du web liraient aussi "7".
            json.SerializerOptions.NumberHandling = JsonNumberHandling.Strict;
        });
        // Un corps illisible lève une exception dans tous les environnements, et ErreursInattendues y répond.
        builder.Services.Configure<RouteHandlerOptions>(routes => routes.ThrowOnBadRequest = true);

        var app = builder.Build();

        // Aucune exception ne remonte au-delà : en développement, la page d'exception d'ASP.NET Core, placée avant
        // tout le reste, afficherait les en-têtes de la requête, jeton compris.
        app.UseMiddleware<ErreursInattendues>();
        // Chaque réponse, refus compris, porte la politique de sécurité du contenu et les autres en-têtes de sécurité.
        app.UseMiddleware<EnTetesDeSecurite>();
        // Ordre des refus : Host (400) pour toute requête, puis jeton (401) et Origin (403) pour l'API.
        app.UseMiddleware<ControleDeLHote>();
        // Les fichiers de l'interface, servis sans jeton : seul leur Host est contrôlé (ADR-0003, « Règles d'accès »).
        FichiersDeLInterface.Servir(app);
        app.UseMiddleware<ControleDuJeton>();
        app.UseMiddleware<ControleDeLOrigine>();
        // Le routage ne vient qu'après les contrôles : une requête refusée n'est jamais routée (OrdreDesControlesTests).
        app.UseRouting();
        // Après le routage : la porte de la base lit la marque de la route, et refuse (503) pendant une restauration (#28).
        app.UseMiddleware<PorteDesRequetes>();

        app.MapOpenApi("/api/openapi/{documentName}.json").SansLaBase();
        app.MapGet("/api/etat", () => TypedResults.Ok(EtatDeLApplication.Pret))
            .WithName("EtatDeLApplication")
            .WithSummary("État de l'application")
            .SansLaBase();
        RoutesDesCandidatures.Declarer(app);
        RoutesDesSauvegardes.Declarer(app);
        RoutesDesContacts.Declarer(app);
        RoutesDesRelances.Declarer(app);
        RoutesDesOffres.Declarer(app);
        RoutesDeLImport.Declarer(app);
        RoutesDeLImportDuSuivi.Declarer(app);
        RoutesDeLExtraction.Declarer(app);
        RoutesDeLIA.Declarer(app);

        return app;
    }
}
