import { cleanup, render, screen } from "@testing-library/react";
import { expect, test } from "vitest";
import type { EtatDeLIA } from "../api/clientDeLApi.ts";
import { TEXTES_DU_PREMIER_JET } from "../relances/PremierJetParLIA.tsx";
import { clientSimule, etatDeLIAFictif } from "../tests/clientSimule.ts";
import { CarteDeLIA } from "./CarteDeLIA.tsx";
import { AIDES_DE_L_ESSAI, FOURNISSEURS, SectionDeLIA } from "./SectionDeLIA.tsx";

// Le modèle local (Ollama, #45) passe en V2 (#135) : aucun texte de l'écran ne le propose ni ne le promet.
const MODELE_LOCAL = /ollama|modèle local|modèle qui tourne|votre ordinateur/i;

const ETATS: [string, EtatDeLIA][] = [
  ["jamais choisie", etatDeLIAFictif({ choisi: false })],
  ["aucune IA", etatDeLIAFictif()],
  ["Claude sans clé", etatDeLIAFictif({ fournisseur: "Claude", cle: "Aucune" })],
  ["Claude avec sa clé", etatDeLIAFictif({ fournisseur: "Claude", cle: "Enregistree" })],
  ["Claude, clé illisible", etatDeLIAFictif({ fournisseur: "Claude", cle: "Illisible" })],
  ["OpenAI avec sa clé", etatDeLIAFictif({ fournisseur: "OpenAI", cle: "Enregistree" })],
  ["réglage illisible", etatDeLIAFictif({ reglageLisible: false })],
  ["réglages illisibles en entier", etatDeLIAFictif({ reglageLisible: false, fichierLisible: false })],
];

test.each(ETATS)("la section « IA » ne propose aucun modèle local : %s", async (_nom, etat) => {
  render(<SectionDeLIA client={clientSimule({ lireLEtatDeLIA: async () => etat })} />);

  expect(await screen.findByRole("group", { name: "Fournisseur" })).toBeDefined();
  expect(document.body.textContent).not.toMatch(MODELE_LOCAL);
  cleanup();
});

test("la carte du premier lancement ne promet aucun modèle local", async () => {
  render(<CarteDeLIA client={clientSimule({ lireLEtatDeLIA: async () => etatDeLIAFictif({ choisi: false }) })} choisirUneIA={() => {}} />);

  expect(await screen.findByRole("heading", { name: "Connecter une IA ?" })).toBeDefined();
  expect(document.body.textContent).not.toMatch(MODELE_LOCAL);
});

test("ni les choix, ni l'aide de l'essai, ni les raisons du premier jet ne nomment un modèle local", () => {
  expect(FOURNISSEURS.map((fournisseur) => fournisseur.valeur)).toEqual(["Aucun", "Claude", "OpenAI"]);
  expect(JSON.stringify([FOURNISSEURS, AIDES_DE_L_ESSAI, TEXTES_DU_PREMIER_JET])).not.toMatch(MODELE_LOCAL);
});
