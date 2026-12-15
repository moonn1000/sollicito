using System.Net;
using System.Text.Json.Nodes;
using Sollicito.Api.Relances;
using Sollicito.Api.Tests.Outils;
using Sollicito.Infrastructure.Persistance;
using static Sollicito.Api.Tests.Outils.AppelsDesRelances;
using static Sollicito.Api.Tests.Outils.AppelsDesSauvegardes;

namespace Sollicito.Api.Tests;

/// <summary>
/// La notification d'une relance échue, quatrième réglage (#31, ADR-0023) : activée d'usine, coupée ou réactivée par sa
/// route, gardée dans reglages.json avec les autres réglages ; refusée sans son champ, ou sur un fichier illisible en entier.
/// </summary>
public sealed class ReglageDeLaNotificationTests : IDisposable
{
    private readonly string _dossier = Directory.CreateTempSubdirectory("sollicito-tests-").FullName;

    private DossierDeLaBase DossierDeLaBase => new(_dossier);

    [Fact]
    public async Task Sans_reglage_la_notification_est_activee()
    {
        await using var api = await LancerSurAsync(_dossier, new HorlogeDeTest());

        var reglage = await api.ReglageDesRelancesAsync();

        Assert.True(reglage["notificationsActivees"]!.GetValue<bool>());
        Assert.True(reglage["notificationsLisibles"]!.GetValue<bool>());
    }

    [Fact]
    public async Task La_couper_puis_la_reactiver_s_ecrit_hors_de_la_base_sans_toucher_au_delai()
    {
        Directory.CreateDirectory(_dossier);
        await File.WriteAllTextAsync(DossierDeLaBase.FichierDesReglages, """{ "delaiDesRelances": 9 }""", TestContext.Current.CancellationToken);
        await using var api = await LancerSurAsync(_dossier, new HorlogeDeTest());

        using (var coupee = await api.ChangerLaNotificationAsync(false))
        {
            Assert.Equal(HttpStatusCode.OK, coupee.StatusCode);
            Assert.Equal(
                """{"delaiParDefaut":9,"delaiLisible":true,"fichierLisible":true,"notificationsActivees":false,"notificationsLisibles":true}""",
                (await AppelsDesCandidatures.LireAsync(coupee)).ToJsonString());
        }

        var fichier = JsonNode.Parse(await File.ReadAllTextAsync(DossierDeLaBase.FichierDesReglages, TestContext.Current.CancellationToken))!.AsObject();
        Assert.False(fichier["notificationsDesRelances"]!.GetValue<bool>());
        Assert.Equal(9, fichier["delaiDesRelances"]!.GetValue<int>());

        using var reactivee = await api.ChangerLaNotificationAsync(true);
        Assert.Equal(HttpStatusCode.OK, reactivee.StatusCode);
        Assert.True((await api.ReglageDesRelancesAsync())["notificationsActivees"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Sans_son_champ_le_choix_est_refuse_sans_rien_ecrire()
    {
        await using var api = await LancerSurAsync(_dossier, new HorlogeDeTest());

        using var reponse = await api.ChangerLaNotificationAsync(null);

        Assert.Equal(HttpStatusCode.BadRequest, reponse.StatusCode);
        var corps = await AppelsDesCandidatures.LireAsync(reponse);
        Assert.Equal("Le réglage de la notification n'a pas changé : corrigez le champ signalé.", corps["title"]!.GetValue<string>());
        Assert.Equal("Indiquez si la notification est activée.", corps["errors"]!["activee"]![0]!.GetValue<string>());
        Assert.False(File.Exists(DossierDeLaBase.FichierDesReglages));
    }

    [Fact]
    public async Task Un_choix_illisible_vaut_activee_en_le_disant()
    {
        Directory.CreateDirectory(_dossier);
        await File.WriteAllTextAsync(DossierDeLaBase.FichierDesReglages, """{ "notificationsDesRelances": "non" }""", TestContext.Current.CancellationToken);
        await using var api = await LancerSurAsync(_dossier, new HorlogeDeTest());

        var reglage = await api.ReglageDesRelancesAsync();

        Assert.True(reglage["notificationsActivees"]!.GetValue<bool>());
        Assert.False(reglage["notificationsLisibles"]!.GetValue<bool>());
        Assert.True(reglage["delaiLisible"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Sur_un_fichier_illisible_en_entier_le_choix_ne_s_ecrit_pas()
    {
        Directory.CreateDirectory(_dossier);
        await File.WriteAllTextAsync(DossierDeLaBase.FichierDesReglages, "{ pas du json", TestContext.Current.CancellationToken);
        await using var api = await LancerSurAsync(_dossier, new HorlogeDeTest());

        using var reponse = await api.ChangerLaNotificationAsync(false);

        Assert.Equal(HttpStatusCode.Conflict, reponse.StatusCode);
        Assert.Equal(
            "Le réglage de la notification n'a pas changé : les réglages n'ont pas pu être relus. Choisissez de nouveau le "
            + "dossier des sauvegardes, qui les réécrit, puis réglez la notification.",
            (await AppelsDesCandidatures.LireAsync(reponse))["title"]!.GetValue<string>());
        Assert.Equal("{ pas du json", await File.ReadAllTextAsync(DossierDeLaBase.FichierDesReglages, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Un_fichier_des_reglages_qui_ne_s_ecrit_pas_le_dit_sans_rien_changer()
    {
        Directory.CreateDirectory(_dossier);
        var fichier = DossierDeLaBase.FichierDesReglages;
        await File.WriteAllTextAsync(fichier, """{ "delaiDesRelances": 9 }""", TestContext.Current.CancellationToken);
        await using var api = await LancerSurAsync(_dossier, new HorlogeDeTest());
        // Un fichier en lecture seule se lit, mais ne se remplace pas.
        File.SetAttributes(fichier, FileAttributes.ReadOnly);
        try
        {
            using var reponse = await api.ChangerLaNotificationAsync(false);

            Assert.Equal(HttpStatusCode.Conflict, reponse.StatusCode);
            Assert.Equal(
                "Le réglage de la notification n'a pas changé : Sollicito n'a pas pu écrire ses réglages.",
                (await AppelsDesCandidatures.LireAsync(reponse))["title"]!.GetValue<string>());
            Assert.Equal("""{ "delaiDesRelances": 9 }""", await File.ReadAllTextAsync(fichier, TestContext.Current.CancellationToken));
        }
        finally
        {
            File.SetAttributes(fichier, FileAttributes.Normal);
        }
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
}
