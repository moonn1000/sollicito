import { useEffect, useRef, useState, type ChangeEvent } from "react";
import { SUIVI_TROP_GROS, TAILLE_MAXIMALE_DU_SUIVI, type ClientDeLApi, type CompteRenduDUnSuivi, type LigneDuSuiviRendue } from "../api/clientDeLApi.ts";
import { COPIE_AVANT_L_IMPORT_IMPOSSIBLE, type MomentDuCompteRendu } from "../offres/affichageDeLImport.ts";
import { LIBELLES_DES_STATUTS } from "./affichage.ts";
import {
  annonceDeLImportDuSuivi,
  autresDoublons,
  boutonDeLImportDuSuivi,
  decrireLesComptesDuSuivi,
  decrireLesMotifsDuSuivi,
  decrireLeSortDuSuivi,
  jourDEnvoiEnChiffres,
  lienVersLaCandidature,
} from "./affichageDeLImportDuSuivi.ts";

type Etat =
  | { etape: "choix" }
  | { etape: "examen" }
  | { etape: "apercu"; contenu: ArrayBuffer; compteRendu: CompteRenduDUnSuivi; gardees: ReadonlySet<number> }
  | { etape: "import"; contenu: ArrayBuffer; compteRendu: CompteRenduDUnSuivi; gardees: ReadonlySet<number> }
  | { etape: "fait"; compteRendu: CompteRenduDUnSuivi; different: boolean }
  // Le refus, tel que l'alerte le dit.
  | { etape: "refuse"; alerte: string }
  | { etape: "echec"; pendantLImport: boolean };

const ECHEC_DE_L_EXAMEN = "Le fichier n'a pas pu être examiné. Réessayez ; si l'erreur revient, fermez Sollicito, puis relancez-le.";
const ECHEC_DE_L_IMPORT = "L'import n'a pas pu se faire : rien n'a été importé. Réessayez ; si l'erreur revient, fermez Sollicito, puis relancez-le.";

/**
 * L'écran « Importer votre suivi career-ops » (#64, ADR-0022) : on choisit le fichier applications.md ; la page en lit les
 * octets, que l'API reçoit seuls, sans chemin ni nom de fichier. L'API montre d'abord, dans un aperçu qui n'écrit rien,
 * ce qu'elle ferait de chaque ligne ; l'utilisateur garde ou non chaque doublon possible, puis confirme, et l'API importe,
 * en une seule transaction. Les textes s'affichent comme du texte, jamais comme du HTML : React les échappe.
 */
export function ImportDuSuivi({
  client,
  revenir,
  ouvrirLaCandidature,
}: {
  client: ClientDeLApi;
  /** Revient au tableau de bord. */
  revenir: () => void;
  /** Ouvre la fiche de la candidature de cet identifiant. */
  ouvrirLaCandidature: (candidature: number) => void;
}) {
  const [etat, setEtat] = useState<Etat>({ etape: "choix" });
  const titre = useRef<HTMLHeadingElement>(null);
  const champ = useRef<HTMLInputElement>(null);
  const suite = useRef<HTMLHeadingElement>(null);
  // Le dernier fichier choisi : la réponse d'un fichier choisi avant lui ne l'écrase pas.
  const choix = useRef(0);

  useEffect(() => {
    titre.current?.focus();
  }, []);

  useEffect(() => {
    if (etat.etape === "apercu" || etat.etape === "fait") {
      suite.current?.focus();
    }
  }, [etat.etape]);

  const choisir = async (evenement: ChangeEvent<HTMLInputElement>) => {
    const fichier = evenement.target.files?.[0];
    const numero = ++choix.current;
    if (fichier === undefined) {
      return;
    }

    // Le même fichier, corrigé, peut se choisir de nouveau, même si sa lecture échoue.
    evenement.target.value = "";

    // Refusé avant d'être lu : un fichier trop gros ne passe pas en mémoire pour rien.
    if (fichier.size > TAILLE_MAXIMALE_DU_SUIVI) {
      setEtat({ etape: "refuse", alerte: SUIVI_TROP_GROS });
      return;
    }

    setEtat({ etape: "examen" });
    try {
      const contenu = await fichier.arrayBuffer();
      const resultat = await client.examinerUnSuiviCareerOps(contenu);
      if (numero !== choix.current) {
        return;
      }

      setEtat(
        resultat.issue === "lu"
          ? { etape: "apercu", contenu, compteRendu: resultat.compteRendu, gardees: new Set() }
          : resultat.issue === "refuse"
            ? { etape: "refuse", alerte: resultat.motif }
            : { etape: "echec", pendantLImport: false },
      );
    } catch {
      if (numero === choix.current) {
        setEtat({ etape: "echec", pendantLImport: false });
      }
    }
  };

  const garder = (ligne: number, garde: boolean) => {
    if (etat.etape !== "apercu") {
      return;
    }

    const gardees = new Set(etat.gardees);
    if (garde) {
      gardees.add(ligne);
    } else {
      gardees.delete(ligne);
    }

    setEtat({ ...etat, gardees });
  };

  const importer = async () => {
    if (etat.etape !== "apercu") {
      return;
    }

    const { contenu, compteRendu, gardees } = etat;
    const numero = ++choix.current;
    setEtat({ etape: "import", contenu, compteRendu, gardees });
    try {
      const resultat = await client.importerUnSuiviCareerOps(contenu, [...gardees].sort((a, b) => a - b));
      if (numero !== choix.current) {
        return;
      }

      setEtat(
        resultat.issue === "lu"
          ? { etape: "fait", compteRendu: resultat.compteRendu, different: differeDeLApercu(compteRendu, gardees, resultat.compteRendu) }
          : { etape: "refuse", alerte: resultat.issue === "refuse" ? `${resultat.motif} Rien n'a été importé.` : COPIE_AVANT_L_IMPORT_IMPOSSIBLE },
      );
    } catch {
      if (numero === choix.current) {
        setEtat({ etape: "echec", pendantLImport: true });
      }
    }
  };

  const occupe = etat.etape === "examen" || etat.etape === "import";
  const aImporter =
    etat.etape === "apercu" || etat.etape === "import"
      ? etat.compteRendu.comptes.aImporter + etat.compteRendu.lignes.filter((ligne) => ligne.sort === "doublonPossible" && etat.gardees.has(ligne.ligne)).length
      : 0;

  return (
    <section aria-labelledby="titre-de-l-import-du-suivi">
      <h2 id="titre-de-l-import-du-suivi" ref={titre} tabIndex={-1}>
        Importer votre suivi career-ops
      </h2>
      <p>
        Choisissez le fichier applications.md de career-ops. Chaque ligne dont la candidature est partie devient une candidature, avec son
        entreprise, son poste, sa date et son statut. Rien n'est importé avant votre confirmation, et la base est copiée juste avant l'import.
      </p>
      <section aria-labelledby="titre-du-format-du-suivi" className="format-du-fichier">
        <h3 id="titre-du-format-du-suivi">Le format du fichier</h3>
        <p>
          Sollicito lit le premier tableau dont l'en-tête nomme les colonnes Date, Company, Role et Status, ou Date, Entreprise, Rôle et Statut.
          Les autres colonnes ne sont pas lues : ni les notes, ni les rapports, ni les relances. La date de la ligne devient la date d'envoi, à
          00:00.
        </p>
        <p>
          Applied, Responded et Assessment deviennent Envoyée ; Interview, Entretien ; Offer, Proposition ; Hired, Acceptée ; Rejected, Refusée.
          Les changements de statut sont datés du jour de l'import. Evaluated, SKIP et Discarded ne sont pas importés : rien ne dit que la
          candidature est partie.
        </p>
      </section>
      <div className="champ">
        <label htmlFor="fichier-du-suivi">Fichier applications.md</label>
        <input
          id="fichier-du-suivi"
          ref={champ}
          type="file"
          accept=".md,text/markdown"
          disabled={occupe}
          onChange={(evenement) => void choisir(evenement)}
        />
      </div>

      {etat.etape === "examen" && <p role="status">Examen du fichier…</p>}

      {(etat.etape === "refuse" || etat.etape === "echec") && (
        <>
          <p className="alerte" role="alert">
            {etat.etape === "refuse" ? etat.alerte : etat.pendantLImport ? ECHEC_DE_L_IMPORT : ECHEC_DE_L_EXAMEN}
          </p>
          <div className="actions">
            <button type="button" onClick={() => champ.current?.click()}>
              Choisir un autre fichier
            </button>
            <button type="button" className="secondaire" onClick={revenir}>
              Annuler
            </button>
          </div>
        </>
      )}

      {(etat.etape === "apercu" || etat.etape === "import") && (
        <section aria-labelledby="titre-de-l-apercu-du-suivi">
          <h3 id="titre-de-l-apercu-du-suivi" ref={suite} tabIndex={-1}>
            Aperçu : rien n'est encore importé.
          </h3>
          <ul className="comptes-de-l-import">
            {decrireLesComptesDuSuivi(etat.compteRendu.comptes, "apercu").map((compte) => (
              <li key={compte}>{compte}</li>
            ))}
          </ul>
          <TableauDesLignes
            compteRendu={etat.compteRendu}
            moment="apercu"
            gardees={etat.gardees}
            garder={etat.etape === "apercu" ? garder : undefined}
            ouvrirLaCandidature={etat.etape === "apercu" ? ouvrirLaCandidature : undefined}
          />
          {aImporter === 0 && <p>Aucune candidature à importer.</p>}
          <div className="actions">
            <button type="button" disabled={aImporter === 0 || etat.etape === "import"} onClick={() => void importer()}>
              {etat.etape === "import" ? "Import…" : boutonDeLImportDuSuivi(aImporter)}
            </button>
            <button type="button" className="secondaire" disabled={etat.etape === "import"} onClick={() => champ.current?.click()}>
              Choisir un autre fichier
            </button>
            <button type="button" className="secondaire" disabled={etat.etape === "import"} onClick={revenir}>
              Annuler
            </button>
          </div>
        </section>
      )}

      {etat.etape === "fait" && (
        <section aria-labelledby="titre-du-compte-rendu-du-suivi">
          <h3 id="titre-du-compte-rendu-du-suivi" ref={suite} tabIndex={-1}>
            Compte rendu
          </h3>
          <p className="annonce" role="status">
            {annonceDeLImportDuSuivi(etat.compteRendu.comptes)}
          </p>
          {etat.different && <p>La base a changé depuis l'aperçu : voici ce qui a été fait.</p>}
          <ul className="comptes-de-l-import">
            {decrireLesComptesDuSuivi(etat.compteRendu.comptes, "import").map((compte) => (
              <li key={compte}>{compte}</li>
            ))}
          </ul>
          <TableauDesLignes compteRendu={etat.compteRendu} moment="import" ouvrirLaCandidature={ouvrirLaCandidature} />
          <div className="actions">
            <button type="button" onClick={revenir}>
              Revenir au tableau de bord
            </button>
          </div>
        </section>
      )}
    </section>
  );
}

/** Le tableau des lignes d'un compte rendu : le numéro, les champs lus d'une ligne admise, et son sort. */
function TableauDesLignes({
  compteRendu,
  moment,
  gardees,
  garder,
  ouvrirLaCandidature,
}: {
  compteRendu: CompteRenduDUnSuivi;
  moment: MomentDuCompteRendu;
  gardees?: ReadonlySet<number>;
  /** Garde ou non le doublon possible d'une ligne ; rien pendant l'import. */
  garder?: (ligne: number, garde: boolean) => void;
  /** Ouvre la fiche d'une candidature ; rien pendant l'import, où les liens sont inactifs. */
  ouvrirLaCandidature?: (candidature: number) => void;
}) {
  return (
    <table className="candidatures lignes-du-fichier lignes-du-suivi">
      <caption>{moment === "apercu" ? "Ce que Sollicito ferait de chaque ligne." : "Ce que Sollicito a fait de chaque ligne."}</caption>
      <thead>
        <tr>
          <th scope="col">Ligne</th>
          <th scope="col">Entreprise</th>
          <th scope="col">Poste</th>
          <th scope="col">Date d'envoi</th>
          <th scope="col">Statut</th>
          <th scope="col">Sort</th>
        </tr>
      </thead>
      <tbody>
        {compteRendu.lignes.map((ligne) => (
          <tr key={ligne.ligne} id={`ligne-du-suivi-${ligne.ligne}`} tabIndex={-1}>
            <td className="sans-coupure">{ligne.ligne}</td>
            <td>{ligne.entreprise}</td>
            <td>{ligne.poste}</td>
            <td className="sans-coupure">{ligne.envoyeeLe === null ? null : jourDEnvoiEnChiffres(ligne.envoyeeLe)}</td>
            <td className="sans-coupure">{ligne.statut === null ? null : LIBELLES_DES_STATUTS[ligne.statut]}</td>
            <td>
              <SortDUneLigne ligne={ligne} compteRendu={compteRendu} moment={moment} gardees={gardees} garder={garder} ouvrirLaCandidature={ouvrirLaCandidature} />
            </td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}

function SortDUneLigne({
  ligne,
  compteRendu,
  moment,
  gardees,
  garder,
  ouvrirLaCandidature,
}: {
  ligne: LigneDuSuiviRendue;
  compteRendu: CompteRenduDUnSuivi;
  moment: MomentDuCompteRendu;
  gardees?: ReadonlySet<number>;
  garder?: (ligne: number, garde: boolean) => void;
  ouvrirLaCandidature?: (candidature: number) => void;
}) {
  const ouvrir = ouvrirLaCandidature;
  const motifs = decrireLesMotifsDuSuivi(ligne, compteRendu.colonnes);
  const enBase = ligne.doublons ?? [];
  const duFichier = ligne.lignesDuFichier ?? [];
  const autresEnBase = autresDoublons(enBase.length, ligne.nombreDeDoublons);
  const autresDuFichier = autresDoublons(duFichier.length, ligne.nombreDeLignesDuFichier);
  const { trouvee, candidature } = ligne;
  return (
    <>
      <span className="sort-d-une-ligne">{decrireLeSortDuSuivi(ligne, moment)}</span>
      {motifs.length > 0 && (
        <ul className="motifs-d-une-ligne">
          {motifs.map((motif) => (
            <li key={motif}>{motif}</li>
          ))}
        </ul>
      )}
      {ligne.sort === "dejaEnregistree" && trouvee !== null && (
        <button type="button" className="lien" disabled={ouvrir === undefined} onClick={() => ouvrir?.(trouvee.id)}>
          {lienVersLaCandidature(trouvee)}
        </button>
      )}
      {(enBase.length > 0 || duFichier.length > 0) && (
        <ul className="doublons-d-une-ligne">
          {enBase.map((doublon) => (
            <li key={`base-${doublon.id}`}>
              <button type="button" className="lien" disabled={ouvrir === undefined} onClick={() => ouvrir?.(doublon.id)}>
                {lienVersLaCandidature(doublon)}
              </button>
            </li>
          ))}
          {autresEnBase !== undefined && <li>{autresEnBase}</li>}
          {duFichier.map((numero) => (
            <li key={`ligne-${numero}`}>
              <button type="button" className="lien" onClick={() => montrerLaLigne(numero)}>
                la ligne {numero} du fichier
              </button>
            </li>
          ))}
          {autresDuFichier !== undefined && <li>{autresDuFichier}</li>}
        </ul>
      )}
      {ligne.sort === "doublonPossible" && moment === "apercu" && gardees !== undefined && (
        <label className="garder-la-ligne">
          <input
            type="checkbox"
            checked={gardees.has(ligne.ligne)}
            disabled={garder === undefined}
            aria-label={`Importer quand même la ligne ${ligne.ligne}`}
            onChange={(evenement) => garder?.(ligne.ligne, evenement.target.checked)}
          />{" "}
          Importer quand même
        </label>
      )}
      {ligne.sort === "importee" && candidature !== null && ouvrir !== undefined && (
        <button type="button" className="lien" onClick={() => ouvrir(candidature)}>
          Voir la candidature importée de la ligne {ligne.ligne}
        </button>
      )}
    </>
  );
}

// Mène à la ligne du tableau de ce numéro, sans changer d'adresse : la fenêtre ne navigue jamais.
function montrerLaLigne(numero: number) {
  const ligne = document.getElementById(`ligne-du-suivi-${numero}`);
  ligne?.scrollIntoView?.({ block: "center" });
  ligne?.focus();
}

// Vrai si l'import n'a pas fait ce que l'aperçu annonçait : une ligne à importer, ou gardée, qui ne l'est pas, ou une
// ligne dont le sort a changé depuis.
function differeDeLApercu(apercu: CompteRenduDUnSuivi, gardees: ReadonlySet<number>, fait: CompteRenduDUnSuivi): boolean {
  const attendus = new Map(
    apercu.lignes.map((ligne) => [
      ligne.ligne,
      ligne.sort === "aImporter" || (ligne.sort === "doublonPossible" && gardees.has(ligne.ligne)) ? "importee" : ligne.sort,
    ]),
  );
  return fait.lignes.length !== apercu.lignes.length || fait.lignes.some((ligne) => attendus.get(ligne.ligne) !== ligne.sort);
}
