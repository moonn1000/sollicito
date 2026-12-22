using Sollicito.Application.Sauvegardes;
using Sollicito.Infrastructure.Persistance;
using Sollicito.Infrastructure.Sauvegardes;

namespace Sollicito.Api.Sauvegardes;

/// <summary>
/// Les copies du jour de la base (#26, ADR-0008) : une par jour d'utilisation, dans le dossier des sauvegardes, qui garde
/// les sept dernières de l'installation. La copie du jour se fait au lancement si elle manque, se refait à la fermeture,
/// et se fait le lendemain si Sollicito reste ouvert (<see cref="SauvegardesAutomatiques"/>) ; « Sauvegarder maintenant »
/// la refait aussitôt.
/// <list type="bullet">
/// <item>Le dossier choisi ne vient que du dialogue de la fenêtre hôte (<see cref="ChoisirLeDossierAsync"/>) : aucune
/// route de l'API ne reçoit un chemin. Il ne devient celui des sauvegardes qu'après une copie réussie, qui prouve qu'on
/// peut y écrire.</item>
/// <item>Un dossier choisi qui manque n'est jamais recréé, et aucune copie ne part ailleurs : l'état le dit, jusqu'à la
/// prochaine copie réussie. Seul le dossier par défaut, dans le dossier de données, se crée au besoin.</item>
/// <item>Les copies, les choix et la lecture du dossier passent un à un. L'état se tient en mémoire : le lire ne touche
/// pas au dossier.</item>
/// <item>Les journaux ne citent aucun chemin, ni celui d'un dossier, ni celui d'une copie : seulement ce qui s'est passé,
/// et le type d'une erreur.</item>
/// </list>
/// </summary>
public sealed partial class SauvegardesDeLaBase
{
    /// <summary>L'intervalle entre deux vérifications de la copie du jour, par la minuterie de l'API.</summary>
    public static readonly TimeSpan PeriodeDesVerifications = TimeSpan.FromHours(1);

    /// <summary>Le temps au-delà duquel la copie de la fermeture est abandonnée : elle ne retient pas la fermeture.</summary>
    public static readonly TimeSpan DelaiDeLaCopieDeFermeture = TimeSpan.FromSeconds(10);

    /// <summary>Le temps laissé à une copie de fermeture abandonnée pour s'interrompre et retirer son fichier provisoire.</summary>
    public static readonly TimeSpan DelaiDeLInterruption = TimeSpan.FromSeconds(2);

    private readonly DossierDeLaBase _base;
    private readonly FichierDesReglages _reglages;
    private readonly FichierDeLaDerniereCopie _derniereCopieGardee;
    private readonly TimeProvider _horloge;
    private readonly ILogger<SauvegardesDeLaBase> _journal;
    private readonly SemaphoreSlim _uneALaFois = new(1, 1);
    private readonly string _installation;

    // Lus et changés sous _uneALaFois.
    private bool _charges;
    private string? _dossierChoisi;
    private bool _reglageIllisible;
    private DateTime? _derniereCopie;
    private EchecDUneCopie? _echec;

    // L'état publié, remplacé d'un bloc : sa lecture ne prend aucun verrou.
    private EtatDesSauvegardes _etat;

    /// <summary>Les copies de la base de ce dossier, datées par cette horloge.</summary>
    public SauvegardesDeLaBase(DossierDeLaBase dossierDeLaBase, TimeProvider horloge, ILogger<SauvegardesDeLaBase> journal)
    {
        ArgumentNullException.ThrowIfNull(dossierDeLaBase);
        _base = dossierDeLaBase;
        _reglages = new FichierDesReglages(dossierDeLaBase);
        _derniereCopieGardee = new FichierDeLaDerniereCopie(dossierDeLaBase);
        _horloge = horloge;
        _journal = journal;
        _installation = NomsDesCopies.Installation(Environment.MachineName, dossierDeLaBase.Chemin);
        _etat = new EtatDesSauvegardes(
            dossierDeLaBase.DossierDesSauvegardes,
            ParDefaut: true,
            dossierDeLaBase.DossierDesSauvegardes,
            DerniereCopie: null,
            Copies: [],
            ReglageIllisible: false,
            Echec: null,
            Verifie: false);
    }

    /// <summary>L'identifiant de cette installation, qui nomme ses copies du jour.</summary>
    public string Installation => _installation;

    /// <summary>L'état des sauvegardes, lu en mémoire.</summary>
    public EtatDesSauvegardes Etat => Volatile.Read(ref _etat);

    /// <summary>
    /// Fait la copie du jour si le dossier ne l'a pas encore : au lancement, puis à chaque heure, pour le lendemain d'une
    /// séance restée ouverte et pour un dossier qui revient. Ne lève rien, hors annulation.
    /// </summary>
    public async Task FaireLaCopieDuJourSiBesoinAsync(CancellationToken annulation)
    {
        await _uneALaFois.WaitAsync(annulation);
        try
        {
            Charger();
            var dossier = DossierDesCopies;
            var noms = LireLesNoms(dossier);
            // Après un échec, chaque essai refait la copie : un dossier revenu efface ainsi l'alerte. La copie retire
            // d'abord les fichiers provisoires de l'installation.
            if (noms is null || _echec is not null || PlanDesCopies.ACopier(noms, _installation, Aujourdhui))
            {
                await CopierAsync(dossier, annulation);
            }
            else if (noms.Any(nom => NomsDesCopies.EstUnProvisoireDe(nom, _installation)))
            {
                // La copie du jour est faite, mais un arrêt a laissé à côté le fichier provisoire d'une autre copie, celle
                // d'une fermeture qui n'a pas pu le retirer : il se retire quand même.
                await CopiesVerifiees.RetirerLesProvisoiresAsync(dossier, nom => NomsDesCopies.EstUnProvisoireDe(nom, _installation));
            }

            await PublierAsync();
        }
        finally
        {
            _uneALaFois.Release();
        }
    }

    /// <summary>
    /// Refait la copie du jour dans le dossier des sauvegardes : « Sauvegarder maintenant », « Réessayer », et la copie de
    /// la fermeture. Ne lève rien, hors annulation : l'état dit si la copie a réussi.
    /// </summary>
    public async Task<EtatDesSauvegardes> RefaireLaCopieDuJourAsync(CancellationToken annulation)
    {
        await _uneALaFois.WaitAsync(annulation);
        try
        {
            Charger();
            await CopierAsync(DossierDesCopies, annulation);
            return await PublierAsync();
        }
        finally
        {
            _uneALaFois.Release();
        }
    }

    /// <summary>
    /// La copie de la fermeture : la copie du jour refaite, pour qu'elle garde la fin de la séance. Seul
    /// <see cref="DelaiDeLaCopieDeFermeture"/> la borne : au-delà, elle est abandonnée, la copie d'avant reste, et la
    /// méthode rend faux. Le jeton d'arrêt de l'hôte ne l'écourte pas : déjà annulé, il laisserait la copie finir après
    /// la fermeture. Abandonnée, la copie s'interrompt et retire son fichier provisoire avant la sortie du processus. Si
    /// elle ne s'est pas arrêtée après <see cref="DelaiDeLInterruption"/>, ou si le fichier ne s'efface pas, il reste : la
    /// vérification du lancement suivant le retire.
    /// </summary>
    public async Task<bool> FaireLaCopieDeFermetureAsync()
    {
        using var interruption = new CancellationTokenSource();
        // Sur un autre fil : les appels de SQLite ne rendent la main qu'une fois finis, et une base occupée les retient
        // jusqu'au délai de ses commandes. Le délai de la fermeture court ainsi dès le début de la copie.
        var copie = Task.Run(() => RefaireLaCopieDuJourAsync(interruption.Token), CancellationToken.None);
        try
        {
            await copie.WaitAsync(DelaiDeLaCopieDeFermeture, _horloge);
            return true;
        }
        catch (TimeoutException)
        {
            CopieDeFermetureAbandonnee(_journal);
        }

        await interruption.CancelAsync();
        try
        {
            await copie.WaitAsync(DelaiDeLInterruption, _horloge);
        }
        catch (OperationCanceledException)
        {
            // La copie s'est arrêtée, son fichier provisoire retiré.
        }
        catch (TimeoutException)
        {
            CopieDeFermetureNonArretee(_journal);
        }

        return false;
    }

    /// <summary>
    /// Le dossier que l'utilisateur a choisi dans le dialogue de la fenêtre hôte. Sollicito y copie aussitôt la base :
    /// réussie, la copie en fait le dossier des sauvegardes ; manquée, l'ancien reste. Les copies de l'ancien y restent.
    /// </summary>
    public async Task<IssueDuChoix> ChoisirLeDossierAsync(string dossier, CancellationToken annulation)
    {
        if (!Path.IsPathFullyQualified(dossier))
        {
            DossierRefuse(_journal, "chemin relatif");
            return IssueDuChoix.Refuse;
        }

        var choisi = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dossier));
        return EstLeDossierParDefaut(choisi)
            ? await RevenirAuDossierParDefautAsync(annulation)
            : await AdopterAsync(choisi, annulation);
    }

    /// <summary>Revient au dossier par défaut, sur le disque de la base, après une copie qui y réussit.</summary>
    public Task<IssueDuChoix> RevenirAuDossierParDefautAsync(CancellationToken annulation) => AdopterAsync(dossier: null, annulation);

    // Le dossier des copies du jour : le dossier choisi, ou celui par défaut.
    private string DossierDesCopies => _dossierChoisi ?? _base.DossierDesSauvegardes;

    private DateOnly Aujourdhui => PlanDesCopies.JourLocal(_horloge.GetUtcNow(), _horloge.LocalTimeZone);

    private async Task<IssueDuChoix> AdopterAsync(string? dossier, CancellationToken annulation)
    {
        await _uneALaFois.WaitAsync(annulation);
        try
        {
            Charger();
            var cible = dossier ?? _base.DossierDesSauvegardes;
            var motif = await EssayerDeCopierAsync(cible, annulation);
            if (motif is not null)
            {
                DossierRefuse(_journal, motif.Value.ToString());
                return IssueDuChoix.Refuse;
            }

            try
            {
                await _reglages.EcrireLeDossierAsync(dossier);
            }
            catch (Exception erreur) when (erreur is IOException or UnauthorizedAccessException)
            {
                // La copie est faite, mais le choix ne se garderait pas : l'ancien dossier reste.
                ReglageNonEcrit(_journal, erreur.GetType().Name);
                return IssueDuChoix.Refuse;
            }

            _dossierChoisi = dossier;
            _reglageIllisible = false;
            ReussirLaCopie();
            DossierChoisi(_journal, dossier is null);
            await PublierAsync();
            return IssueDuChoix.Choisi;
        }
        finally
        {
            _uneALaFois.Release();
        }
    }

    // Copie dans le dossier des copies du jour, et note la réussite ou l'échec dans l'état.
    private async Task CopierAsync(string dossier, CancellationToken annulation)
    {
        var motif = await EssayerDeCopierAsync(dossier, annulation);
        if (motif is null)
        {
            ReussirLaCopie();
            return;
        }

        // Le début de la série d'échecs : l'alerte dit depuis quand rien n'a réussi.
        _echec = new EchecDUneCopie(motif.Value, _echec?.Depuis ?? _horloge.GetUtcNow().UtcDateTime);
    }

    // L'instant de la copie se relit sur son fichier, quand l'état se publie.
    private void ReussirLaCopie() => _echec = null;

    // La copie du jour dans ce dossier, puis la rotation ; le motif de l'échec, ou rien si elle a réussi.
    private async Task<MotifDEchec?> EssayerDeCopierAsync(string dossier, CancellationToken annulation)
    {
        string nomDuJour;
        try
        {
            if (string.Equals(dossier, _base.DossierDesSauvegardes, StringComparison.OrdinalIgnoreCase))
            {
                Directory.CreateDirectory(dossier);
            }
            else if (!Directory.Exists(dossier))
            {
                // Jamais recréé : une autre clé a pu prendre la même lettre.
                CopieManquee(_journal, nameof(MotifDEchec.DossierIntrouvable));
                return MotifDEchec.DossierIntrouvable;
            }

            await CopiesVerifiees.RetirerLesProvisoiresAsync(dossier, nom => NomsDesCopies.EstUnProvisoireDe(nom, _installation));
            nomDuJour = NomsDesCopies.DuJour(_installation, Aujourdhui);
            await CopiesVerifiees.EcrireAsync(_base.Fichier, Path.Combine(dossier, nomDuJour), annulation);
        }
        catch (Exception erreur) when (erreur is not OperationCanceledException)
        {
            CopieManquee(_journal, erreur.GetType().Name);
            return erreur is DirectoryNotFoundException ? MotifDEchec.DossierIntrouvable : MotifDEchec.CopieImpossible;
        }

        var effacees = 0;
        foreach (var nom in PlanDesCopies.AEffacer(LireLesNoms(dossier) ?? [], _installation, aGarder: nomDuJour))
        {
            try
            {
                File.Delete(Path.Combine(dossier, nom));
                effacees++;
            }
            catch (Exception erreur) when (erreur is IOException or UnauthorizedAccessException)
            {
                // Une copie ancienne qui reste n'enlève rien aux autres : la rotation suivante la reprendra.
                CopieAncienneGardee(_journal, erreur.GetType().Name);
            }
        }

        CopieFaite(_journal, effacees);
        return null;
    }

    // Lit le réglage du dossier une fois, au premier usage.
    private void Charger()
    {
        if (_charges)
        {
            return;
        }

        _derniereCopie = _derniereCopieGardee.Lire();
        var lecture = _reglages.Lire();
        _dossierChoisi = lecture.Reglages.DossierDesSauvegardes is { } dossier && !EstLeDossierParDefaut(dossier)
            ? Path.TrimEndingDirectorySeparator(dossier)
            : null;
        _reglageIllisible = !lecture.Lisible;
        if (_reglageIllisible)
        {
            ReglageIllisible(_journal);
        }

        _charges = true;
    }

    private bool EstLeDossierParDefaut(string dossier) =>
        string.Equals(
            Path.TrimEndingDirectorySeparator(dossier),
            Path.TrimEndingDirectorySeparator(_base.DossierDesSauvegardes),
            StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Les copies que Sollicito peut proposer quand sa base ne s'ouvre plus (#96, ADR-0024), de la plus récente à la plus
    /// ancienne, relues sur le disque sans rien écrire ni copier ; et si le dossier choisi, ou le réglage qui le nomme, n'a
    /// pas pu se lire. Seulement les copies de cette installation : sur un dossier partagé, la plus récente peut être celle
    /// d'un autre poste. Une copie d'avant ne dit pas son installation dans son nom : seules comptent celles du dossier par
    /// défaut, où cette installation écrit les siennes.
    /// </summary>
    internal async Task<(IReadOnlyList<CopieGardee> Copies, bool DossierChoisiIllisible)> CopiesAProposerAuLancementAsync(CancellationToken annulation)
    {
        await _uneALaFois.WaitAsync(annulation);
        try
        {
            Charger();
            var (copies, lu) = LireLesCopies();
            var lieuParDefaut = _dossierChoisi is null ? LieuDUneCopie.DossierDesCopies : LieuDUneCopie.DossierParDefaut;
            return (
                [.. copies
                    .Where(copie => copie.Sorte == SorteDeCopie.DuJour
                        || (copie.Sorte is SorteDeCopie.AvantRestauration or SorteDeCopie.AvantMiseAJour && copie.Lieu == lieuParDefaut))
                    .OrderByDescending(copie => copie.FaiteLe)],
                _reglageIllisible || (_dossierChoisi is not null && !lu));
        }
        finally
        {
            _uneALaFois.Release();
        }
    }

    /// <summary>
    /// Mène une restauration seule (#28) : aucune copie du jour, aucune rotation, aucun choix de dossier ni aucune copie de
    /// fermeture ne passe pendant elle. Rend <see cref="IssueDeLaRestauration.Occupee"/> si une autre opération sur les
    /// copies ne laisse pas la place dans <paramref name="attente"/>. L'état se republie après elle, copie d'avant
    /// comprise.
    /// </summary>
    internal async Task<IssueDeLaRestauration> RestaurerSeuleAsync(Func<Task<IssueDeLaRestauration>> restauration, TimeSpan attente, CancellationToken annulation)
    {
        if (!await _uneALaFois.WaitAsync(attente, annulation))
        {
            return IssueDeLaRestauration.Occupee;
        }

        try
        {
            Charger();
            return await restauration();
        }
        finally
        {
            try
            {
                await PublierAsync();
            }
            finally
            {
                _uneALaFois.Release();
            }
        }
    }

    /// <summary>
    /// Fait la copie d'avant un import (#40, ADR-0015, D10 de l'ADR-0001) : la copie d'avant une restauration, faite par
    /// le même code (<see cref="EcrireUneCopieDAvantAsync"/>), seule sous le sémaphore des copies, puis l'état republié :
    /// elle paraît aussitôt dans la liste, et se restaure comme les autres. L'import ne l'attend que
    /// <paramref name="attente"/> : il est déjà entré dans la porte de la base, et une restauration qui tient le sémaphore
    /// attend que la porte se vide (<see cref="RestaurationDeLaBase.DelaiDesRequetesEnCours"/>) ; une attente plus courte
    /// laisse passer la restauration. Rend rien si la copie est faite ; sinon le motif, pour le journal : « Occupee », ou
    /// le type de l'erreur. L'import ne se fait alors pas. Ne lève que l'annulation.
    /// </summary>
    public async Task<string?> FaireLaCopieDAvantLImportAsync(TimeSpan attente, CancellationToken annulation)
    {
        if (!await _uneALaFois.WaitAsync(attente, annulation))
        {
            return "Occupee";
        }

        try
        {
            Charger();
            try
            {
                await EcrireUneCopieDAvantAsync(InstantLibreDUneCopieDAvant(), verifier: null, annulation);
                return null;
            }
            catch (Exception erreur) when (erreur is not OperationCanceledException)
            {
                return erreur.GetType().Name;
            }
        }
        finally
        {
            try
            {
                await PublierAsync();
            }
            finally
            {
                _uneALaFois.Release();
            }
        }
    }

    /// <summary>
    /// L'instant qui nomme une copie d'avant, sans jamais reprendre le nom d'une autre : une horloge qui recule, ou deux
    /// copies d'avant dans la même milliseconde, ne remplacent pas une copie d'avant gardée. À n'appeler que sous le
    /// sémaphore des copies (<see cref="RestaurerSeuleAsync"/>, <see cref="FaireLaCopieDAvantLImportAsync"/>) : personne
    /// d'autre n'écrit alors une copie d'avant.
    /// </summary>
    internal DateTimeOffset InstantLibreDUneCopieDAvant()
    {
        var instant = _horloge.GetUtcNow();
        while (File.Exists(Path.Combine(_base.DossierDesSauvegardes, NomsDesCopies.AvantRestauration(instant)))
            || File.Exists(Path.Combine(_base.DossierDesSauvegardes, NomsDesCopies.AvantRestaurationBrute(instant))))
        {
            instant = instant.AddMilliseconds(1);
        }

        return instant;
    }

    /// <summary>
    /// Écrit la copie d'avant une restauration ou un import, nommée par cet instant, dans le dossier des sauvegardes par
    /// défaut, sur le disque de la base, quel que soit le dossier choisi : vérifiée par <paramref name="verifier"/>
    /// (<see cref="CopieDeLaBase.EstSaineAsync"/> par défaut), puis forcée sur le disque. Lève l'erreur d'une copie
    /// manquée : écrite ou vérifiée à moitié, elle ne laisse aucun fichier ; seule une copie déjà renommée, que le disque
    /// n'a pas pu forcer, reste sous son nom. À n'appeler que sous le sémaphore des copies.
    /// </summary>
    internal async Task EcrireUneCopieDAvantAsync(DateTimeOffset instant, Func<string, CancellationToken, Task<bool>>? verifier, CancellationToken annulation)
    {
        var copie = Path.Combine(_base.DossierDesSauvegardes, NomsDesCopies.AvantRestauration(instant));
        Directory.CreateDirectory(_base.DossierDesSauvegardes);
        await CopiesVerifiees.EcrireAsync(_base.Fichier, copie, annulation, verifier);
        await CopiesBrutes.ForcerSurLeDisqueAsync(copie, annulation);
    }

    /// <summary>
    /// Le chemin de la copie que l'utilisateur a choisie, relue sur le disque : elle doit porter encore le nom et l'instant
    /// que la liste montrait, donc le même identifiant. Sinon, le motif du refus : introuvable, ou changée. À n'appeler
    /// que pendant <see cref="RestaurerSeuleAsync"/>, ou au lancement qui a échoué, où rien d'autre ne touche aux copies.
    /// </summary>
    internal (string? Chemin, IssueDeLaRestauration? Refus) RetrouverLaCopie(DemandeDeRestauration demande)
    {
        ArgumentNullException.ThrowIfNull(demande);
        if (NomsDesCopies.Lire(demande.Nom) is null)
        {
            return (null, IssueDeLaRestauration.Introuvable);
        }

        var dossier = demande.Lieu == LieuDUneCopie.DossierParDefaut ? _base.DossierDesSauvegardes : DossierDesCopies;
        var chemin = Path.Combine(dossier, demande.Nom);
        DateTime faiteLe;
        try
        {
            if (!File.Exists(chemin))
            {
                return (null, IssueDeLaRestauration.Introuvable);
            }

            faiteLe = DateTime.SpecifyKind(File.GetLastWriteTimeUtc(chemin), DateTimeKind.Utc);
        }
        catch (Exception erreur) when (erreur is IOException or UnauthorizedAccessException)
        {
            return (null, IssueDeLaRestauration.Introuvable);
        }

        return IdentifiantsDesCopies.De(demande.Lieu, demande.Nom, faiteLe) == demande.Copie
            ? (chemin, null)
            : (null, IssueDeLaRestauration.Changee);
    }

    // Relit les copies gardées, puis publie l'état. Un dossier qui ne se lit plus garde la date de la dernière copie
    // réussie, que sauvegardes.json garde aussi d'une séance à l'autre. La dernière copie ne compte que les copies du jour de
    // cette installation, dans le dossier des copies.
    private async Task<EtatDesSauvegardes> PublierAsync()
    {
        var (copies, _) = LireLesCopies();
        if (copies.Where(copie => copie is { Sorte: SorteDeCopie.DuJour, Lieu: LieuDUneCopie.DossierDesCopies }).Select(copie => (DateTime?)copie.FaiteLe).Max() is { } lue && lue != _derniereCopie)
        {
            _derniereCopie = lue;
            try
            {
                await _derniereCopieGardee.EcrireAsync(lue);
            }
            catch (Exception erreur) when (erreur is IOException or UnauthorizedAccessException)
            {
                // Gardée en mémoire seulement : une relance dirait moins bien depuis quand.
                DerniereCopieNonGardee(_journal, erreur.GetType().Name);
            }
        }

        var etat = new EtatDesSauvegardes(
            DossierDesCopies,
            ParDefaut: _dossierChoisi is null,
            _base.DossierDesSauvegardes,
            _derniereCopie,
            copies,
            _reglageIllisible,
            _echec,
            Verifie: true);
        Volatile.Write(ref _etat, etat);
        return etat;
    }

    // Toutes les copies de Sollicito des deux dossiers, pour la liste et la restauration (#28), et si le dossier des copies
    // s'est lu.
    private (List<CopieGardee> Copies, bool DossierLu) LireLesCopies()
    {
        var copies = new List<CopieGardee>();
        var dossier = DossierDesCopies;
        var noms = LireLesNoms(dossier);
        copies.AddRange(Garder(dossier, PlanDesCopies.CopiesDuJour(noms ?? [], _installation), SorteDeCopie.DuJour, LieuDUneCopie.DossierDesCopies));
        copies.AddRange(Garder(dossier, PlanDesCopies.CopiesDuJourDesAutresInstallations(noms ?? [], _installation), SorteDeCopie.DuJourDUneAutreInstallation, LieuDUneCopie.DossierDesCopies));
        var parDefaut = _base.DossierDesSauvegardes;
        var lieuParDefaut = LieuDUneCopie.DossierDesCopies;
        var nomsParDefaut = noms;
        if (_dossierChoisi is not null)
        {
            // Un autre dossier est choisi. Il peut garder lui aussi des copies d'avant : le dossier des sauvegardes d'une
            // installation d'avant, recopié sur une clé, par exemple. Celui par défaut garde les copies d'avant de cette
            // installation, et les copies du jour d'avant le choix.
            copies.AddRange(Garder(dossier, PlanDesCopies.CopiesDAvantUneRestauration(noms ?? []), SorteDeCopie.AvantRestauration, LieuDUneCopie.DossierDesCopies));
            copies.AddRange(Garder(dossier, PlanDesCopies.CopiesDAvantUneMiseAJour(noms ?? []), SorteDeCopie.AvantMiseAJour, LieuDUneCopie.DossierDesCopies));
            lieuParDefaut = LieuDUneCopie.DossierParDefaut;
            nomsParDefaut = LireLesNoms(parDefaut);
            copies.AddRange(Garder(parDefaut, PlanDesCopies.CopiesDuJour(nomsParDefaut ?? [], _installation), SorteDeCopie.DuJour, lieuParDefaut));
            copies.AddRange(Garder(parDefaut, PlanDesCopies.CopiesDuJourDesAutresInstallations(nomsParDefaut ?? [], _installation), SorteDeCopie.DuJourDUneAutreInstallation, lieuParDefaut));
        }

        copies.AddRange(Garder(parDefaut, PlanDesCopies.CopiesDAvantUneRestauration(nomsParDefaut ?? []), SorteDeCopie.AvantRestauration, lieuParDefaut));
        copies.AddRange(Garder(parDefaut, PlanDesCopies.CopiesDAvantUneMiseAJour(nomsParDefaut ?? []), SorteDeCopie.AvantMiseAJour, lieuParDefaut));
        return (copies, noms is not null);
    }

    private static IEnumerable<CopieGardee> Garder(string dossier, IEnumerable<CopieNommee> copies, SorteDeCopie sorte, LieuDUneCopie lieu)
    {
        foreach (var copie in copies)
        {
            DateTime faiteLe;
            try
            {
                faiteLe = File.GetLastWriteTimeUtc(Path.Combine(dossier, copie.Nom));
            }
            catch (Exception erreur) when (erreur is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            // Une copie effacée entre la lecture du dossier et celle de sa date rend le 1er janvier 1601 : elle n'est plus.
            if (faiteLe > DateTime.FromFileTimeUtc(0))
            {
                var instant = DateTime.SpecifyKind(faiteLe, DateTimeKind.Utc);
                yield return new CopieGardee(copie.Nom, sorte, instant, lieu, IdentifiantsDesCopies.De(lieu, copie.Nom, instant));
            }
        }
    }

    // Les noms des fichiers du dossier, ou null s'il ne se lit pas : absent, débranché, refusé.
    private static string[]? LireLesNoms(string dossier)
    {
        try
        {
            return [.. Directory.EnumerateFiles(dossier).Select(Path.GetFileName).OfType<string>()];
        }
        catch (Exception erreur) when (erreur is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return null;
        }
    }

    [LoggerMessage(EventId = 30, Level = LogLevel.Information, Message = "Copie du jour faite ; {Effacees} copie(s) ancienne(s) effacée(s) par la rotation.")]
    private static partial void CopieFaite(ILogger journal, int effacees);

    [LoggerMessage(EventId = 31, Level = LogLevel.Warning, Message = "Copie du jour manquée ({Motif}).")]
    private static partial void CopieManquee(ILogger journal, string motif);

    [LoggerMessage(EventId = 32, Level = LogLevel.Warning, Message = "Une copie ancienne n'a pas pu être effacée ({TypeDErreur}) : la rotation suivante la reprendra.")]
    private static partial void CopieAncienneGardee(ILogger journal, string typeDErreur);

    [LoggerMessage(EventId = 33, Level = LogLevel.Information, Message = "Dossier des sauvegardes choisi (par défaut : {ParDefaut}).")]
    private static partial void DossierChoisi(ILogger journal, bool parDefaut);

    [LoggerMessage(EventId = 34, Level = LogLevel.Warning, Message = "Dossier des sauvegardes refusé ({Motif}) : l'ancien reste.")]
    private static partial void DossierRefuse(ILogger journal, string motif);

    [LoggerMessage(EventId = 35, Level = LogLevel.Warning, Message = "Réglages illisibles : les copies vont dans le dossier par défaut.")]
    private static partial void ReglageIllisible(ILogger journal);

    [LoggerMessage(EventId = 36, Level = LogLevel.Warning, Message = "Réglages non écrits ({TypeDErreur}) : l'ancien dossier des sauvegardes reste.")]
    private static partial void ReglageNonEcrit(ILogger journal, string typeDErreur);

    [LoggerMessage(EventId = 37, Level = LogLevel.Warning, Message = "Copie de la fermeture abandonnée : la copie d'avant reste.")]
    private static partial void CopieDeFermetureAbandonnee(ILogger journal);

    [LoggerMessage(EventId = 38, Level = LogLevel.Warning, Message = "Instant de la dernière copie non gardé ({TypeDErreur}).")]
    private static partial void DerniereCopieNonGardee(ILogger journal, string typeDErreur);

    [LoggerMessage(EventId = 39, Level = LogLevel.Warning, Message = "Copie de la fermeture abandonnée, mais pas encore arrêtée : son fichier provisoire se retirera au prochain lancement.")]
    private static partial void CopieDeFermetureNonArretee(ILogger journal);
}
