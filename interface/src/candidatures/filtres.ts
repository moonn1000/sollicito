import type { Candidature, StatutDeCandidature } from "../api/clientDeLApi.ts";
import { rechercher, situerDansLaPeriode, type Periode } from "../filtres/filtres.ts";

/**
 * Les filtres des candidatures, au tableau de bord (#29). Ils ne servent que dans la page, sur la liste déjà lue : rien
 * de la recherche ne quitte l'interface, ni dans une adresse, ni dans un corps.
 */
export interface FiltresDesCandidatures {
  /** Le texte cherché, tel que tapé. */
  texte: string;
  /** Un statut, ou tous. */
  statut: StatutDeCandidature | "tous";
  /** La période d'envoi. */
  periode: Periode;
}

/** Aucun filtre : toutes les candidatures. */
export const AUCUN_FILTRE: FiltresDesCandidatures = { texte: "", statut: "tous", periode: "toutes" };

/** Vrai si un filtre au moins est posé, texte de blancs compris : « Effacer les filtres » le remet à zéro. */
export function filtreActif(filtres: FiltresDesCandidatures): boolean {
  return filtres.texte.length > 0 || filtres.statut !== "tous" || filtres.periode !== "toutes";
}

/**
 * Les candidatures que gardent les filtres, dans l'ordre de la liste :
 * - le texte : chacun de ses mots, sans accents, majuscules ni blancs, se trouve dans l'entreprise ou le poste ;
 * - le statut : celui choisi, ou tous ;
 * - la période : le jour local d'envoi est l'un des derniers jours choisis, aujourd'hui compris.
 */
export function filtrerLesCandidatures(candidatures: readonly Candidature[], filtres: FiltresDesCandidatures, maintenant: Date): Candidature[] {
  const repond = rechercher(filtres.texte);
  const tombeDansLaPeriode = situerDansLaPeriode(filtres.periode, maintenant);
  return candidatures.filter(
    (candidature) =>
      (filtres.statut === "tous" || candidature.statut === filtres.statut) &&
      tombeDansLaPeriode(candidature.envoyeeLe) &&
      repond([candidature.entreprise.nom, candidature.poste]),
  );
}

/** « 12 candidatures », ou, sous un filtre, « 3 candidatures sur 12 ». */
export function compterLesCandidatures(visibles: number, toutes: number): string {
  const candidatures = (nombre: number) => (nombre <= 1 ? `${nombre} candidature` : `${nombre} candidatures`);
  return visibles === toutes ? candidatures(toutes) : `${candidatures(visibles)} sur ${toutes}`;
}
