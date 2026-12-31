import type { StatutDeCandidature } from "../api/clientDeLApi.ts";
import { LIBELLES_DES_STATUTS } from "./affichage.ts";

/** Le statut d'une candidature, en étiquette de couleur : le texte dit toujours le statut, la couleur aide à le repérer. */
export function EtiquetteDeStatut({ statut }: { statut: StatutDeCandidature }) {
  return (
    <span className="statut" data-statut={statut}>
      {LIBELLES_DES_STATUTS[statut] ?? statut}
    </span>
  );
}
