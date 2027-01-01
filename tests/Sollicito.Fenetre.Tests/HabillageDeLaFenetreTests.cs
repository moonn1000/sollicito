using System.Drawing;
using System.Runtime.InteropServices;

namespace Sollicito.Fenetre.Tests;

/// <summary>
/// L'icône et la barre de titre de la fenêtre (#190). Ce que Windows en affiche se vérifie sur la vraie fenêtre : ici, les
/// règles, et ce que l'icône embarquée contient.
/// </summary>
public sealed class HabillageDeLaFenetreTests
{
    [Theory]
    [InlineData(0, false, true)]
    [InlineData(1, false, false)]
    [InlineData(null, false, false)]
    [InlineData("0", false, false)]
    [InlineData(0, true, false)]
    public void La_barre_n_est_sombre_que_si_les_applications_le_sont_hors_contraste_eleve(
        object? applicationsEnThemeClair, bool contrasteEleve, bool attendu)
    {
        Assert.Equal(attendu, HabillageDeLaFenetre.BarreSombre(applicationsEnThemeClair, contrasteEleve));
    }

    [Theory]
    [InlineData(0x001A, "ImmersiveColorSet", true)]
    [InlineData(0x001A, "Environment", false)]
    [InlineData(0x001A, null, false)]
    [InlineData(0x000F, "ImmersiveColorSet", false)]
    public void Seul_le_message_de_changement_de_theme_est_reconnu(int message, string? nom, bool attendu)
    {
        var parametre = Marshal.StringToHGlobalUni(nom);
        try
        {
            Assert.Equal(attendu, HabillageDeLaFenetre.AnnonceUnChangementDeTheme(message, parametre));
        }
        finally
        {
            Marshal.FreeHGlobal(parametre);
        }
    }

    [Fact]
    public void L_icone_embarquee_porte_chaque_taille_que_Windows_demande()
    {
        using var flux = typeof(HabillageDeLaFenetre).Assembly.GetManifestResourceStream("Sollicito.ico");
        Assert.NotNull(flux);
        using var lecteur = new BinaryReader(flux);
        lecteur.ReadUInt16();
        Assert.Equal(1, lecteur.ReadUInt16()); // 1 : une icône
        var tailles = new int[lecteur.ReadUInt16()];
        for (var rang = 0; rang < tailles.Length; rang++)
        {
            var largeur = lecteur.ReadByte();
            tailles[rang] = largeur == 0 ? 256 : largeur;
            lecteur.ReadBytes(15);
        }

        Assert.Equal([16, 20, 24, 32, 40, 48, 64, 256], tailles);
    }

    [Fact]
    public void L_icone_de_la_fenetre_se_charge()
    {
        using var icone = HabillageDeLaFenetre.Icone();
        Assert.NotNull(icone);
        using var petite = new Icon(icone, new Size(16, 16));
        Assert.Equal(new Size(16, 16), petite.Size);
    }
}
