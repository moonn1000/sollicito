const TRACES = {
  plus: "M10 4.5v11M4.5 10h11",
  tableau: "M4.5 3.5h3a1 1 0 0 1 1 1v5a1 1 0 0 1-1 1h-3a1 1 0 0 1-1-1v-5a1 1 0 0 1 1-1zM12.5 3.5h3a1 1 0 0 1 1 1v1.5a1 1 0 0 1-1 1h-3a1 1 0 0 1-1-1V4.5a1 1 0 0 1 1-1zM12.5 9.5h3a1 1 0 0 1 1 1v5a1 1 0 0 1-1 1h-3a1 1 0 0 1-1-1v-5a1 1 0 0 1 1-1zM4.5 13h3a1 1 0 0 1 1 1v1.5a1 1 0 0 1-1 1h-3a1 1 0 0 1-1-1V14a1 1 0 0 1 1-1z",
  offres: "M4.5 6.5h11a1.5 1.5 0 0 1 1.5 1.5v6.5a1.5 1.5 0 0 1-1.5 1.5h-11A1.5 1.5 0 0 1 3 14.5V8a1.5 1.5 0 0 1 1.5-1.5zM7.5 6.5V5A1.5 1.5 0 0 1 9 3.5h2A1.5 1.5 0 0 1 12.5 5v1.5M3 10.75h14",
  reglages: "M3.5 6.5h6M14.5 6.5h2M3.5 13.5h2M10.5 13.5h6M12 4.25a2.25 2.25 0 1 1 0 4.5 2.25 2.25 0 0 1 0-4.5zM8 11.25a2.25 2.25 0 1 1 0 4.5 2.25 2.25 0 0 1 0-4.5z",
  retour: "M16 10H4.5M9 5.5 4.5 10 9 14.5",
} as const;

export type NomDIcone = keyof typeof TRACES;

/**
 * Une icône de l'interface, dessinée pour Sollicito : un trait de 1,5 dans un carré de 20, à la couleur du texte. Elle
 * accompagne toujours un libellé et n'ajoute rien à ce qu'il dit : les lecteurs d'écran l'ignorent.
 */
export function Icone({ nom }: { nom: NomDIcone }) {
  return (
    <svg className="icone" viewBox="0 0 20 20" aria-hidden="true" focusable="false">
      <path d={TRACES[nom]} />
    </svg>
  );
}
