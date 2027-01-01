using System.Runtime.InteropServices;
using System.Security;
using Microsoft.Win32;

namespace Sollicito.Fenetre;

/// <summary>
/// Ce que Windows dessine autour de l'interface (#190) : l'icône de Sollicito, et une barre de titre qui suit le thème
/// des applications de Windows, le même que la page suit par <c>prefers-color-scheme</c>.
/// </summary>
internal static class HabillageDeLaFenetre
{
    // DWMWA_USE_IMMERSIVE_DARK_MODE, documenté depuis Windows 11 (build 22000).
    private const int AttributDeLaBarreSombre = 20;
    // WM_SETTINGCHANGE, que Windows envoie avec « ImmersiveColorSet » quand le thème change.
    private const int MessageDeChangementDeReglage = 0x001A;
    private const string Personnalisation = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    /// <summary>L'icône embarquée, avec toutes ses tailles ; <c>null</c> si elle manque : la fenêtre s'ouvre sans elle.</summary>
    public static Icon? Icone()
    {
        using var flux = typeof(HabillageDeLaFenetre).Assembly.GetManifestResourceStream("Sollicito.ico");
        return flux is null ? null : new Icon(flux);
    }

    /// <summary>
    /// Vrai si la barre de titre doit être sombre : Windows note 0 quand les applications sont en thème sombre. Sans
    /// valeur, le thème est clair ; en contraste élevé, Windows impose ses couleurs.
    /// </summary>
    public static bool BarreSombre(object? applicationsEnThemeClair, bool contrasteEleve) =>
        !contrasteEleve && applicationsEnThemeClair is 0;

    /// <summary>Vrai si ce message annonce un changement de thème.</summary>
    public static bool AnnonceUnChangementDeTheme(int message, nint parametre) =>
        message == MessageDeChangementDeReglage && Marshal.PtrToStringUni(parametre) == "ImmersiveColorSet";

    /// <summary>Accorde la barre de titre de cette fenêtre au thème en cours.</summary>
    public static void AccorderLaBarreDeTitre(nint fenetre)
    {
        object? applicationsEnThemeClair;
        try
        {
            applicationsEnThemeClair = Registry.GetValue(Personnalisation, "AppsUseLightTheme", null);
        }
        catch (Exception erreur) when (erreur is IOException or UnauthorizedAccessException or SecurityException)
        {
            // Thème illisible : la barre reste telle qu'elle est.
            return;
        }

        var sombre = BarreSombre(applicationsEnThemeClair, SystemInformation.HighContrast) ? 1 : 0;
        // Un Windows qui ne connaît pas l'attribut rend une erreur, ignorée : la barre reste claire.
        _ = DwmSetWindowAttribute(fenetre, AttributDeLaBarreSombre, ref sombre, sizeof(int));
    }

    [DllImport("dwmapi.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int DwmSetWindowAttribute(nint fenetre, int attribut, ref int valeur, int taille);
}
