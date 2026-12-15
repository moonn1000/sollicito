using Sollicito.Api.Relances;

namespace Sollicito.Fenetre;

/// <summary>
/// Ce qui affiche la notification d'une relance échue (#31, ADR-0023) pour la fenêtre : créé avant l'API, qui le reçoit,
/// rattaché à la fenêtre une fois celle-ci construite, retiré à la fermeture, et aussi sur l'erreur inattendue qui ferme
/// Sollicito, sans quoi Windows garderait une icône fantôme.
/// </summary>
internal interface IAvisDeLaFenetre : IAvisDesRelances
{
    /// <summary>Rattache l'avis à la fenêtre, dont le fil l'affiche, et que le clic ramène au premier plan.</summary>
    void Attacher(Form fenetre);

    /// <summary>Retire l'icône de la zone de notification ; tout avis suivant est ignoré.</summary>
    void Retirer();
}

/// <summary>
/// La notification de Windows d'une relance échue, par une icône de la zone de notification (<see cref="NotifyIcon"/> de
/// WinForms, sans paquet) : l'icône paraît à la première notification et reste jusqu'à la fermeture, pour qu'un clic depuis
/// le centre de notifications ramène la fenêtre. Un clic sur la notification ou sur l'icône ramène la fenêtre au premier
/// plan, restaurée si elle était réduite, sans changer d'écran. Le texte ne porte qu'un nombre (<see cref="TextesDuRappel"/>).
/// Tout se fait sur le fil de la fenêtre.
/// </summary>
internal sealed class AvisParLaZoneDeNotification : IAvisDeLaFenetre
{
    // Le temps d'affichage demandé ; Windows 10 et 11 l'ignorent et suivent leurs propres réglages.
    private const int DureeDAffichage = 10_000;

    private Form? _fenetre;
    private NotifyIcon? _icone;
    private volatile bool _retire;

    /// <summary>Vrai une fois l'icône créée, à la première notification.</summary>
    public bool IconeCreee => _icone is not null;

    public void Attacher(Form fenetre)
    {
        ArgumentNullException.ThrowIfNull(fenetre);
        _fenetre = fenetre;
    }

    // Appelé hors du fil de la fenêtre, par le rappel de l'API : passe par le fil de la fenêtre, sans jamais lever.
    public void Prevenir(int echues)
    {
        if (_retire || _fenetre is not { IsDisposed: false, IsHandleCreated: true } fenetre)
        {
            return;
        }

        var corps = TextesDuRappel.Corps(echues);
        try
        {
            fenetre.BeginInvoke(() => Afficher(fenetre, corps));
        }
        catch (InvalidOperationException)
        {
            // La fenêtre se ferme : rien ne s'affiche.
        }
    }

    public void Retirer()
    {
        _retire = true;
        if (_icone is { } icone)
        {
            _icone = null;
            icone.Visible = false;
            icone.Dispose();
        }
    }

    private void Afficher(Form fenetre, string corps)
    {
        if (_retire || fenetre.IsDisposed)
        {
            return;
        }

        if (_icone is null)
        {
            var icone = new NotifyIcon { Icon = fenetre.Icon, Text = TextesDuRappel.Infobulle };
            // Le clic gauche seul : le clic droit n'ouvre rien, et ne ramène pas la fenêtre.
            icone.MouseClick += (_, evenement) =>
            {
                if (evenement.Button == MouseButtons.Left)
                {
                    Ramener(fenetre);
                }
            };
            icone.BalloonTipClicked += (_, _) => Ramener(fenetre);
            icone.Visible = true;
            _icone = icone;
        }

        _icone.ShowBalloonTip(DureeDAffichage, TextesDuRappel.Titre, corps, ToolTipIcon.None);
    }

    private static void Ramener(Form fenetre)
    {
        if (fenetre.IsDisposed)
        {
            return;
        }

        if (fenetre.WindowState == FormWindowState.Minimized)
        {
            fenetre.WindowState = FormWindowState.Normal;
        }

        fenetre.Activate();
    }
}
