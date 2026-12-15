using System.Text.Json.Nodes;
using Sollicito.Application.Sauvegardes;

namespace Sollicito.Application.Tests;

/// <summary>
/// La notification d'une relance échue, quatrième réglage (#31, ADR-0023) : absente, elle est activée ; mal écrite, elle
/// est activée aussi, en le disant, sans toucher aux autres réglages ; l'écrire garde le reste du fichier.
/// </summary>
public sealed class ReglageDesNotificationsTests
{
    [Fact]
    public void Sans_choix_enregistre_la_notification_est_activee()
    {
        var lecture = ReglagesDeLApplication.Lire("""{ "delaiDesRelances": 10 }""");

        Assert.True(lecture.NotificationsLisibles);
        Assert.Null(lecture.Reglages.NotificationsDesRelances);
        Assert.True(lecture.Reglages.NotificationsDesRelancesEnVigueur);
        Assert.True(ReglagesDeLApplication.ParDefaut.NotificationsDesRelancesEnVigueur);
    }

    [Theory]
    [InlineData("true", true)]
    [InlineData("false", false)]
    public void Un_choix_enregistre_se_relit(string valeur, bool attendu)
    {
        var lecture = ReglagesDeLApplication.Lire($$"""{ "notificationsDesRelances": {{valeur}} }""");

        Assert.True(lecture.NotificationsLisibles);
        Assert.Equal(attendu, lecture.Reglages.NotificationsDesRelancesEnVigueur);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("1")]
    [InlineData("\"false\"")]
    [InlineData("[false]")]
    [InlineData("{}")]
    public void Un_choix_illisible_vaut_activee_en_le_disant_sans_toucher_aux_autres(string valeur)
    {
        var lecture = ReglagesDeLApplication.Lire($$"""{ "delaiDesRelances": 12, "notificationsDesRelances": {{valeur}} }""");

        Assert.False(lecture.NotificationsLisibles);
        Assert.True(lecture.Reglages.NotificationsDesRelancesEnVigueur);
        Assert.True(lecture.DelaiLisible);
        Assert.True(lecture.FichierLisible);
        Assert.Equal(12, lecture.Reglages.DelaiDesRelances);
    }

    [Fact]
    public void Un_fichier_illisible_en_entier_rend_la_notification_illisible_et_activee()
    {
        var lecture = ReglagesDeLApplication.Lire("{ pas du json");

        Assert.False(lecture.NotificationsLisibles);
        Assert.True(lecture.Reglages.NotificationsDesRelancesEnVigueur);
    }

    [Fact]
    public void L_ecrire_garde_les_autres_reglages_du_fichier()
    {
        var texte = ReglagesDeLApplication.AvecLesNotificationsDesRelances(
            """{ "delaiDesRelances": 9, "inconnu": "garde", "notificationsDesRelances": true }""",
            activee: false);

        var relu = JsonNode.Parse(texte)!.AsObject();
        Assert.Equal(9, relu["delaiDesRelances"]!.GetValue<int>());
        Assert.Equal("garde", relu["inconnu"]!.GetValue<string>());
        Assert.False(relu["notificationsDesRelances"]!.GetValue<bool>());
        Assert.False(ReglagesDeLApplication.Lire(texte).Reglages.NotificationsDesRelancesEnVigueur);
    }
}
