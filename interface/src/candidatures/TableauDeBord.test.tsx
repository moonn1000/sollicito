import { fireEvent, render, screen, within } from "@testing-library/react";
import { useState, type ComponentProps } from "react";
import { expect, test, vi } from "vitest";
import type { Candidature, ClientDeLApi } from "../api/clientDeLApi.ts";
import { candidatureFictive, clientSimule, relanceSignaleeFictive } from "../tests/clientSimule.ts";
import { AUCUN_FILTRE } from "./filtres.ts";
import { TableauDeBord } from "./TableauDeBord.tsx";

// Les filtres tenus par un parent, comme l'application les garde le temps de la session.
function Tableau(proprietes: Omit<ComponentProps<typeof TableauDeBord>, "filtres" | "changerLesFiltres">) {
  const [filtres, setFiltres] = useState(AUCUN_FILTRE);
  return <TableauDeBord {...proprietes} filtres={filtres} changerLesFiltres={setFiltres} />;
}

function lignes() {
  return within(screen.getByRole("table")).getAllByRole("row").slice(1);
}

test("le tableau de bord liste les candidatures dans l'ordre de l'API, avec entreprise, poste, date d'envoi et statut", async () => {
  const client = clientSimule({
    listerLesCandidatures: async () => [
      candidatureFictive({ id: 3, entreprise: { id: 2, nom: "Les Amis du Parc ASBL" }, poste: "Animateur", envoyeeLe: "2026-11-18T13:30:00Z" }),
      candidatureFictive({ id: 2, entreprise: { id: 1, nom: "Lumière Verte SA" }, poste: "Comptable", envoyeeLe: "2026-07-01T12:30:00Z" }),
      candidatureFictive({ id: 1, entreprise: { id: 3, nom: "L’Atelier d’Ondine" }, poste: "Couturière", envoyeeLe: "2026-03-27T22:30:00Z" }),
    ],
  });

  render(<Tableau client={client} nouvelleCandidature={() => {}} ouvrirLaFiche={() => {}} />);

  expect(await screen.findByRole("table")).toBeDefined();
  expect(screen.getAllByRole("columnheader").map((entete) => entete.textContent)).toEqual([
    "Entreprise",
    "Poste",
    "Envoyée le",
    "Statut",
  ]);
  // Les instants UTC s'affichent à l'heure de Bruxelles, heure d'été comprise.
  expect(lignes().map((ligne) => within(ligne).getAllByRole("cell").map((cellule) => cellule.textContent))).toEqual([
    ["Les Amis du Parc ASBL", "Animateur", "18/11/2026 14:30", "Envoyée"],
    ["Lumière Verte SA", "Comptable", "01/07/2026 14:30", "Envoyée"],
    ["L’Atelier d’Ondine", "Couturière", "27/03/2026 23:30", "Envoyée"],
  ]);
});

test("les textes saisis s'affichent échappés, jamais comme du HTML", async () => {
  const client = clientSimule({
    listerLesCandidatures: async () => [
      candidatureFictive({
        entreprise: { id: 1, nom: '<img src="x" onerror="alert(1)"> & Fils' },
        poste: "<b>Développeuse</b><script>alert(2)</script>",
      }),
    ],
  });

  const { container } = render(<Tableau client={client} nouvelleCandidature={() => {}} ouvrirLaFiche={() => {}} />);

  const [ligne] = (await screen.findAllByRole("row")).slice(1);
  expect(within(ligne!).getAllByRole("cell")[0]!.textContent).toBe('<img src="x" onerror="alert(1)"> & Fils');
  expect(within(ligne!).getAllByRole("cell")[1]!.textContent).toBe("<b>Développeuse</b><script>alert(2)</script>");
  expect(container.querySelector("img, b, script")).toBeNull();
});

test("sans candidature, le tableau de bord le dit et mène à la saisie", async () => {
  const nouvelleCandidature = vi.fn();

  render(<Tableau client={clientSimule()} nouvelleCandidature={nouvelleCandidature} ouvrirLaFiche={() => {}} />);

  expect(await screen.findByText("Aucune candidature enregistrée pour l'instant.")).toBeDefined();
  fireEvent.click(screen.getByRole("button", { name: "Enregistrer une candidature" }));
  expect(nouvelleCandidature).toHaveBeenCalledOnce();
});

test("si la liste ne se charge pas, le tableau de bord le dit", async () => {
  const client = clientSimule({ listerLesCandidatures: () => Promise.reject(new Error("panne")) });

  render(<Tableau client={client} nouvelleCandidature={() => {}} ouvrirLaFiche={() => {}} />);

  expect((await screen.findByRole("alert")).textContent).toBe(
    "Les candidatures n'ont pas pu être chargées. Fermez Sollicito, puis relancez-le.",
  );
});

test("l'annonce d'une candidature enregistrée s'affiche au-dessus de la liste", async () => {
  render(<Tableau client={clientSimule()} annonce="Candidature enregistrée." nouvelleCandidature={() => {}} ouvrirLaFiche={() => {}} />);

  expect(screen.getByText("Candidature enregistrée.").getAttribute("role")).toBe("status");
  expect(await screen.findByText("Aucune candidature enregistrée pour l'instant.")).toBeDefined();
});

test("le poste d'une candidature ouvre sa fiche, par un bouton qui nomme le poste et l'entreprise", async () => {
  const ouvrirLaFiche = vi.fn();
  const client = clientSimule({
    listerLesCandidatures: async () => [
      candidatureFictive({ id: 3, entreprise: { id: 2, nom: "Les Amis du Parc ASBL" }, poste: "Animateur" }),
      candidatureFictive({ id: 2, entreprise: { id: 1, nom: "Lumière Verte SA" }, poste: "Comptable", statut: "Entretien" }),
    ],
  });

  render(<Tableau client={client} nouvelleCandidature={() => {}} ouvrirLaFiche={ouvrirLaFiche} />);

  const bouton = await screen.findByRole("button", { name: "Comptable, chez Lumière Verte SA : ouvrir la fiche" });
  expect(bouton.textContent).toBe("Comptable");
  fireEvent.click(bouton);
  expect(ouvrirLaFiche).toHaveBeenCalledExactlyOnceWith(2);
  expect(within(lignes()[1]!).getAllByRole("cell")[3]!.textContent).toBe("Entretien");
});

test("le tableau de bord signale les relances avant les candidatures (#14)", async () => {
  const client = clientSimule({
    listerLesRelances: async () => ({ aujourdhui: "2026-11-18", echues: [relanceSignaleeFictive()], deLaSemaine: [] }),
    listerLesCandidatures: async () => [candidatureFictive()],
  });

  render(<Tableau client={client} nouvelleCandidature={() => {}} ouvrirLaFiche={() => {}} ouvrirLeBrouillon={async () => "ouvert"} />);

  expect(await screen.findByRole("heading", { name: "Échues (1)" })).toBeDefined();
  expect(screen.getByRole("button", { name: "Préparer le brouillon de la relance : Comptable, chez Lumière Verte SA" })).toBeDefined();
  expect(await screen.findByRole("table")).toBeDefined();
});

// La recherche et les filtres (#29), le 18/11/2026 à 14:30, heure de Bruxelles.

const PIEGE = "<img src=x onerror=alert(1)><script>alert('fictif')</script><b>gras</b>";

const CANDIDATURES = [
  candidatureFictive({ id: 3, entreprise: { id: 1, nom: "Lumière Verte SA" }, poste: "Développeuse", envoyeeLe: "2026-11-18T09:00:00Z" }),
  candidatureFictive({ id: 2, entreprise: { id: 2, nom: "Brasserie Lune Rousse" }, poste: "Comptable", envoyeeLe: "2026-11-01T09:00:00Z", statut: "Entretien" }),
  candidatureFictive({ id: 1, entreprise: { id: 1, nom: "Lumière Verte SA" }, poste: "Comptable", envoyeeLe: "2026-03-27T22:30:00Z", statut: "SansReponse" }),
];

async function afficher(candidatures: Candidature[] = CANDIDATURES, modifications: Partial<ClientDeLApi> = {}) {
  const client = clientSimule({ listerLesCandidatures: vi.fn<ClientDeLApi["listerLesCandidatures"]>(async () => candidatures), ...modifications });
  const ouvrirLaFiche = vi.fn();
  render(<Tableau client={client} nouvelleCandidature={() => {}} ouvrirLaFiche={ouvrirLaFiche} maintenant={() => new Date("2026-11-18T13:30:00Z")} />);
  await screen.findByRole("table");
  return { client, ouvrirLaFiche };
}

// L'entreprise et le poste de chaque ligne, dans l'ordre.
function trouvees() {
  return lignes().map((ligne) => within(ligne).getAllByRole("cell").slice(0, 2).map((cellule) => cellule.textContent).join(", "));
}

const DEVELOPPEUSE = "Lumière Verte SA, Développeuse";
const COMPTABLE_A_LA_BRASSERIE = "Brasserie Lune Rousse, Comptable";
const COMPTABLE_CHEZ_LUMIERE = "Lumière Verte SA, Comptable";

function chercher(texte: string) {
  fireEvent.change(screen.getByLabelText("Rechercher"), { target: { value: texte } });
}

function choisir(filtre: "Statut" | "Date d'envoi", valeur: string) {
  fireEvent.change(screen.getByLabelText(filtre), { target: { value: valeur } });
}

function choix(filtre: "Statut" | "Date d'envoi") {
  return Array.from(screen.getByLabelText<HTMLSelectElement>(filtre).options).map((option) => option.textContent);
}

test("la recherche et les filtres se posent au-dessus des candidatures, chacun sous son libellé (#29)", async () => {
  await afficher();

  const filtres = screen.getByRole("search", { name: "Filtrer les candidatures" });
  expect(filtres.compareDocumentPosition(screen.getByRole("table")) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
  const recherche = within(filtres).getByLabelText<HTMLInputElement>("Rechercher");
  expect(recherche.type).toBe("search");
  expect(recherche.maxLength).toBe(200);
  expect(document.getElementById(recherche.getAttribute("aria-describedby")!)!.textContent).toBe("Dans l'entreprise et le poste.");
  expect(choix("Statut")).toEqual(["Tous les statuts", "Envoyée", "Entretien", "Proposition", "Acceptée", "Refusée", "Retirée", "Sans réponse"]);
  expect(choix("Date d'envoi")).toEqual(["Toutes les dates", "Ces 7 derniers jours", "Ces 30 derniers jours", "Ces 90 derniers jours"]);
  expect(screen.getByText("3 candidatures").getAttribute("role")).toBe("status");
  expect(screen.queryByRole("button", { name: "Effacer les filtres" })).toBeNull();
});

test("la recherche et les filtres se combinent, et le compte le dit (#29)", async () => {
  await afficher();

  chercher("  COMPTABLE ");
  expect(trouvees()).toEqual([COMPTABLE_A_LA_BRASSERIE, COMPTABLE_CHEZ_LUMIERE]);
  expect(screen.getByText("2 candidatures sur 3").getAttribute("role")).toBe("status");
  choisir("Statut", "SansReponse");
  expect(trouvees()).toEqual([COMPTABLE_CHEZ_LUMIERE]);
  expect(screen.getByText("1 candidature sur 3")).toBeDefined();
  choisir("Statut", "tous");
  choisir("Date d'envoi", "30");
  expect(trouvees()).toEqual([COMPTABLE_A_LA_BRASSERIE]);
  chercher("");
  expect(trouvees()).toEqual([DEVELOPPEUSE, COMPTABLE_A_LA_BRASSERIE]);
  choisir("Date d'envoi", "7");
  expect(trouvees()).toEqual([DEVELOPPEUSE]);
});

test("une candidature trouvée ouvre sa propre fiche (#29)", async () => {
  const { ouvrirLaFiche } = await afficher();

  choisir("Statut", "SansReponse");
  fireEvent.click(screen.getByRole("button", { name: "Comptable, chez Lumière Verte SA : ouvrir la fiche" }));

  expect(ouvrirLaFiche).toHaveBeenCalledExactlyOnceWith(1);
});

test("quand rien ne correspond, le tableau de bord le dit, et « Effacer les filtres » rend toute la liste et le focus à la recherche (#29)", async () => {
  await afficher();

  chercher("zinc");
  choisir("Statut", "Acceptee");
  choisir("Date d'envoi", "7");
  expect(screen.queryByRole("table")).toBeNull();
  expect(screen.getByText("Aucune candidature ne correspond à ces filtres.")).toBeDefined();
  expect(screen.getByText("0 candidature sur 3")).toBeDefined();
  // Ce n'est pas une base vide : rien n'y invite à enregistrer une première candidature.
  expect(screen.queryByText("Aucune candidature enregistrée pour l'instant.")).toBeNull();

  const effacer = screen.getByRole("button", { name: "Effacer les filtres" });
  effacer.focus();
  fireEvent.click(effacer);

  expect(trouvees()).toEqual([DEVELOPPEUSE, COMPTABLE_A_LA_BRASSERIE, COMPTABLE_CHEZ_LUMIERE]);
  expect(screen.getByText("3 candidatures")).toBeDefined();
  expect(screen.getByLabelText<HTMLInputElement>("Rechercher").value).toBe("");
  expect(screen.getByLabelText<HTMLSelectElement>("Statut").value).toBe("tous");
  expect(screen.getByLabelText<HTMLSelectElement>("Date d'envoi").value).toBe("toutes");
  expect(screen.queryByRole("button", { name: "Effacer les filtres" })).toBeNull();
  // Le bouton a disparu sous le focus : sans cela, le clavier repartirait du haut de la page.
  expect(document.activeElement).toBe(screen.getByLabelText("Rechercher"));
});

test("un texte cherché piégé ne se reprend nulle part, et rien de la recherche ne part vers l'API (#29)", async () => {
  const { client } = await afficher();

  chercher(PIEGE);
  choisir("Statut", "Refusee");
  choisir("Date d'envoi", "90");
  // La touche Entrée n'envoie rien : le formulaire ne se soumet pas.
  expect(fireEvent.submit(screen.getByRole("search"))).toBe(false);

  expect(screen.getByText("Aucune candidature ne correspond à ces filtres.")).toBeDefined();
  expect(document.querySelector("img, script, b")).toBeNull();
  expect(document.body.textContent).not.toContain("onerror");
  // La liste s'est lue une fois, sans paramètre ; aucun autre appel n'a porté le texte cherché.
  expect(client.listerLesCandidatures).toHaveBeenCalledExactlyOnceWith();
  for (const appel of Object.values(client) as unknown as { mock: { calls: unknown[][] } }[]) {
    for (const parametres of appel.mock?.calls ?? []) {
      expect(JSON.stringify(parametres)).not.toContain("onerror");
    }
  }
  // Ni le stockage du navigateur, ni son adresse ne le gardent.
  expect(localStorage.length + sessionStorage.length).toBe(0);
  expect(location.href).not.toContain("onerror");
});

test("les relances du tableau de bord ne se filtrent pas (#29)", async () => {
  await afficher(CANDIDATURES, {
    listerLesRelances: async () => ({ aujourdhui: "2026-11-18", echues: [relanceSignaleeFictive()], deLaSemaine: [] }),
  });

  chercher("brasserie");

  expect(trouvees()).toEqual([COMPTABLE_A_LA_BRASSERIE]);
  expect(await screen.findByRole("heading", { name: "Échues (1)" })).toBeDefined();
  expect(screen.getByText("1 candidature sur 3")).toBeDefined();
});

test.each([
  ["sans candidature", async () => []],
  ["sans liste lue", () => Promise.reject(new Error("panne fictive"))],
])("%s, le tableau de bord ne propose aucun filtre (#29)", async (_cas, listerLesCandidatures) => {
  render(<Tableau client={clientSimule({ listerLesCandidatures })} nouvelleCandidature={() => {}} ouvrirLaFiche={() => {}} />);

  await screen.findByText(/^(Aucune candidature enregistrée|Les candidatures n'ont pas pu être chargées)/u);
  expect(screen.queryByRole("search")).toBeNull();
});
