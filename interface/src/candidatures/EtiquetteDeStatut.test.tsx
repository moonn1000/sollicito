import { render, screen } from "@testing-library/react";
import { expect, test } from "vitest";
import type { StatutDeCandidature } from "../api/clientDeLApi.ts";
import { LIBELLES_DES_STATUTS } from "./affichage.ts";
import { EtiquetteDeStatut } from "./EtiquetteDeStatut.tsx";

test.each(Object.entries(LIBELLES_DES_STATUTS) as [StatutDeCandidature, string][])(
  "l'étiquette du statut %s le dit en toutes lettres, et porte de quoi le colorer",
  (statut, libelle) => {
    render(<EtiquetteDeStatut statut={statut} />);

    expect(screen.getByText(libelle).getAttribute("data-statut")).toBe(statut);
  },
);
