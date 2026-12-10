import { describe, expect, test } from "vitest";
import type { Candidature } from "../api/clientDeLApi.ts";
import { candidatureFictive } from "../tests/clientSimule.ts";
import { AUCUN_FILTRE, compterLesCandidatures, filtreActif, filtrerLesCandidatures, type FiltresDesCandidatures } from "./filtres.ts";

// Le 18/11/2026 à 14:30, heure de Bruxelles.
const MAINTENANT = new Date("2026-11-18T13:30:00Z");

const CANDIDATURES = [
  candidatureFictive({ id: 4, entreprise: { id: 1, nom: "Lumière Verte SA" }, poste: "Développeuse .NET", envoyeeLe: "2026-11-18T09:00:00Z" }),
  candidatureFictive({ id: 3, entreprise: { id: 2, nom: "Brasserie Lune Rousse" }, poste: "Comptable", envoyeeLe: "2026-11-01T09:00:00Z", statut: "Entretien" }),
  candidatureFictive({ id: 2, entreprise: { id: 1, nom: "Lumière Verte SA" }, poste: "Comptable", envoyeeLe: "2026-09-01T09:00:00Z", statut: "Refusee" }),
  candidatureFictive({ id: 1, entreprise: { id: 3, nom: "Atelier Fictif" }, poste: "Couturière", envoyeeLe: "2026-03-27T22:30:00Z", statut: "SansReponse" }),
];

function trouver(filtres: Partial<FiltresDesCandidatures>, candidatures: Candidature[] = CANDIDATURES, maintenant = MAINTENANT) {
  return filtrerLesCandidatures(candidatures, { ...AUCUN_FILTRE, ...filtres }, maintenant).map((candidature) => candidature.id);
}

// Les candidatures que garde la période, parmi une par instant d'envoi, dans l'ordre des instants.
function gardees(periode: FiltresDesCandidatures["periode"], maintenant: string, ...instants: string[]) {
  const candidatures = instants.map((envoyeeLe, rang) => candidatureFictive({ id: rang, envoyeeLe }));
  return trouver({ periode }, candidatures, new Date(maintenant)).map((rang) => instants[rang]);
}

test("sans filtre, toutes les candidatures restent, dans l'ordre de l'API", () => {
  expect(trouver({})).toEqual([4, 3, 2, 1]);
});

describe("le texte cherché", () => {
  test.each([
    ["un mot de l'entreprise", "brasserie", [3]],
    ["un mot du poste", "comptable", [3, 2]],
    ["un mot dans chacun des deux", "comptable lumiere", [2]],
    ["sans accents ni majuscules, dans un sens", "DEVELOPPEUSE", [4]],
    ["ni dans l'autre, accents décomposés compris", "coutúrie\u0300re", [1]],
    ["sans compter les blancs, l'espace insécable compris", "  lune\u00a0  rousse ", [3]],
    ["un morceau de mot", "coutu", [1]],
    ["un mot absent des deux", "comptable atelier", []],
    ["un statut ne se cherche pas par le texte", "entretien", []],
    ["des blancs seuls ne restreignent rien", "   ", [4, 3, 2, 1]],
    ["un texte se lit tel quel, pas comme un motif", ".net", [4]],
    ["ni comme un motif qui prendrait tout", ".*", []],
  ])("%s", (_cas, texte, attendues) => {
    expect(trouver({ texte })).toEqual(attendues);
  });
});

test("un statut choisi ne garde que les candidatures de ce statut", () => {
  expect(trouver({ statut: "Entretien" })).toEqual([3]);
  expect(trouver({ statut: "Envoyee" })).toEqual([4]);
  expect(trouver({ statut: "Acceptee" })).toEqual([]);
});

describe("la période d'envoi", () => {
  test("garde les 7, 30 ou 90 derniers jours, aujourd'hui compris", () => {
    expect(trouver({ periode: "7" })).toEqual([4]);
    expect(trouver({ periode: "30" })).toEqual([4, 3]);
    expect(trouver({ periode: "90" })).toEqual([4, 3, 2]);
  });

  test("commence au jour local : un envoi du 12/11 à 00:30, encore le 11/11 en UTC, en est ; un du 11/11 à 23:30 n'en est pas", () => {
    expect(gardees("7", "2026-11-18T13:30:00Z", "2026-11-11T23:30:00Z", "2026-11-11T22:30:00Z")).toEqual(["2026-11-11T23:30:00Z"]);
  });

  test("finit aujourd'hui, en jour local : passé minuit à Bruxelles, elle a déjà avancé d'un jour", () => {
    // Le 19/11 à 00:30, encore le 18/11 en UTC : les sept derniers jours commencent le 13/11.
    expect(gardees("7", "2026-11-18T23:30:00Z", "2026-11-12T10:00:00Z", "2026-11-13T10:00:00Z")).toEqual(["2026-11-13T10:00:00Z"]);
  });

  test("compte des jours, pas des heures, à travers le passage à l'heure d'été", () => {
    // Le 29/03/2026 n'a que 23 heures. Le 31/03 à 00:30, six fois 24 heures ramènent au 24/03 à 23:30 ; les sept jours
    // commencent pourtant le 25/03 à minuit.
    expect(gardees("7", "2026-03-30T22:30:00Z", "2026-03-24T22:30:00Z", "2026-03-24T23:30:00Z")).toEqual(["2026-03-24T23:30:00Z"]);
  });
});

test("les filtres se combinent : une candidature répond à tous", () => {
  expect(trouver({ texte: "comptable", statut: "Entretien" })).toEqual([3]);
  expect(trouver({ texte: "comptable", periode: "30" })).toEqual([3]);
  expect(trouver({ texte: "comptable", statut: "Refusee", periode: "30" })).toEqual([]);
  expect(trouver({ texte: "lumière", statut: "Refusee", periode: "90" })).toEqual([2]);
});

test("un filtre est actif dès qu'il est posé, texte de blancs compris", () => {
  expect(filtreActif(AUCUN_FILTRE)).toBe(false);
  expect(filtreActif({ ...AUCUN_FILTRE, texte: " " })).toBe(true);
  expect(filtreActif({ ...AUCUN_FILTRE, statut: "Retiree" })).toBe(true);
  expect(filtreActif({ ...AUCUN_FILTRE, periode: "90" })).toBe(true);
});

test("le compte dit combien de candidatures se voient, sur combien", () => {
  expect(compterLesCandidatures(12, 12)).toBe("12 candidatures");
  expect(compterLesCandidatures(1, 1)).toBe("1 candidature");
  expect(compterLesCandidatures(3, 12)).toBe("3 candidatures sur 12");
  expect(compterLesCandidatures(1, 12)).toBe("1 candidature sur 12");
  expect(compterLesCandidatures(0, 12)).toBe("0 candidature sur 12");
});
