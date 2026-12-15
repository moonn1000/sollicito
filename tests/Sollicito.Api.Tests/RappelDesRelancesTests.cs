using System.Collections.Concurrent;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Sollicito.Api.Relances;
using Sollicito.Api.Sauvegardes;
using Sollicito.Api.Tests.Outils;
using Sollicito.Infrastructure.Persistance;
using static Sollicito.Api.Tests.Outils.AppelsDesRelances;
using static Sollicito.Api.Tests.Outils.AppelsDesSauvegardes;

namespace Sollicito.Api.Tests;

/// <summary>
/// Le rappel des relances échues (#31, ADR-0023) : rien au lancement ; au changement de jour, Sollicito ouvert, une
/// notification au plus, avec le nombre de relances échues ; un seul état, le dernier jour traité, qui n'avance qu'après une
/// lecture réussie. L'horloge de test fait partir la minuterie, ou sauter l'heure murale, sans attendre. Données fictives.
/// </summary>
public sealed class RappelDesRelancesTests : IDisposable
{
    // Le 18/11/2026 à 23:58 à Bruxelles : minuit tombe deux vérifications plus tard.
    private static readonly DateTimeOffset AvantMinuit = new(2026, 11, 18, 22, 58, 0, TimeSpan.Zero);

    private static readonly DateOnly Le18 = new(2026, 11, 18);

    private static readonly DateOnly Le19 = new(2026, 11, 19);

    private readonly string _dossier = Directory.CreateTempSubdirectory("sollicito-tests-").FullName;

    private readonly AvisNotes _avis = new();

    [Fact]
    public async Task Rien_ne_part_au_lancement_meme_avec_des_relances_echues()
    {
        var horloge = new HorlogeAMinuterie(HorlogeDeTest.Reference);
        await using var api = await LancerAsync(horloge);
        await UneRelanceEchueAsync(api, "Lumière Verte SA");
        var rappel = await RappelPartiAsync(api);

        await UneVerificationAsync(horloge, rappel);

        Assert.Equal(Le18, rappel.DernierJourTraite);
        Assert.Empty(_avis.Nombres);
    }

    [Fact]
    public async Task Au_changement_de_jour_une_seule_notification_donne_le_nombre_de_relances_echues()
    {
        var horloge = new HorlogeAMinuterie(AvantMinuit);
        await using var api = await LancerAsync(horloge);
        await UneRelanceEchueAsync(api, "Lumière Verte SA");
        await UneRelanceEchueAsync(api, "Brasserie Lune Rousse");
        var rappel = await RappelPartiAsync(api);

        await JusquAuJourAsync(horloge, rappel, Le19);
        await UneVerificationAsync(horloge, rappel);
        await UneVerificationAsync(horloge, rappel);

        Assert.Equal([2], _avis.Nombres);
        Assert.Equal(Le19, rappel.DernierJourTraite);
    }

    [Fact]
    public async Task Sans_relance_echue_rien_ne_part_et_le_jour_est_traite()
    {
        var horloge = new HorlogeAMinuterie(AvantMinuit);
        await using var api = await LancerAsync(horloge);
        var rappel = await RappelPartiAsync(api);

        await JusquAuJourAsync(horloge, rappel, Le19);

        Assert.Empty(_avis.Nombres);
    }

    [Fact]
    public async Task Coupee_dans_les_reglages_rien_ne_part_et_le_jour_est_traite()
    {
        Directory.CreateDirectory(_dossier);
        await File.WriteAllTextAsync(new DossierDeLaBase(_dossier).FichierDesReglages, """{ "notificationsDesRelances": false }""", TestContext.Current.CancellationToken);
        var horloge = new HorlogeAMinuterie(AvantMinuit);
        await using var api = await LancerAsync(horloge);
        await UneRelanceEchueAsync(api, "Lumière Verte SA");
        var rappel = await RappelPartiAsync(api);

        await JusquAuJourAsync(horloge, rappel, Le19);

        Assert.Empty(_avis.Nombres);
    }

    [Fact]
    public async Task Porte_de_la_base_fermee_le_jour_reste_a_traiter_et_la_verification_suivante_previent()
    {
        var horloge = new HorlogeAMinuterie(AvantMinuit);
        await using var api = await LancerAsync(horloge);
        await UneRelanceEchueAsync(api, "Lumière Verte SA");
        var rappel = await RappelPartiAsync(api);
        var porte = api.Services.GetRequiredService<PorteDeLaBase>();
        Assert.True(await porte.FermerAsync(TimeSpan.FromSeconds(10), TimeProvider.System, TestContext.Current.CancellationToken));

        for (var tour = 0; tour < 4; tour++)
        {
            await UneVerificationAsync(horloge, rappel);
        }

        Assert.Equal(Le18, rappel.DernierJourTraite);
        Assert.Empty(_avis.Nombres);

        porte.Ouvrir();
        await UneVerificationAsync(horloge, rappel);

        Assert.Equal([1], _avis.Nombres);
        Assert.Equal(Le19, rappel.DernierJourTraite);
    }

    [Fact]
    public async Task Une_erreur_est_notee_l_hote_continue_et_la_verification_suivante_previent()
    {
        _avis.LeverUneFois = true;
        var capture = new CaptureDesJournaux();
        var horloge = new HorlogeAMinuterie(AvantMinuit);
        await using var api = await LancerAsync(horloge, capture);
        await UneRelanceEchueAsync(api, "Lumière Verte SA");
        var rappel = await RappelPartiAsync(api);

        await JusquAuJourAsync(horloge, rappel, Le19);

        // La première vérification du 19 a levé : l'état est resté, la suivante a prévenu, et l'API répond toujours.
        Assert.Equal([1], _avis.Nombres);
        Assert.Equal(1, _avis.Levees);
        // Notée par son type, sans donnée.
        Assert.Single(capture.Entrees, entree => entree.Contains("Rappel des relances interrompu (InvalidOperationException)", StringComparison.Ordinal));
        Assert.Equal(7, (await api.ReglageDesRelancesAsync())["delaiParDefaut"]!.GetValue<int>());
    }

    [Fact]
    public async Task Apres_plusieurs_jours_de_veille_une_seule_notification_part_au_reveil()
    {
        var horloge = new HorlogeAMinuterie(HorlogeDeTest.Reference);
        await using var api = await LancerAsync(horloge);
        await UneRelanceEchueAsync(api, "Lumière Verte SA");
        var rappel = await RappelPartiAsync(api);

        horloge.Sauter(TimeSpan.FromDays(3));
        await UneVerificationAsync(horloge, rappel);
        await UneVerificationAsync(horloge, rappel);

        Assert.Equal([1], _avis.Nombres);
        Assert.Equal(new DateOnly(2026, 11, 21), rappel.DernierJourTraite);
    }

    [Fact]
    public async Task Une_horloge_reculee_ne_previent_jamais_deux_fois_le_meme_jour()
    {
        var horloge = new HorlogeAMinuterie(AvantMinuit);
        await using var api = await LancerAsync(horloge);
        await UneRelanceEchueAsync(api, "Lumière Verte SA");
        var rappel = await RappelPartiAsync(api);
        await JusquAuJourAsync(horloge, rappel, Le19);
        Assert.Equal([1], _avis.Nombres);

        horloge.Sauter(TimeSpan.FromDays(-1));
        await UneVerificationAsync(horloge, rappel);
        horloge.Sauter(TimeSpan.FromDays(1));
        await UneVerificationAsync(horloge, rappel);

        Assert.Equal([1], _avis.Nombres);
        Assert.Equal(Le19, rappel.DernierJourTraite);
    }

    [Fact]
    public async Task Trois_jours_ouverts_donnent_une_notification_par_jour()
    {
        var horloge = new HorlogeAMinuterie(HorlogeDeTest.Reference);
        await using var api = await LancerAsync(horloge);
        await UneRelanceEchueAsync(api, "Lumière Verte SA");
        var rappel = await RappelPartiAsync(api);

        // Heure par heure : chaque pas fait partir la minuterie, et attend une vérification.
        for (var heure = 0; heure < 72; heure++)
        {
            var avant = rappel.Verifications;
            horloge.Avancer(TimeSpan.FromHours(1));
            await AttendreAsync(() => rappel.Verifications > avant);
        }

        Assert.Equal([1, 1, 1], _avis.Nombres);
        Assert.Equal(new DateOnly(2026, 11, 21), rappel.DernierJourTraite);
    }

    [Fact]
    public void Le_corps_de_la_notification_ne_donne_qu_un_nombre()
    {
        Assert.Equal("Relances à faire", TextesDuRappel.Titre);
        Assert.Equal("Sollicito", TextesDuRappel.Infobulle);
        Assert.Equal("Une relance est échue. Retrouvez-la dans le tableau de bord de Sollicito.", TextesDuRappel.Corps(1));
        Assert.Equal("3 relances sont échues. Retrouvez-les dans le tableau de bord de Sollicito.", TextesDuRappel.Corps(3));
        Assert.Throws<ArgumentOutOfRangeException>(() => TextesDuRappel.Corps(0));
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dossier, recursive: true);
        }
        catch (IOException)
        {
            // Le dossier temporaire reste : le système le videra.
        }
    }

    private Task<ApiLancee> LancerAsync(HorlogeAMinuterie horloge, CaptureDesJournaux? capture = null) =>
        LancerSurAsync(_dossier, horloge, builder =>
        {
            builder.ConfigureTestServices(services => services.AddSingleton<IAvisDesRelances>(_avis));
            if (capture is not null)
            {
                builder.ConfigureLogging(journaux => journaux.AddProvider(capture));
            }
        });

    private static async Task UneRelanceEchueAsync(ApiLancee api, string entreprise)
    {
        // Envoyée le 10/11, sept jours de délai : échue depuis le 17/11.
        var candidature = AppelsDuSuivi.IdDe(await api.EnregistrerAvecSuccesAsync(entreprise, "Comptable", "2026-11-10T09:00"));
        await api.PlanifierAvecSuccesAsync(candidature);
    }

    private static async Task<RappelDesRelances> RappelPartiAsync(ApiLancee api)
    {
        var rappel = api.Services.GetRequiredService<RappelDesRelances>();
        await AttendreAsync(() => rappel.DernierJourTraite is not null);
        return rappel;
    }

    // Fait partir la minuterie du rappel, minute par minute, jusqu'à une vérification menée à sa fin.
    private static async Task UneVerificationAsync(HorlogeAMinuterie horloge, RappelDesRelances rappel)
    {
        var avant = rappel.Verifications;
        for (var essai = 0; rappel.Verifications == avant; essai++)
        {
            Assert.True(essai < 200, "Aucune vérification n'est venue.");
            horloge.Avancer(RappelDesRelances.PeriodeDesVerifications);
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }
    }

    private static async Task JusquAuJourAsync(HorlogeAMinuterie horloge, RappelDesRelances rappel, DateOnly jour)
    {
        for (var tour = 0; rappel.DernierJourTraite != jour; tour++)
        {
            Assert.True(tour < 20, $"Le {jour} n'a pas été traité.");
            await UneVerificationAsync(horloge, rappel);
        }
    }

    private static async Task AttendreAsync(Func<bool> condition)
    {
        var debut = DateTime.UtcNow;
        while (!condition())
        {
            Assert.True(DateTime.UtcNow - debut < TimeSpan.FromSeconds(40), "La condition attendue n'est pas venue.");
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }
    }

    private sealed class AvisNotes : IAvisDesRelances
    {
        private readonly ConcurrentQueue<int> _nombres = new();
        private int _levees;

        public bool LeverUneFois { get; set; }

        public int[] Nombres => [.. _nombres];

        public int Levees => Volatile.Read(ref _levees);

        public void Prevenir(int echues)
        {
            if (LeverUneFois && Interlocked.CompareExchange(ref _levees, 1, 0) == 0)
            {
                throw new InvalidOperationException("Avis en panne, pour l'essai.");
            }

            _nombres.Enqueue(echues);
        }
    }
}
