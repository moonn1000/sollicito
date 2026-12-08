import { expect, test } from "vitest";
import { comptesDuSuiviFictifs, ligneDuSuiviFictive } from "../tests/clientSimule.ts";
import {
  annonceDeLImportDuSuivi,
  autresDoublons,
  boutonDeLImportDuSuivi,
  decrireLesComptesDuSuivi,
  decrireLesMotifsDuSuivi,
  decrireLeSortDuSuivi,
  jourDEnvoiEnChiffres,
  lienVersLaCandidature,
} from "./affichageDeLImportDuSuivi.ts";

const UN_DE_CHAQUE = comptesDuSuiviFictifs({ aImporter: 1, importees: 1, dejaEnregistrees: 1, enDouble: 1, doublonsPossibles: 1, pasEnvoyees: 1, invalides: 1 });
const DEUX_DE_CHAQUE = comptesDuSuiviFictifs({ aImporter: 2, importees: 2, dejaEnregistrees: 2, enDouble: 2, doublonsPossibles: 2, pasEnvoyees: 2, invalides: 2 });

test("à l'aperçu, les comptes se disent au singulier, au pluriel, et sans les comptes nuls", () => {
  expect(decrireLesComptesDuSuivi(comptesDuSuiviFictifs({ aImporter: 0 }), "apercu")).toEqual(["Aucune candidature à importer"]);
  expect(decrireLesComptesDuSuivi(UN_DE_CHAQUE, "apercu")).toEqual([
    "1 candidature à importer",
    "1 déjà enregistrée : écartée",
    "1 en double dans le fichier : écartée",
    "1 doublon possible : importé seulement si vous le gardez",
    "1 pas envoyée : non importée",
    "1 ligne invalide : non importée",
  ]);
  expect(decrireLesComptesDuSuivi(DEUX_DE_CHAQUE, "apercu")).toEqual([
    "2 candidatures à importer",
    "2 déjà enregistrées : écartées",
    "2 en double dans le fichier : écartées",
    "2 doublons possibles : importés seulement si vous les gardez",
    "2 pas envoyées : non importées",
    "2 lignes invalides : non importées",
  ]);
});

test("après l'import, les comptes disent ce qui a été fait, doublons non gardés compris", () => {
  expect(decrireLesComptesDuSuivi(comptesDuSuiviFictifs({ aImporter: 0, importees: 0 }), "import")).toEqual(["Aucune candidature importée"]);
  expect(decrireLesComptesDuSuivi(UN_DE_CHAQUE, "import")).toEqual([
    "1 candidature importée",
    "1 déjà enregistrée : écartée",
    "1 en double dans le fichier : écartée",
    "1 doublon possible non gardé : écarté",
    "1 pas envoyée : non importée",
    "1 ligne invalide : non importée",
  ]);
  expect(decrireLesComptesDuSuivi(DEUX_DE_CHAQUE, "import")).toContain("2 candidatures importées");
  expect(decrireLesComptesDuSuivi(DEUX_DE_CHAQUE, "import")).toContain("2 doublons possibles non gardés : écartés");
});

test("l'annonce et le bouton de l'import comptent les candidatures", () => {
  expect(annonceDeLImportDuSuivi(comptesDuSuiviFictifs({ importees: 0 }))).toBe("Aucune candidature importée.");
  expect(annonceDeLImportDuSuivi(comptesDuSuiviFictifs({ importees: 1 }))).toBe("1 candidature importée.");
  expect(annonceDeLImportDuSuivi(comptesDuSuiviFictifs({ importees: 3 }))).toBe("3 candidatures importées.");
  expect(boutonDeLImportDuSuivi(0)).toBe("Importer");
  expect(boutonDeLImportDuSuivi(1)).toBe("Importer 1 candidature");
  expect(boutonDeLImportDuSuivi(3)).toBe("Importer 3 candidatures");
});

test("le sort d'une ligne se dit à l'aperçu et après l'import", () => {
  expect(decrireLeSortDuSuivi(ligneDuSuiviFictive(), "apercu")).toBe("À importer");
  expect(decrireLeSortDuSuivi(ligneDuSuiviFictive({ sort: "importee" }), "import")).toBe("Importée");
  expect(decrireLeSortDuSuivi(ligneDuSuiviFictive({ sort: "importee", doublons: [], lignesDuFichier: [3] }), "import")).toBe("Importée : doublon possible gardé");
  expect(decrireLeSortDuSuivi(ligneDuSuiviFictive({ sort: "dejaEnregistree" }), "apercu")).toBe("Déjà enregistrée");
  expect(decrireLeSortDuSuivi(ligneDuSuiviFictive({ sort: "enDouble", ligneDOrigine: 4 }), "apercu")).toBe("En double dans le fichier, ligne 4");
  expect(decrireLeSortDuSuivi(ligneDuSuiviFictive({ sort: "doublonPossible" }), "apercu")).toBe("Doublon possible : même entreprise et même poste, envoyée un autre jour");
  expect(decrireLeSortDuSuivi(ligneDuSuiviFictive({ sort: "doublonPossible" }), "import")).toBe("Écartée : doublon possible non gardé");
  expect(decrireLeSortDuSuivi(ligneDuSuiviFictive({ sort: "pasEnvoyee" }), "apercu")).toBe("Pas envoyée");
  expect(decrireLeSortDuSuivi(ligneDuSuiviFictive({ sort: "invalide" }), "apercu")).toBe("Invalide");
});

test("une liste de doublons dit combien elle n'en montre pas, au singulier et au pluriel", () => {
  expect(autresDoublons(10, 11)).toBe("et 1 autre");
  expect(autresDoublons(10, 14)).toBe("et 4 autres");
  expect(autresDoublons(3, 3)).toBeUndefined();
  expect(autresDoublons(0, null)).toBeUndefined();
});

test("le lien vers une candidature dit son jour d'envoi en chiffres, dans le fuseau du poste", () => {
  expect(jourDEnvoiEnChiffres("2026-11-02T23:00:00Z")).toBe("03/11/2026");
  expect(lienVersLaCandidature({ id: 4, envoyeeLe: "2026-06-19T22:00:00Z" })).toBe("Voir la candidature envoyée le 20/06/2026");
});

test("un motif se dit sous le nom que l'en-tête donne à sa colonne, celui d'une ligne mal formée seul", () => {
  const ligne = ligneDuSuiviFictive({
    sort: "invalide",
    refus: { company: ["Le nom de l'entreprise est requis."], status: ["Ce statut de career-ops n'a pas d'équivalent dans Sollicito."] },
  });
  expect(decrireLesMotifsDuSuivi(ligne, { date: "Date", company: "Entreprise", role: "Rôle", status: "Statut" })).toEqual([
    "colonne Entreprise : Le nom de l'entreprise est requis.",
    "colonne Statut : Ce statut de career-ops n'a pas d'équivalent dans Sollicito.",
  ]);
  expect(
    decrireLesMotifsDuSuivi(ligneDuSuiviFictive({ sort: "invalide", refus: { ligne: ["La ligne n'a pas autant de cellules que l'en-tête."] } }), {
      date: "Date",
      company: "Company",
      role: "Role",
      status: "Status",
    }),
  ).toEqual(["La ligne n'a pas autant de cellules que l'en-tête."]);
});
