import { useEffect, useState } from "react";

/** De quoi trouver, une fois la page à jour, un élément qui peut prendre le focus. */
export type CibleDuFocus = () => HTMLElement | null | undefined;

/**
 * Rend le focus à la fin d'un geste (#189), quand la page l'a laissé tomber : le bouton cliqué s'est retiré, ou s'est
 * rendu inactif le temps de sa requête. Les cibles s'essaient dans l'ordre : une cible absente ou inactive passe la main
 * à la suivante. Un focus que l'utilisateur a déjà porté ailleurs n'est pas repris, et la page ne défile pas : il a pu
 * descendre pendant la requête.
 */
export function useRetourDuFocus(): (...cibles: CibleDuFocus[]) => void {
  const [demande, setDemande] = useState<{ cibles: CibleDuFocus[] }>();

  useEffect(() => {
    for (const cible of demande?.cibles ?? []) {
      if (document.activeElement !== null && document.activeElement !== document.body) {
        return;
      }

      cible()?.focus({ preventScroll: true });
    }
  }, [demande]);

  return (...cibles) => setDemande({ cibles });
}

/**
 * Une Entrée maintenue n'agit qu'une fois (#189) : le focus rendu tombe sur un bouton, que la répétition actionnerait
 * aussitôt, jusqu'à confirmer une suppression. Un texte de plusieurs lignes garde ses retours à la ligne répétés.
 */
export function useEntreeSansRepetition(): void {
  useEffect(() => {
    const retenir = (evenement: KeyboardEvent) => {
      if (evenement.repeat && evenement.key === "Enter" && !(evenement.target instanceof HTMLTextAreaElement)) {
        evenement.preventDefault();
      }
    };
    document.addEventListener("keydown", retenir, true);
    return () => document.removeEventListener("keydown", retenir, true);
  }, []);
}
