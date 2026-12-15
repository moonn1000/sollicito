using System.Windows.Forms;

namespace Sollicito.Fenetre.Tests;

/// <summary>
/// L'avis d'une relance échue par la zone de notification (#31, ADR-0023), sans jamais l'afficher : sans fenêtre rattachée
/// ou prête, rien ne se crée ; une fois retiré, plus rien ne s'affiche. L'affichage lui-même s'essaie une seule fois, à
/// l'écran, avec la version de test.
/// </summary>
public sealed class AvisDesRelancesTests
{
    [Fact]
    public void Sans_fenetre_rattachee_rien_ne_se_cree()
    {
        var avis = new AvisParLaZoneDeNotification();

        avis.Prevenir(2);

        Assert.False(avis.IconeCreee);
    }

    [Fact]
    public void Une_fenetre_pas_encore_ouverte_ne_recoit_rien()
    {
        using var fenetre = new Form();
        var avis = new AvisParLaZoneDeNotification();
        avis.Attacher(fenetre);

        avis.Prevenir(1);

        Assert.False(fenetre.IsHandleCreated);
        Assert.False(avis.IconeCreee);
    }

    [Fact]
    public void Retire_il_ignore_tout_avis_suivant_et_se_retire_de_nouveau_sans_lever()
    {
        using var fenetre = new Form();
        var avis = new AvisParLaZoneDeNotification();
        avis.Attacher(fenetre);

        avis.Retirer();
        avis.Prevenir(3);
        avis.Retirer();

        Assert.False(avis.IconeCreee);
    }
}
