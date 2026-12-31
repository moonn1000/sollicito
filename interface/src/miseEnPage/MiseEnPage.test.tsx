import { render, screen } from "@testing-library/react";
import { expect, test } from "vitest";
import { MiseEnPage } from "./MiseEnPage.tsx";

test("les icônes de la navigation ne changent pas le nom de ses boutons, et les lecteurs d'écran les ignorent", () => {
  const { container } = render(<MiseEnPage ecran={{ nom: "offres" }} naviguer={() => undefined} etatDeLaConnexion="Connectée." />);

  for (const nom of ["Nouvelle candidature", "Tableau de bord", "Offres", "Réglages"]) {
    expect(screen.getByRole("button", { name: nom })).toBeDefined();
  }
  const icones = [...container.querySelectorAll("svg")];
  expect(icones).toHaveLength(4);
  expect(icones.every((icone) => icone.getAttribute("aria-hidden") === "true")).toBe(true);
});

test("l'entrée de l'écran ouvert, et elle seule, se dit courante", () => {
  render(<MiseEnPage ecran={{ nom: "saisie" }} naviguer={() => undefined} etatDeLaConnexion="Connectée." />);

  expect(screen.getAllByRole("button").filter((bouton) => bouton.getAttribute("aria-current") === "page").map((bouton) => bouton.textContent)).toEqual(["Nouvelle candidature"]);
});
