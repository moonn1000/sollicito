import { simplifier } from "../candidatures/affichage.ts";
import { jourDeLEnvoi } from "../relances/affichage.ts";

/**
 * Ce que partagent les filtres de la liste des offres (#38) et ceux des candidatures (#29). Ils ne servent que dans la
 * page, sur une liste déjà lue : rien de la recherche ne quitte l'interface, ni dans une adresse, ni dans un corps.
 */

/** La longueur la plus grande du texte cherché. */
export const RECHERCHE_AU_PLUS = 200;

/** Les périodes d'un filtre par date : toutes, ou les derniers jours, aujourd'hui compris. */
export type Periode = "toutes" | "7" | "30" | "90";

/** Les périodes, dans l'ordre où un filtre les propose. */
export const PERIODES: readonly Periode[] = ["toutes", "7", "30", "90"];

/** Les derniers jours, en toutes lettres ; « toutes » se dit dans les mots de chaque écran. */
export const LIBELLES_DES_DERNIERS_JOURS: Record<Exclude<Periode, "toutes">, string> = {
  "7": "Ces 7 derniers jours",
  "30": "Ces 30 derniers jours",
  "90": "Ces 90 derniers jours",
};

/**
 * Juge si des champs répondent au texte cherché : chacun de ses mots, sans accents, majuscules ni blancs, se trouve dans
 * l'un d'eux. Un texte vide ne restreint rien.
 */
export function rechercher(texte: string): (champs: readonly string[]) => boolean {
  const mots = simplifier(texte).split(" ").filter((mot) => mot.length > 0);
  return (champs) => {
    const simplifies = champs.map(simplifier);
    return mots.every((mot) => simplifies.some((champ) => champ.includes(mot)));
  };
}

/** Juge si un instant de l'API, en UTC, tombe dans la période : son jour local est l'un des derniers, aujourd'hui compris. */
export function situerDansLaPeriode(periode: Periode, maintenant: Date): (instant: string) => boolean {
  if (periode === "toutes") {
    return () => true;
  }

  const depuis = premierJour(maintenant, Number(periode));
  return (instant) => jourDeLEnvoi(instant) >= depuis;
}

// Le premier jour local d'une période de n jours qui finit aujourd'hui : « 7 derniers jours » commence six jours avant.
function premierJour(maintenant: Date, jours: number): string {
  const debut = new Date(maintenant.getFullYear(), maintenant.getMonth(), maintenant.getDate() - (jours - 1), 12);
  return jourDeLEnvoi(debut.toISOString());
}
