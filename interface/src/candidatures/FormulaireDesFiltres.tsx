import { useRef } from "react";
import type { StatutDeCandidature } from "../api/clientDeLApi.ts";
import { LIBELLES_DES_DERNIERS_JOURS, PERIODES, RECHERCHE_AU_PLUS, type Periode } from "../filtres/filtres.ts";
import { LIBELLES_DES_STATUTS } from "./affichage.ts";
import { AUCUN_FILTRE, filtreActif, type FiltresDesCandidatures } from "./filtres.ts";

const STATUTS = Object.keys(LIBELLES_DES_STATUTS) as StatutDeCandidature[];

/** La recherche et les filtres des candidatures, au tableau de bord (#29) : chaque changement agit aussitôt. */
export function FormulaireDesFiltres({
  filtres,
  changerLesFiltres,
}: {
  filtres: FiltresDesCandidatures;
  changerLesFiltres: (filtres: FiltresDesCandidatures) => void;
}) {
  const recherche = useRef<HTMLInputElement>(null);
  const changer = (modification: Partial<FiltresDesCandidatures>) => changerLesFiltres({ ...filtres, ...modification });

  // Le bouton disparaît au clic : le focus va à la recherche, au lieu de repartir du haut de la page.
  const effacer = () => {
    changerLesFiltres(AUCUN_FILTRE);
    recherche.current?.focus();
  };

  return (
    <form className="filtres-de-la-liste" role="search" aria-label="Filtrer les candidatures" onSubmit={(evenement) => evenement.preventDefault()}>
      <div className="champ">
        <label htmlFor="recherche-des-candidatures">Rechercher</label>
        <input
          id="recherche-des-candidatures"
          ref={recherche}
          type="search"
          autoComplete="off"
          spellCheck={false}
          maxLength={RECHERCHE_AU_PLUS}
          aria-describedby="recherche-des-candidatures-aide"
          value={filtres.texte}
          onChange={(evenement) => changer({ texte: evenement.target.value })}
        />
        <p className="aide" id="recherche-des-candidatures-aide">
          Dans l'entreprise et le poste.
        </p>
      </div>
      <div className="champ">
        <label htmlFor="statut-des-candidatures">Statut</label>
        <select
          id="statut-des-candidatures"
          value={filtres.statut}
          onChange={(evenement) => changer({ statut: evenement.target.value as FiltresDesCandidatures["statut"] })}
        >
          <option value="tous">Tous les statuts</option>
          {STATUTS.map((statut) => (
            <option key={statut} value={statut}>
              {LIBELLES_DES_STATUTS[statut]}
            </option>
          ))}
        </select>
      </div>
      <div className="champ">
        <label htmlFor="periode-des-candidatures">Date d'envoi</label>
        <select
          id="periode-des-candidatures"
          value={filtres.periode}
          onChange={(evenement) => changer({ periode: evenement.target.value as Periode })}
        >
          {PERIODES.map((periode) => (
            <option key={periode} value={periode}>
              {periode === "toutes" ? "Toutes les dates" : LIBELLES_DES_DERNIERS_JOURS[periode]}
            </option>
          ))}
        </select>
      </div>
      {filtreActif(filtres) && (
        <div className="actions">
          <button type="button" className="secondaire" onClick={effacer}>
            Effacer les filtres
          </button>
        </div>
      )}
    </form>
  );
}
