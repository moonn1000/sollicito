import type { CandidatureTrouvee, ComptesDuSuivi, LigneDuSuiviRendue, NomsDesColonnesDuSuivi } from "../api/clientDeLApi.ts";
import type { MomentDuCompteRendu } from "../offres/affichageDeLImport.ts";
import { jourDeLEnvoi } from "../relances/affichage.ts";

// Un nombre et son nom, au singulier ou au pluriel.
function accorder(nombre: number, singulier: string, pluriel: string): string {
  return `${nombre} ${nombre === 1 ? singulier : pluriel}`;
}

/**
 * Les comptes d'un compte rendu du suivi de career-ops (#64), en une ligne chacun, sans les comptes nuls : ce que
 * l'import ferait, à l'aperçu, ou ce qu'il a fait. Le premier dit toujours ce qui s'importe ou s'est importé.
 */
export function decrireLesComptesDuSuivi(comptes: ComptesDuSuivi, moment: MomentDuCompteRendu): string[] {
  const lignes =
    moment === "apercu"
      ? [comptes.aImporter === 0 ? "Aucune candidature à importer" : accorder(comptes.aImporter, "candidature à importer", "candidatures à importer")]
      : [comptes.importees === 0 ? "Aucune candidature importée" : accorder(comptes.importees, "candidature importée", "candidatures importées")];
  if (comptes.dejaEnregistrees > 0) {
    lignes.push(`${accorder(comptes.dejaEnregistrees, "déjà enregistrée", "déjà enregistrées")} : ${comptes.dejaEnregistrees === 1 ? "écartée" : "écartées"}`);
  }

  if (comptes.enDouble > 0) {
    lignes.push(`${comptes.enDouble} en double dans le fichier : ${comptes.enDouble === 1 ? "écartée" : "écartées"}`);
  }

  if (comptes.doublonsPossibles > 0) {
    lignes.push(
      moment === "apercu"
        ? comptes.doublonsPossibles === 1
          ? "1 doublon possible : importé seulement si vous le gardez"
          : `${comptes.doublonsPossibles} doublons possibles : importés seulement si vous les gardez`
        : `${accorder(comptes.doublonsPossibles, "doublon possible non gardé", "doublons possibles non gardés")} : ${comptes.doublonsPossibles === 1 ? "écarté" : "écartés"}`,
    );
  }

  if (comptes.pasEnvoyees > 0) {
    lignes.push(`${accorder(comptes.pasEnvoyees, "pas envoyée", "pas envoyées")} : ${comptes.pasEnvoyees === 1 ? "non importée" : "non importées"}`);
  }

  if (comptes.invalides > 0) {
    lignes.push(`${accorder(comptes.invalides, "ligne invalide", "lignes invalides")} : ${comptes.invalides === 1 ? "non importée" : "non importées"}`);
  }

  return lignes;
}

/** L'annonce d'un import fait : « 9 candidatures importées. » */
export function annonceDeLImportDuSuivi(comptes: ComptesDuSuivi): string {
  return comptes.importees === 0 ? "Aucune candidature importée." : `${accorder(comptes.importees, "candidature importée", "candidatures importées")}.`;
}

/** Le bouton qui confirme l'import : « Importer 3 candidatures ». */
export function boutonDeLImportDuSuivi(aImporter: number): string {
  return aImporter === 0 ? "Importer" : aImporter === 1 ? "Importer 1 candidature" : `Importer ${aImporter} candidatures`;
}

/** Le sort d'une ligne, en quelques mots, à l'aperçu ou à l'import. */
export function decrireLeSortDuSuivi(ligne: LigneDuSuiviRendue, moment: MomentDuCompteRendu): string {
  switch (ligne.sort) {
    case "aImporter":
      return "À importer";
    case "importee":
      return ligne.doublons !== null || ligne.lignesDuFichier !== null ? "Importée : doublon possible gardé" : "Importée";
    case "dejaEnregistree":
      return "Déjà enregistrée";
    case "enDouble":
      return ligne.ligneDOrigine === null ? "En double dans le fichier" : `En double dans le fichier, ligne ${ligne.ligneDOrigine}`;
    case "doublonPossible":
      return moment === "apercu" ? "Doublon possible : même entreprise et même poste, envoyée un autre jour" : "Écartée : doublon possible non gardé";
    case "pasEnvoyee":
      return "Pas envoyée";
    case "invalide":
      return "Invalide";
  }
}

/** Le jour local d'un envoi, en chiffres : `2026-11-02T23:00:00Z` donne « 03/11/2026 » à Bruxelles. */
export function jourDEnvoiEnChiffres(envoyeeLe: string): string {
  const [annee, mois, jour] = jourDeLEnvoi(envoyeeLe).split("-");
  return `${jour}/${mois}/${annee}`;
}

/** Le lien vers une candidature en base : « Voir la candidature envoyée le 03/11/2026 ». */
export function lienVersLaCandidature(candidature: CandidatureTrouvee): string {
  return `Voir la candidature envoyée le ${jourDEnvoiEnChiffres(candidature.envoyeeLe)}`;
}

/** Ce qu'une liste de doublons ne montre pas : « et 1 autre », « et 4 autres » ; rien s'il ne manque personne. */
export function autresDoublons(montres: number, nombre: number | null): string | undefined {
  const autres = (nombre ?? montres) - montres;
  return autres <= 0 ? undefined : autres === 1 ? "et 1 autre" : `et ${autres} autres`;
}

/**
 * Les motifs d'une ligne invalide, un par motif, sous sa colonne : « colonne Date : La date … », la colonne nommée dans
 * la forme que l'en-tête emploie, par le code. Le motif d'une ligne mal formée se dit seul. Aucun ne reprend le contenu
 * de la ligne.
 */
export function decrireLesMotifsDuSuivi(ligne: LigneDuSuiviRendue, colonnes: NomsDesColonnesDuSuivi): string[] {
  const noms: Record<string, string> = { date: colonnes.date, company: colonnes.company, role: colonnes.role, status: colonnes.status };
  return Object.entries(ligne.refus ?? {}).flatMap(([colonne, motifs]) =>
    motifs.map((motif) => (colonne === "ligne" ? motif : `colonne ${noms[colonne] ?? colonne} : ${motif}`)),
  );
}
