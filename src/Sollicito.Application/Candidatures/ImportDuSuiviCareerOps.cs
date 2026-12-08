using System.Globalization;
using Sollicito.Domain.Candidatures;
using Sollicito.Domain.Entreprises;
using Sollicito.Domain.Offres;
using Sollicito.Domain.Relances;

namespace Sollicito.Application.Candidatures;

/// <summary>
/// L'import du suivi de career-ops (#64, ADR-0022) : chaque ligne du tableau lu se juge (<see cref="JugementDUneLigneDuSuivi"/>),
/// puis se compare à la base et aux lignes d'avant du fichier, sur la clé de l'entreprise, le poste normalisé et le jour
/// local de l'envoi. L'examen n'écrit rien ; l'import le refait dans une seule écriture exclusive, où les entreprises
/// neuves et les candidatures s'enregistrent ensemble, ou rien ne l'est. Aucune relance n'est planifiée.
/// </summary>
public sealed class ImportDuSuiviCareerOps(IDepotDesCandidatures depot, TimeProvider horloge)
{
    /// <summary>Dit ce que deviendrait chaque ligne du tableau, sans rien écrire. Le sort de chaque ligne est à son rang.</summary>
    public async Task<IReadOnlyList<SortDUneLigneDuSuivi>> ExaminerAsync(SuiviCareerOps suivi, CancellationToken annulation)
    {
        ArgumentNullException.ThrowIfNull(suivi);

        // L'écriture exclusive donne un état stable, qu'aucun import ne change pendant l'examen ; quittée sans être
        // validée, elle n'écrit rien.
        await using var ecriture = await depot.CommencerUneEcritureAsync(annulation);
        return (await ExaminerAsync(ecriture, suivi, horloge.GetUtcNow().UtcDateTime, annulation)).Sorts;
    }

    /// <summary>
    /// Importe le tableau en une seule écriture exclusive : l'examen se refait, puis les lignes à importer, et les
    /// doublons possibles dont le rang est gardé, s'enregistrent avec leurs entreprises neuves, chacune créée une fois,
    /// sous le nom de la première ligne importée qui la désigne. Chaque candidature part d'Envoyée, puis passe par les
    /// passages permis jusqu'à son statut, datés de l'import. Le sort de chaque ligne est à son rang.
    /// </summary>
    /// <param name="suivi">Le tableau lu.</param>
    /// <param name="rangsGardes">Les rangs des doublons possibles que l'utilisateur garde ; un autre rang est sans effet.</param>
    /// <param name="annulation">L'annulation de la requête.</param>
    public async Task<IReadOnlyList<SortDUneLigneDuSuivi>> ImporterAsync(SuiviCareerOps suivi, IReadOnlySet<int> rangsGardes, CancellationToken annulation)
    {
        ArgumentNullException.ThrowIfNull(suivi);
        ArgumentNullException.ThrowIfNull(rangsGardes);

        var maintenant = horloge.GetUtcNow().UtcDateTime;
        await using var ecriture = await depot.CommencerUneEcritureAsync(annulation);
        var (sorts, entreprises) = await ExaminerAsync(ecriture, suivi, maintenant, annulation);

        var aImporter = new List<(int Rang, LigneAdmise Ligne, DoublonsDUneLigne? Doublons)>();
        for (var rang = 0; rang < sorts.Length; rang++)
        {
            switch (sorts[rang])
            {
                case SortDUneLigneDuSuivi.AImporter a:
                    aImporter.Add((rang, a.Ligne, null));
                    break;
                case SortDUneLigneDuSuivi.DoublonPossible d when rangsGardes.Contains(rang):
                    aImporter.Add((rang, d.Ligne, d.Doublons));
                    break;
            }
        }

        var candidatures = new List<Candidature>(aImporter.Count);
        foreach (var (_, ligne, _) in aImporter)
        {
            if (entreprises[ligne.Cle] is not { } entreprise)
            {
                entreprise = Entreprise.Nouvelle(ligne.NomDeLEntreprise);
                await ecriture.AjouterAsync(entreprise, annulation);
                entreprises[ligne.Cle] = entreprise;
            }

            candidatures.Add(Candidature.Enregistrer(entreprise.Id, ligne.Poste, ligne.EnvoyeeLe, maintenant));
        }

        await ecriture.AjouterAsync(candidatures, annulation);

        // Les passages se rejouent par vagues, une par rang de passage, chacune gardée avant la suivante : les événements
        // d'une candidature reçoivent ainsi des identifiants dans l'ordre de ses passages, sur lequel compte la correction
        // du dernier changement.
        var plusLong = aImporter.Count == 0 ? 0 : aImporter.Max(a => PassagesVers(a.Ligne.Statut).Count);
        for (var vague = 0; vague < plusLong; vague++)
        {
            for (var i = 0; i < aImporter.Count; i++)
            {
                var passages = PassagesVers(aImporter[i].Ligne.Statut);
                if (vague < passages.Count && !candidatures[i].EssayerDeChangerDeStatut(passages[vague], maintenant, out var refus))
                {
                    throw new InvalidOperationException(refus);
                }
            }

            await ecriture.GarderLesChangementsAsync(annulation);
        }

        await ecriture.ValiderAsync(annulation);

        for (var i = 0; i < aImporter.Count; i++)
        {
            var (rang, ligne, doublons) = aImporter[i];
            sorts[rang] = new SortDUneLigneDuSuivi.Importee(candidatures[i].Id, ligne, doublons);
        }

        return sorts;
    }

    /// <summary>
    /// Les passages permis qui mènent d'Envoyée à ce statut, dans l'ordre (ADR-0022, « Les statuts ») : aucun pour Envoyée,
    /// Entretien seul, Entretien puis Proposition, Entretien, Proposition puis Acceptée, Refusée seule.
    /// </summary>
    public static IReadOnlyList<StatutDeCandidature> PassagesVers(StatutDeCandidature statut) => statut switch
    {
        StatutDeCandidature.Envoyee => [],
        StatutDeCandidature.Entretien => [StatutDeCandidature.Entretien],
        StatutDeCandidature.Proposition => [StatutDeCandidature.Entretien, StatutDeCandidature.Proposition],
        StatutDeCandidature.Acceptee => [StatutDeCandidature.Entretien, StatutDeCandidature.Proposition, StatutDeCandidature.Acceptee],
        StatutDeCandidature.Refusee => [StatutDeCandidature.Refusee],
        _ => throw new ArgumentOutOfRangeException(nameof(statut), statut, "Aucun statut de career-ops ne mène à ce statut."),
    };

    // L'examen du tableau, dans une écriture : chaque ligne jugée, puis comparée à la base d'abord, ensuite aux lignes
    // d'avant du fichier à importer ou doublons possibles, gardées ou non : le sort d'une ligne ne dépend pas de l'accord
    // donné aux autres, et l'examen et l'import d'un même fichier, sur une même base, disent la même chose. Rend aussi
    // les entreprises du fichier déjà en base, par clé (rien pour une entreprise neuve).
    private async Task<(SortDUneLigneDuSuivi[] Sorts, Dictionary<string, Entreprise?> Entreprises)> ExaminerAsync(
        IEcritureDesCandidatures ecriture,
        SuiviCareerOps suivi,
        DateTime maintenant,
        CancellationToken annulation)
    {
        var fuseau = horloge.LocalTimeZone;
        var sorts = new SortDUneLigneDuSuivi[suivi.Lignes.Count];
        var entreprises = new Dictionary<string, Entreprise?>(StringComparer.Ordinal);
        var enBase = new Dictionary<string, IReadOnlyList<(CandidatureTrouvee Candidature, string Poste, DateOnly Jour)>>(StringComparer.Ordinal);
        var duFichier = new Dictionary<(string Cle, string Poste), List<(int Rang, DateOnly Jour)>>();
        for (var rang = 0; rang < suivi.Lignes.Count; rang++)
        {
            var jugement = JugementDUneLigneDuSuivi.Juger(suivi.Lignes[rang], fuseau, maintenant);
            if (jugement is not SortDUneLigneDuSuivi.AImporter { Ligne: var ligne })
            {
                sorts[rang] = jugement;
                continue;
            }

            if (!entreprises.TryGetValue(ligne.Cle, out var entreprise))
            {
                entreprise = await ecriture.TrouverLEntrepriseAsync(ligne.Cle, annulation);
                entreprises[ligne.Cle] = entreprise;
                enBase[ligne.Cle] = entreprise is null
                    ? []
                    : [.. (await ecriture.ListerLesCandidaturesAsync(entreprise.Id, annulation))
                        .Select(c => (new CandidatureTrouvee(c.Id, c.EnvoyeeLe), PosteNormalise.De(c.Poste), DelaiDeRelance.JourLocal(c.EnvoyeeLe, fuseau)))];
            }

            var memePosteEnBase = enBase[ligne.Cle].Where(c => c.Poste == ligne.PosteNormalise).ToList();
            var memeJourEnBase = memePosteEnBase.FindIndex(c => c.Jour == ligne.Jour);
            if (memeJourEnBase >= 0)
            {
                sorts[rang] = new SortDUneLigneDuSuivi.DejaEnregistree(ligne, memePosteEnBase[memeJourEnBase].Candidature);
                continue;
            }

            if (!duFichier.TryGetValue((ligne.Cle, ligne.PosteNormalise), out var avant))
            {
                avant = [];
                duFichier[(ligne.Cle, ligne.PosteNormalise)] = avant;
            }

            var memeJourAvant = avant.FindIndex(a => a.Jour == ligne.Jour);
            if (memeJourAvant >= 0)
            {
                sorts[rang] = new SortDUneLigneDuSuivi.EnDouble(ligne, avant[memeJourAvant].Rang);
                continue;
            }

            sorts[rang] = memePosteEnBase.Count > 0 || avant.Count > 0
                ? new SortDUneLigneDuSuivi.DoublonPossible(ligne, new DoublonsDUneLigne([.. memePosteEnBase.Select(c => c.Candidature)], [.. avant.Select(a => a.Rang)]))
                : jugement;
            avant.Add((rang, ligne.Jour));
        }

        return (sorts, entreprises);
    }
}

/// <summary>
/// Le jugement d'une ligne du suivi (#64, ADR-0022, « Ce que devient une ligne »), sans la base : son nombre de cellules,
/// puis son statut, puis ses quatre cellules ensemble, aux règles de la saisie d'une candidature (#11).
/// </summary>
public static class JugementDUneLigneDuSuivi
{
    /// <summary>Le nom du motif d'une ligne qui n'a pas autant de cellules que l'en-tête.</summary>
    public const string ChampDeLaLigne = "ligne";

    /// <summary>Les noms des motifs d'une ligne, par colonne lue, quelle que soit la forme de l'en-tête.</summary>
    public static readonly IReadOnlyDictionary<ColonneDuSuivi, string> Champs = new Dictionary<ColonneDuSuivi, string>
    {
        [ColonneDuSuivi.Date] = "date",
        [ColonneDuSuivi.Entreprise] = "company",
        [ColonneDuSuivi.Poste] = "role",
        [ColonneDuSuivi.Statut] = "status",
    };

    /// <summary>Le motif d'une ligne qui n'a pas autant de cellules que l'en-tête.</summary>
    public const string LigneMalFormee = "La ligne n'a pas autant de cellules que l'en-tête.";

    /// <summary>Le motif d'une date illisible.</summary>
    public const string DateIllisible = "La date s'écrit AAAA-MM-JJ, par exemple 2026-06-20.";

    /// <summary>Le motif d'un statut que la table ne connaît pas, cellule vide comprise.</summary>
    public const string StatutSansEquivalent = "Ce statut de career-ops n'a pas d'équivalent dans Sollicito.";

    /// <summary>
    /// La table des statuts (ADR-0022, « Les statuts ») : les labels canoniques de career-ops, à la casse près. Un statut
    /// mené à rien est celui d'une candidature pas envoyée.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, StatutDeCandidature?> Statuts = new Dictionary<string, StatutDeCandidature?>(StringComparer.OrdinalIgnoreCase)
    {
        ["Applied"] = StatutDeCandidature.Envoyee,
        ["Responded"] = StatutDeCandidature.Envoyee,
        ["Assessment"] = StatutDeCandidature.Envoyee,
        ["Interview"] = StatutDeCandidature.Entretien,
        ["Offer"] = StatutDeCandidature.Proposition,
        ["Hired"] = StatutDeCandidature.Acceptee,
        ["Rejected"] = StatutDeCandidature.Refusee,
        ["Evaluated"] = null,
        ["SKIP"] = null,
        ["Discarded"] = null,
    };

    /// <summary>
    /// Juge une ligne : invalide, pas envoyée, ou admise, rendue comme à importer, avant toute comparaison à la base.
    /// </summary>
    /// <param name="ligne">La ligne du tableau.</param>
    /// <param name="fuseau">Le fuseau du poste, où la date se lit à 00:00.</param>
    /// <param name="maintenant">L'instant présent, en UTC.</param>
    public static SortDUneLigneDuSuivi Juger(LigneDuSuivi ligne, TimeZoneInfo fuseau, DateTime maintenant)
    {
        ArgumentNullException.ThrowIfNull(ligne);
        ArgumentNullException.ThrowIfNull(fuseau);
        if (ligne.Cellules is not { } cellules)
        {
            return new SortDUneLigneDuSuivi.Invalide(new Dictionary<string, string[]>(StringComparer.Ordinal) { [ChampDeLaLigne] = [LigneMalFormee] });
        }

        var connu = Statuts.TryGetValue(cellules[ColonneDuSuivi.Statut], out var statut);
        if (connu && statut is null)
        {
            return new SortDUneLigneDuSuivi.PasEnvoyee();
        }

        var refus = new Dictionary<string, string[]>(StringComparer.Ordinal);
        DateTime envoyeeLe = default;
        if (!DateOnly.TryParseExact(cellules[ColonneDuSuivi.Date], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            refus[Champs[ColonneDuSuivi.Date]] = [DateIllisible];
        }
        else if (!DateDEnvoi.EssayerDeLire(date.ToDateTime(TimeOnly.MinValue), fuseau, maintenant, out envoyeeLe, out var erreurDeDate))
        {
            refus[Champs[ColonneDuSuivi.Date]] = [erreurDeDate];
        }

        if (!Entreprise.EssayerDeLireLeNom(cellules[ColonneDuSuivi.Entreprise], out var nom, out var erreur))
        {
            refus[Champs[ColonneDuSuivi.Entreprise]] = [erreur];
        }

        if (!Candidature.EssayerDeLireLePoste(cellules[ColonneDuSuivi.Poste], out var poste, out erreur))
        {
            refus[Champs[ColonneDuSuivi.Poste]] = [erreur];
        }

        if (!connu)
        {
            refus[Champs[ColonneDuSuivi.Statut]] = [StatutSansEquivalent];
        }

        if (nom is null || poste is null || statut is not { } cible || refus.Count > 0)
        {
            return new SortDUneLigneDuSuivi.Invalide(refus);
        }

        return new SortDUneLigneDuSuivi.AImporter(new LigneAdmise(
            nom,
            CleDEntreprise.De(nom),
            poste,
            PosteNormalise.De(poste),
            envoyeeLe,
            DelaiDeRelance.JourLocal(envoyeeLe, fuseau),
            cible));
    }
}

/// <summary>Une ligne admise du suivi : ce qui entre, et ce qui la compare.</summary>
/// <param name="NomDeLEntreprise">Le nom de l'entreprise, lu comme à la saisie.</param>
/// <param name="Cle">La clé de l'entreprise.</param>
/// <param name="Poste">Le poste, lu comme à la saisie.</param>
/// <param name="PosteNormalise">Le poste normalisé, comme celui d'une offre.</param>
/// <param name="EnvoyeeLe">L'instant de l'envoi, en UTC : la date de la ligne à 00:00, heure du poste.</param>
/// <param name="Jour">Le jour local de l'envoi, dans le fuseau du poste.</param>
/// <param name="Statut">Le statut de Sollicito où la candidature arrive.</param>
public sealed record LigneAdmise(string NomDeLEntreprise, string Cle, string Poste, string PosteNormalise, DateTime EnvoyeeLe, DateOnly Jour, StatutDeCandidature Statut);

/// <summary>Une candidature en base qu'une ligne rencontre : son identifiant et son instant d'envoi, en UTC.</summary>
public sealed record CandidatureTrouvee(int Id, DateTime EnvoyeeLe);

/// <summary>Les doublons possibles d'une ligne : les candidatures en base, et les rangs des lignes d'avant du fichier.</summary>
/// <param name="EnBase">Les candidatures de même entreprise et de même poste normalisé, envoyées un autre jour.</param>
/// <param name="RangsDuFichier">Les rangs des lignes d'avant du fichier, de même entreprise et de même poste normalisé, à un autre jour.</param>
public sealed record DoublonsDUneLigne(IReadOnlyList<CandidatureTrouvee> EnBase, IReadOnlyList<int> RangsDuFichier);

/// <summary>Le sort d'une ligne du suivi, à l'examen comme à l'import.</summary>
public abstract record SortDUneLigneDuSuivi
{
    private SortDUneLigneDuSuivi()
    {
    }

    /// <summary>La ligne est invalide : ses motifs, sous <c>ligne</c> ou sous sa colonne, jamais son contenu.</summary>
    public sealed record Invalide(IReadOnlyDictionary<string, string[]> Refus) : SortDUneLigneDuSuivi;

    /// <summary>Son statut dit que la candidature n'est pas partie : rien d'elle n'entre.</summary>
    public sealed record PasEnvoyee : SortDUneLigneDuSuivi;

    /// <summary>Une candidature en base a la même entreprise, le même poste et le même jour d'envoi : écartée.</summary>
    public sealed record DejaEnregistree(LigneAdmise Ligne, CandidatureTrouvee Trouvee) : SortDUneLigneDuSuivi;

    /// <summary>Une ligne d'avant du fichier a la même entreprise, le même poste et le même jour d'envoi : écartée.</summary>
    public sealed record EnDouble(LigneAdmise Ligne, int RangDOrigine) : SortDUneLigneDuSuivi;

    /// <summary>Un doublon possible : à l'examen, il attend l'accord ; à l'import, il est écarté, faute d'accord.</summary>
    public sealed record DoublonPossible(LigneAdmise Ligne, DoublonsDUneLigne Doublons) : SortDUneLigneDuSuivi;

    /// <summary>À l'examen : la ligne s'importera.</summary>
    public sealed record AImporter(LigneAdmise Ligne) : SortDUneLigneDuSuivi;

    /// <summary>À l'import : la candidature est enregistrée ; un doublon possible gardé garde ses doublons.</summary>
    public sealed record Importee(int Id, LigneAdmise Ligne, DoublonsDUneLigne? Doublons) : SortDUneLigneDuSuivi;
}
