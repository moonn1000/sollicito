import { useEffect, useState } from "react";

/** De quoi trouver, une fois la page à jour, un élément qui peut prendre le focus. */
export type CibleDuFocus = () => HTMLElement | null | undefined;

/**
 * Rend le focus à la fin d'un geste (#189), quand la page l'a laissé tomber : le bouton cliqué s'est retiré, ou s'est
 * rendu inactif le temps de sa requête. Les cibles s'essaient dans l'ordre : une cible absente ou inactive passe la main
 * à la suivante. Un focus que l'utilisateur a déjà porté ailleurs n'est pas repris.
 */
export function useRetourDuFocus(): (...cibles: CibleDuFocus[]) => void {
  const [demande, setDemande] = useState<{ cibles: CibleDuFocus[] }>();

  useEffect(() => {
    for (const cible of demande?.cibles ?? []) {
      if (document.activeElement !== null && document.activeElement !== document.body) {
        return;
      }

      cible()?.focus();
    }
  }, [demande]);

  return (...cibles) => setDemande({ cibles });
}
