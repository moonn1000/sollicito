import { fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { expect, test, vi } from "vitest";
import type { ClientDeLApi } from "../api/clientDeLApi.ts";
import { clientSimule, comptesDuSuiviFictifs, compteRenduDuSuiviFictif, ligneDuSuiviFictive } from "../tests/clientSimule.ts";
import { ImportDuSuivi } from "./ImportDuSuivi.tsx";
import { AUCUN_FILTRE } from "./filtres.ts";
import { TableauDeBord } from "./TableauDeBord.tsx";

const PIEGE = "<img src=x onerror=alert(1)><script>alert('fictif')</script><b>gras</b>";

// Un aperçu, à l'en-tête français, qui passe par chaque sort : à importer, piégée, doublons possibles, déjà enregistrée,
// en double, pas envoyée, invalide.
const APERCU = compteRenduDuSuiviFictif({
  lignes: [
    ligneDuSuiviFictive({ ligne: 3, entreprise: PIEGE, poste: `=HYPERLINK("http://exemple.invalid")`, statut: "Acceptee" }),
    ligneDuSuiviFictive({
      ligne: 4,
      sort: "doublonPossible",
      envoyeeLe: "2026-11-03T23:00:00Z",
      doublons: [{ id: 7, envoyeeLe: "2026-11-01T09:00:00Z" }],
      nombreDeDoublons: 3,
      lignesDuFichier: [],
      nombreDeLignesDuFichier: 0,
    }),
    ligneDuSuiviFictive({ ligne: 5, sort: "doublonPossible", poste: "Brasseur", doublons: [], nombreDeDoublons: 0, lignesDuFichier: [3], nombreDeLignesDuFichier: 1 }),
    ligneDuSuiviFictive({ ligne: 6, sort: "dejaEnregistree", trouvee: { id: 9, envoyeeLe: "2026-11-02T23:00:00Z" } }),
    ligneDuSuiviFictive({ ligne: 7, sort: "enDouble", ligneDOrigine: 3 }),
    ligneDuSuiviFictive({ ligne: 8, sort: "pasEnvoyee", entreprise: null, poste: null, envoyeeLe: null, statut: null }),
    ligneDuSuiviFictive({
      ligne: 9,
      sort: "invalide",
      entreprise: null,
      poste: null,
      envoyeeLe: null,
      statut: null,
      refus: { date: ["La date s'écrit AAAA-MM-JJ, par exemple 2026-06-20."], role: ["Le poste est requis."] },
    }),
    ligneDuSuiviFictive({ ligne: 10, sort: "invalide", entreprise: null, poste: null, envoyeeLe: null, statut: null, refus: { ligne: ["La ligne n'a pas autant de cellules que l'en-tête."] } }),
  ],
  comptes: comptesDuSuiviFictifs({ lignes: 8, aImporter: 1, dejaEnregistrees: 1, enDouble: 1, doublonsPossibles: 2, pasEnvoyees: 1, invalides: 2 }),
  colonnes: { date: "Date", company: "Entreprise", role: "Rôle", status: "Statut" },
});

function fichier(contenu = "| Date | Company | Role | Status |\n|---|---|---|---|\n", nom = "applications.md"): File {
  return new File([contenu], nom, { type: "text/markdown" });
}

function afficher(client: ClientDeLApi = clientSimule({ examinerUnSuiviCareerOps: vi.fn(async () => ({ issue: "lu" as const, compteRendu: APERCU })) })) {
  const revenir = vi.fn();
  const ouvrirLaCandidature = vi.fn();
  render(<ImportDuSuivi client={client} revenir={revenir} ouvrirLaCandidature={ouvrirLaCandidature} />);
  return { client, revenir, ouvrirLaCandidature };
}

function choisir(choisi: File) {
  fireEvent.change(screen.getByLabelText("Fichier applications.md"), { target: { files: [choisi] } });
}

// La rangée du tableau de ce numéro de ligne.
function rangee(ligne: number): HTMLElement {
  const trouvee = screen.getAllByRole("row").find((candidate) => candidate.querySelector("td")?.textContent === String(ligne));
  if (trouvee === undefined) {
    throw new Error(`Aucune rangée pour la ligne ${ligne}.`);
  }

  return trouvee;
}

test("l'écran dit le format aux deux en-têtes et les statuts, et propose de choisir le fichier applications.md", () => {
  afficher();

  expect(screen.getByRole("heading", { level: 2, name: "Importer votre suivi career-ops" })).toBeDefined();
  expect(screen.getByText(/ou Date, Entreprise, Rôle et Statut\. Les autres colonnes ne sont pas lues/)).toBeDefined();
  expect(screen.getByText(/Evaluated, SKIP et Discarded ne sont pas importés : rien ne dit que la candidature est partie\./)).toBeDefined();
  const champ = screen.getByLabelText<HTMLInputElement>("Fichier applications.md");
  expect(champ.type).toBe("file");
  expect(champ.accept).toBe(".md,text/markdown");
});

test("la page envoie les octets du fichier, et rien d'autre : ni son nom, ni son chemin", async () => {
  const { client } = afficher();

  choisir(fichier("| Date | Company | Role | Status |\n", "C:\\Users\\Compte.Fictif\\career-ops\\data\\applications.md"));

  await waitFor(() => expect(client.examinerUnSuiviCareerOps).toHaveBeenCalledOnce());
  const [contenu, ...reste] = vi.mocked(client.examinerUnSuiviCareerOps).mock.calls[0];
  expect(reste).toEqual([]);
  expect(new TextDecoder().decode(contenu)).toBe("| Date | Company | Role | Status |\n");
});

test("l'aperçu montre les comptes et le sort de chaque ligne, cellules piégées affichées en texte", async () => {
  afficher();

  choisir(fichier());

  expect(await screen.findByRole("heading", { level: 3, name: "Aperçu : rien n'est encore importé." })).toBeDefined();
  for (const compte of [
    "1 candidature à importer",
    "1 déjà enregistrée : écartée",
    "1 en double dans le fichier : écartée",
    "2 doublons possibles : importés seulement si vous les gardez",
    "1 pas envoyée : non importée",
    "2 lignes invalides : non importées",
  ]) {
    expect(screen.getByText(compte)).toBeDefined();
  }

  expect(within(rangee(3)).getByText(PIEGE)).toBeDefined();
  expect(within(rangee(3)).getByText("Acceptée")).toBeDefined();
  expect(within(rangee(3)).getByText("03/11/2026")).toBeDefined();
  expect(document.querySelector("img, script, b")).toBeNull();
  expect(within(rangee(4)).getByText("Doublon possible : même entreprise et même poste, envoyée un autre jour")).toBeDefined();
  expect(within(rangee(4)).getByText("et 2 autres")).toBeDefined();
  expect(within(rangee(6)).getByText("Déjà enregistrée")).toBeDefined();
  expect(within(rangee(7)).getByText("En double dans le fichier, ligne 3")).toBeDefined();
  expect(within(rangee(8)).getByText("Pas envoyée")).toBeDefined();
  expect(within(rangee(9)).getByText("colonne Date : La date s'écrit AAAA-MM-JJ, par exemple 2026-06-20.")).toBeDefined();
  expect(within(rangee(9)).getByText("colonne Rôle : Le poste est requis.")).toBeDefined();
  expect(within(rangee(10)).getByText("La ligne n'a pas autant de cellules que l'en-tête.")).toBeDefined();
});

test("les liens mènent à la candidature en base, et à la ligne d'avant du fichier, sans quitter l'aperçu", async () => {
  const { ouvrirLaCandidature } = afficher();
  choisir(fichier());
  await screen.findByRole("heading", { level: 3, name: "Aperçu : rien n'est encore importé." });

  fireEvent.click(within(rangee(5)).getByRole("button", { name: "la ligne 3 du fichier" }));
  expect(document.activeElement).toBe(rangee(3));
  expect(ouvrirLaCandidature).not.toHaveBeenCalled();

  fireEvent.click(within(rangee(4)).getByRole("button", { name: "Voir la candidature envoyée le 01/11/2026" }));
  expect(ouvrirLaCandidature).toHaveBeenCalledWith(7);
  fireEvent.click(within(rangee(6)).getByRole("button", { name: "Voir la candidature envoyée le 03/11/2026" }));
  expect(ouvrirLaCandidature).toHaveBeenLastCalledWith(9);
});

test("chaque doublon possible gardé s'ajoute au compte, et l'import n'envoie que les lignes gardées, puis rend compte", async () => {
  const { client, ouvrirLaCandidature, revenir } = afficher();
  choisir(fichier());
  await screen.findByRole("heading", { level: 3, name: "Aperçu : rien n'est encore importé." });
  expect(screen.getByRole("button", { name: "Importer 1 candidature" })).toBeDefined();

  fireEvent.click(screen.getByRole("checkbox", { name: "Importer quand même la ligne 5" }));
  fireEvent.click(screen.getByRole("checkbox", { name: "Importer quand même la ligne 4" }));
  fireEvent.click(screen.getByRole("button", { name: "Importer 3 candidatures" }));

  expect(await screen.findByRole("heading", { level: 3, name: "Compte rendu" })).toBeDefined();
  expect(vi.mocked(client.importerUnSuiviCareerOps).mock.calls[0][1]).toEqual([4, 5]);
  expect(screen.getByRole("status").textContent).toBe("1 candidature importée.");
  expect(screen.getByText("La base a changé depuis l'aperçu : voici ce qui a été fait.")).toBeDefined();
  fireEvent.click(screen.getByRole("button", { name: "Voir la candidature importée de la ligne 3" }));
  expect(ouvrirLaCandidature).toHaveBeenCalledWith(31);
  fireEvent.click(screen.getByRole("button", { name: "Revenir au tableau de bord" }));
  expect(revenir).toHaveBeenCalledOnce();
});

test("sans rien à importer, l'écran le dit et le bouton reste inactif", async () => {
  afficher(
    clientSimule({
      examinerUnSuiviCareerOps: vi.fn(async () => ({
        issue: "lu" as const,
        compteRendu: compteRenduDuSuiviFictif({
          lignes: [ligneDuSuiviFictive({ sort: "pasEnvoyee", entreprise: null, poste: null, envoyeeLe: null, statut: null })],
          comptes: comptesDuSuiviFictifs({ aImporter: 0, pasEnvoyees: 1 }),
        }),
      })),
    }),
  );

  choisir(fichier());

  expect(await screen.findByText("Aucune candidature à importer.")).toBeDefined();
  expect(screen.getByRole<HTMLButtonElement>("button", { name: "Importer" }).disabled).toBe(true);
});

test("un fichier de plus de 4 Mo est refusé avant d'être lu", async () => {
  const { client } = afficher();

  choisir(new File([new Uint8Array(4 * 1024 * 1024 + 1)], "applications.md"));

  expect((await screen.findByRole("alert")).textContent).toBe("Le fichier dépasse 4 Mo.");
  expect(client.examinerUnSuiviCareerOps).not.toHaveBeenCalled();
});

test("un fichier refusé le dit, par le motif de l'API", async () => {
  const refuse = "Le fichier ne contient aucun tableau dont l'en-tête nomme les colonnes Date, Company, Role et Status, ou Date, Entreprise, Rôle et Statut.";
  afficher(clientSimule({ examinerUnSuiviCareerOps: vi.fn(async () => ({ issue: "refuse" as const, motif: refuse })) }));
  choisir(fichier());
  expect((await screen.findByRole("alert")).textContent).toBe(refuse);
});

test("une copie impossible avant l'import le dit : rien n'est importé", async () => {
  afficher(clientSimule({ importerUnSuiviCareerOps: vi.fn(async () => ({ issue: "copieImpossible" as const })) }));
  choisir(fichier());
  fireEvent.click(await screen.findByRole("button", { name: "Importer 1 candidature" }));
  expect((await screen.findByRole("alert")).textContent).toBe(
    "Sollicito n'a pas pu copier votre base avant l'import : rien n'a été importé. Réessayez dans un instant ; si l'erreur revient, vérifiez la place libre sur le disque.",
  );
});

test("un examen qui échoue le dit", async () => {
  afficher(clientSimule({ examinerUnSuiviCareerOps: vi.fn(async () => Promise.reject(new Error("Panne fictive."))) }));
  choisir(fichier());
  expect((await screen.findByRole("alert")).textContent).toBe(
    "Le fichier n'a pas pu être examiné. Réessayez ; si l'erreur revient, fermez Sollicito, puis relancez-le.",
  );
});

test("le tableau de bord ouvre l'import du suivi", () => {
  const importerUnSuivi = vi.fn();
  render(<TableauDeBord client={clientSimule()} filtres={AUCUN_FILTRE} changerLesFiltres={vi.fn()} nouvelleCandidature={vi.fn()} ouvrirLaFiche={vi.fn()} importerUnSuivi={importerUnSuivi} />);

  fireEvent.click(screen.getByRole("button", { name: "Importer depuis career-ops…" }));

  expect(importerUnSuivi).toHaveBeenCalledOnce();
});

test("pendant l'examen, l'écran le dit", () => {
  afficher(clientSimule({ examinerUnSuiviCareerOps: vi.fn(() => new Promise<never>(() => {})) }));

  choisir(fichier());

  expect(screen.getByRole("status").textContent).toBe("Examen du fichier…");
});

test("un import qui échoue, ou que l'API refuse, le dit : rien n'est importé", async () => {
  afficher(clientSimule({ importerUnSuiviCareerOps: vi.fn(async () => Promise.reject(new Error("Panne fictive."))) }));
  choisir(fichier());
  fireEvent.click(await screen.findByRole("button", { name: "Importer 1 candidature" }));
  expect((await screen.findByRole("alert")).textContent).toBe(
    "L'import n'a pas pu se faire : rien n'a été importé. Réessayez ; si l'erreur revient, fermez Sollicito, puis relancez-le.",
  );
});

test("un fichier refusé à l'import ajoute que rien n'a été importé", async () => {
  afficher(clientSimule({ importerUnSuiviCareerOps: vi.fn(async () => ({ issue: "refuse" as const, motif: "Le fichier dépasse 4 Mo." })) }));
  choisir(fichier());
  fireEvent.click(await screen.findByRole("button", { name: "Importer 1 candidature" }));
  expect((await screen.findByRole("alert")).textContent).toBe("Le fichier dépasse 4 Mo. Rien n'a été importé.");
});

test("le compte rendu dit ce que Sollicito a fait de chaque ligne, doublon gardé et doublon écarté compris", async () => {
  const fait = compteRenduDuSuiviFictif({
    lignes: [
      ligneDuSuiviFictive({ ligne: 3, sort: "importee", candidature: 31, doublons: [], lignesDuFichier: [4], nombreDeDoublons: 0, nombreDeLignesDuFichier: 1 }),
      ligneDuSuiviFictive({ ligne: 4, sort: "doublonPossible", doublons: [], lignesDuFichier: [3], nombreDeDoublons: 0, nombreDeLignesDuFichier: 1 }),
    ],
    comptes: comptesDuSuiviFictifs({ lignes: 2, aImporter: 0, importees: 1, doublonsPossibles: 1 }),
  });
  afficher(clientSimule({ importerUnSuiviCareerOps: vi.fn(async () => ({ issue: "lu" as const, compteRendu: fait })) }));
  choisir(fichier());
  fireEvent.click(await screen.findByRole("button", { name: "Importer 1 candidature" }));

  expect(await screen.findByRole("table", { name: "Ce que Sollicito a fait de chaque ligne." })).toBeDefined();
  expect(screen.getByText("1 candidature importée")).toBeDefined();
  expect(screen.getByText("1 doublon possible non gardé : écarté")).toBeDefined();
  expect(within(rangee(3)).getByText("Importée : doublon possible gardé")).toBeDefined();
  expect(within(rangee(4)).getByText("Écartée : doublon possible non gardé")).toBeDefined();
});
