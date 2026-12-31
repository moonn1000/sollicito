import { fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { expect, test, vi } from "vitest";
import { ErreurDeLApi, type FicheDUneCandidature as Fiche } from "../api/clientDeLApi.ts";
import { changementFictif, clientSimule, clotureFictive, contactFictif, etapeFictive, ficheFictive, relanceFictive } from "../tests/clientSimule.ts";
import { FicheDUneCandidature } from "./FicheDUneCandidature.tsx";

// Le 18/11/2026 à 14:30, heure de Bruxelles (le fuseau des tests).
const maintenant = () => new Date("2026-11-18T13:30:00Z");

function afficher(client = clientSimule(), revenir = vi.fn(), annonce?: string) {
  const modifier = vi.fn();
  const quandSupprimee = vi.fn();
  const { container } = render(
    <FicheDUneCandidature
      client={client}
      candidature={7}
      revenir={revenir}
      modifier={modifier}
      quandSupprimee={quandSupprimee}
      annonce={annonce}
      maintenant={maintenant}
    />,
  );
  return { client, revenir, modifier, quandSupprimee, container };
}

// La confirmation de la suppression, affichée dans la fiche.
function confirmation() {
  return screen.queryByRole("region", { name: "Supprimer cette candidature ?" });
}

// Le résumé de la candidature : chaque terme et sa définition.
function resume() {
  const liste = document.querySelector<HTMLElement>("dl.resume")!;
  const termes = within(liste).getAllByRole("term").map((terme) => terme.textContent);
  const definitions = within(liste).getAllByRole("definition").map((definition) => definition.textContent);
  return Object.fromEntries(termes.map((terme, rang) => [terme, definitions[rang]]));
}

function boutonsDePassage() {
  return within(screen.getByRole("group", { name: "Passer au statut :" }))
    .getAllByRole("button")
    .map((bouton) => bouton.textContent);
}

test("la fiche montre la candidature, son statut, et ne propose que les passages que l'API permet", async () => {
  const fiche = ficheFictive({ statut: "Entretien", passagesPermis: ["Proposition", "Refusee", "Retiree", "SansReponse"] });
  const { client } = afficher(clientSimule({ lireLaFiche: vi.fn(async () => fiche) }));

  expect(await screen.findByRole("group", { name: "Passer au statut :" })).toBeDefined();
  expect(client.lireLaFiche).toHaveBeenCalledWith(7);
  expect(resume()).toEqual({
    Entreprise: "Lumière Verte SA",
    Poste: "Comptable",
    "Envoyée le": "27/03/2026 23:30",
    Statut: "Entretien",
  });
  expect(boutonsDePassage()).toEqual(["Proposition", "Refusée", "Retirée", "Sans réponse"]);
  // Ouverte depuis le tableau de bord, la fiche prend le focus sur son titre.
  await waitFor(() => expect(document.activeElement).toBe(screen.getByRole("heading", { level: 2, name: "Fiche de la candidature" })));
});

test("une candidature close ne propose aucun passage, seulement la correction de son dernier changement", async () => {
  const fiche = ficheFictive({
    statut: "Refusee",
    passagesPermis: [],
    correction: { changement: 4, de: "Refusee", retourA: "Entretien" },
  });
  afficher(clientSimule({ lireLaFiche: async () => fiche }));

  expect(await screen.findByText("La candidature est close : son statut ne change plus.")).toBeDefined();
  expect(screen.queryByRole("group", { name: "Passer au statut :" })).toBeNull();
  expect(screen.getByRole("button", { name: "Corriger le dernier changement : revenir à Entretien" })).toBeDefined();
});

test("sans changement à corriger, la fiche ne propose pas de correction", async () => {
  afficher();

  expect(await screen.findByRole("group", { name: "Passer au statut :" })).toBeDefined();
  expect(boutonsDePassage()).toEqual(["Entretien", "Refusée", "Retirée", "Sans réponse"]);
  expect(screen.queryByRole("button", { name: /Corriger le dernier changement/u })).toBeNull();
});

test("l'historique commence à l'envoi, puis suit l'ordre de l'API, et marque le changement corrigé", async () => {
  const fiche = ficheFictive({
    statut: "Entretien",
    historique: [
      etapeFictive({ id: 5, survenuLe: "2026-11-10T09:00:00Z", type: "Appel", note: "Rappel de la responsable\nmardi matin" }),
      changementFictif({ id: 1, survenuLe: "2026-11-18T13:30:00Z" }),
      changementFictif({ id: 2, survenuLe: "2026-11-18T14:30:00Z", ancien: "Entretien", nouveau: "Refusee", estCorrige: true }),
      changementFictif({ id: 3, survenuLe: "2026-11-18T14:35:00Z", ancien: "Refusee", nouveau: "Entretien", corrige: 2 }),
      etapeFictive({ id: 6, survenuLe: "2026-12-01T08:30:00Z", type: "Entretien", note: null }),
    ],
  });
  afficher(clientSimule({ lireLaFiche: async () => fiche }));

  const historique = await screen.findByRole("heading", { level: 3, name: "Historique" });
  const lignes = within(historique.closest("section")!).getAllByRole("listitem");
  // Chaque étape en vigueur porte son bouton « Corriger » (#25).
  expect(lignes.map((ligne) => ligne.textContent)).toEqual([
    "27/03/2026 23:30Candidature envoyée",
    "10/11/2026 10:00AppelRappel de la responsable\nmardi matinCorriger",
    "18/11/2026 14:30Statut passé d'Envoyée à Entretien",
    "18/11/2026 15:30Statut passé d'Entretien à Refuséecorrigé",
    "18/11/2026 15:35Correction : retour de Refusée à Entretien",
    "01/12/2026 09:30EntretienCorriger",
  ]);
  expect(within(lignes[3]!).getByText("corrigé").className).toBe("marque");
  expect(lignes[1]!.querySelector("time")?.getAttribute("dateTime")).toBe("2026-11-10T09:00:00Z");
});

test("la note d'une étape s'affiche échappée, jamais comme du HTML", async () => {
  const fiche = ficheFictive({
    entreprise: { id: 1, nom: '<img src="x" onerror="alert(1)"> & Fils' },
    historique: [etapeFictive({ note: '<b>gras</b><script>alert(2)</script><img src="x">' })],
  });
  const { container } = afficher(clientSimule({ lireLaFiche: async () => fiche }));

  expect(await screen.findByText('<b>gras</b><script>alert(2)</script><img src="x">')).toBeDefined();
  expect(screen.getByText('<img src="x" onerror="alert(1)"> & Fils')).toBeDefined();
  expect(container.querySelector("img, b, script")).toBeNull();
});

test("choisir un passage change le statut, montre la fiche à jour, l'annonce et ramène le focus sur le statut", async () => {
  const apres = ficheFictive({
    statut: "Entretien",
    passagesPermis: ["Proposition", "Refusee", "Retiree", "SansReponse"],
    correction: { changement: 1, de: "Entretien", retourA: "Envoyee" },
    historique: [changementFictif()],
  });
  const { client } = afficher(clientSimule({ changerLeStatut: vi.fn(async () => ({ faite: true as const, fiche: apres })) }));

  fireEvent.click(within(await screen.findByRole("group", { name: "Passer au statut :" })).getByRole("button", { name: "Entretien" }));

  expect((await screen.findByRole("status")).textContent).toBe("Statut changé : Entretien.");
  expect(client.changerLeStatut).toHaveBeenCalledExactlyOnceWith(7, "Entretien");
  expect(resume().Statut).toBe("Entretien");
  expect(boutonsDePassage()).toEqual(["Proposition", "Refusée", "Retirée", "Sans réponse"]);
  expect(screen.getByText("Statut passé d'Envoyée à Entretien")).toBeDefined();
  // Le bouton cliqué a disparu : le focus revient sur le titre de la section.
  await waitFor(() => expect(document.activeElement).toBe(screen.getByRole("heading", { level: 3, name: "Faire avancer la candidature" })));
});

test("pendant une action, les boutons attendent la réponse, et un second clic n'envoie rien", async () => {
  let repondre: (fiche: Fiche) => void = () => {};
  const changerLeStatut = vi.fn(() => new Promise<{ faite: true; fiche: Fiche }>((resoudre) => (repondre = (fiche) => resoudre({ faite: true, fiche }))));
  afficher(clientSimule({ changerLeStatut }));

  const groupe = await screen.findByRole("group", { name: "Passer au statut :" });
  fireEvent.click(within(groupe).getByRole("button", { name: "Refusée" }));
  fireEvent.click(within(groupe).getByRole("button", { name: "Retirée" }));

  await waitFor(() => expect(within(groupe).getByRole("button", { name: "Refusée" }).hasAttribute("disabled")).toBe(true));
  expect(changerLeStatut).toHaveBeenCalledOnce();
  repondre(ficheFictive({ statut: "Refusee", passagesPermis: [] }));
  expect(await screen.findByText("La candidature est close : son statut ne change plus.")).toBeDefined();
});

test("un passage que l'API refuse affiche son motif, et la fiche est relue", async () => {
  const lireLaFiche = vi
    .fn<ReturnType<typeof clientSimule>["lireLaFiche"]>()
    .mockResolvedValueOnce(ficheFictive())
    .mockResolvedValueOnce(ficheFictive({ statut: "Refusee", passagesPermis: [] }));
  const changerLeStatut = vi.fn(async () => ({ faite: false as const, motif: "La candidature est déjà au statut Refusée." }));
  afficher(clientSimule({ lireLaFiche, changerLeStatut }));

  fireEvent.click(within(await screen.findByRole("group", { name: "Passer au statut :" })).getByRole("button", { name: "Refusée" }));

  expect((await screen.findByRole("alert")).textContent).toBe("La candidature est déjà au statut Refusée.");
  await waitFor(() => expect(resume().Statut).toBe("Refusée"));
  expect(lireLaFiche).toHaveBeenCalledTimes(2);
});

test("si l'API ne répond pas, la fiche le dit sans rien changer", async () => {
  afficher(clientSimule({ changerLeStatut: () => Promise.reject(new Error("panne")) }));

  fireEvent.click(within(await screen.findByRole("group", { name: "Passer au statut :" })).getByRole("button", { name: "Entretien" }));

  expect((await screen.findByRole("alert")).textContent).toBe(
    "Le statut n'a pas pu être changé. Réessayez ; si l'erreur revient, fermez Sollicito, puis relancez-le.",
  );
  expect(resume().Statut).toBe("Envoyée");
  expect(within(screen.getByRole("group", { name: "Passer au statut :" })).getByRole("button", { name: "Entretien" }).hasAttribute("disabled")).toBe(false);
});

test("la correction vise le changement que la fiche propose de corriger, et s'annonce", async () => {
  const fiche = ficheFictive({
    statut: "Entretien",
    passagesPermis: ["Proposition", "Refusee", "Retiree", "SansReponse"],
    correction: { changement: 12, de: "Entretien", retourA: "Envoyee" },
    historique: [changementFictif({ id: 12 })],
  });
  // La correction s'ajoute à l'historique : la fiche rendue a un événement de plus.
  const corrigee = ficheFictive({
    historique: [changementFictif({ id: 12, estCorrige: true }), changementFictif({ id: 13, ancien: "Entretien", nouveau: "Envoyee", corrige: 12 })],
  });
  const { client } = afficher(
    clientSimule({ lireLaFiche: async () => fiche, corrigerLeDernierChangement: vi.fn(async () => ({ faite: true as const, fiche: corrigee })) }),
  );

  fireEvent.click(await screen.findByRole("button", { name: "Corriger le dernier changement : revenir à Envoyée" }));

  expect((await screen.findByRole("status")).textContent).toBe("Dernier changement corrigé : retour à Envoyée.");
  expect(client.corrigerLeDernierChangement).toHaveBeenCalledExactlyOnceWith(7, 12);
  expect(resume().Statut).toBe("Envoyée");
});

test("une candidature introuvable le dit", async () => {
  afficher(clientSimule({ lireLaFiche: () => Promise.reject(new ErreurDeLApi(404)) }));
  expect((await screen.findByRole("alert")).textContent).toBe("Cette candidature n'existe pas, ou plus.");
});

test("une fiche qui ne se charge pas le dit", async () => {
  afficher(clientSimule({ lireLaFiche: () => Promise.reject(new ErreurDeLApi(500)) }));
  expect((await screen.findByRole("alert")).textContent).toBe("La fiche n'a pas pu être chargée. Fermez Sollicito, puis relancez-le.");
});

test("le bouton de retour mène au tableau de bord", async () => {
  const { revenir } = afficher();

  fireEvent.click(screen.getByRole("button", { name: "Revenir au tableau de bord" }));

  expect(revenir).toHaveBeenCalledOnce();
});

test("une étape notée entre dans l'historique sans changer le statut", async () => {
  const apres = ficheFictive({ historique: [etapeFictive({ type: "Echange", note: "Relance par courriel" })] });
  const { client } = afficher(clientSimule({ noterUneEtape: vi.fn(async () => ({ notee: true as const, fiche: apres })) }));

  fireEvent.change(await screen.findByLabelText("Type"), { target: { value: "Echange" } });
  fireEvent.change(screen.getByLabelText("Note (facultative)"), { target: { value: "Relance par courriel" } });
  fireEvent.click(screen.getByRole("button", { name: "Ajouter à l'historique" }));

  expect(await screen.findByText("Relance par courriel", { selector: "p.note" })).toBeDefined();
  expect(client.noterUneEtape).toHaveBeenCalledExactlyOnceWith(7, { type: "Echange", survenuLe: "2026-11-18T14:30", note: "Relance par courriel" });
  expect(resume().Statut).toBe("Envoyée");
  expect(boutonsDePassage()).toEqual(["Entretien", "Refusée", "Retirée", "Sans réponse"]);
});

test("une action sur le statut efface l'annonce de la dernière étape ajoutée, et inversement", async () => {
  afficher();

  fireEvent.click(await screen.findByRole("button", { name: "Ajouter à l'historique" }));
  expect(await screen.findByText("Étape ajoutée à l'historique : Entretien.")).toBeDefined();
  fireEvent.click(within(screen.getByRole("group", { name: "Passer au statut :" })).getByRole("button", { name: "Refusée" }));

  expect(await screen.findByText("Statut changé : Refusée.")).toBeDefined();
  expect(screen.queryByText("Étape ajoutée à l'historique : Entretien.")).toBeNull();
  expect(screen.getAllByRole("status")).toHaveLength(1);
});

test("pendant l'envoi d'une note, les passages de statut sont inactifs ; une fois la note ajoutée, ils reprennent, et le statut s'annonce seul (#82, point 7)", async () => {
  let repondreALaNote: () => void = () => {};
  const ancienne = ficheFictive({ historique: [etapeFictive({ id: 2 })] });
  const recente = ficheFictive({
    statut: "Refusee",
    passagesPermis: [],
    historique: [etapeFictive({ id: 2 }), changementFictif({ id: 3, nouveau: "Refusee" })],
  });
  const changerLeStatut = vi.fn(async () => ({ faite: true as const, fiche: recente }));
  afficher(
    clientSimule({
      noterUneEtape: () => new Promise((resoudre) => (repondreALaNote = () => resoudre({ notee: true, fiche: ancienne }))),
      changerLeStatut,
    }),
  );
  const refusee = () => within(screen.getByRole("group", { name: "Passer au statut :" })).getByRole("button", { name: "Refusée" });

  fireEvent.click(await screen.findByRole("button", { name: "Ajouter à l'historique" }));
  await waitFor(() => expect(refusee().hasAttribute("disabled")).toBe(true));
  fireEvent.click(refusee());
  expect(changerLeStatut).not.toHaveBeenCalled();

  repondreALaNote();
  expect(await screen.findByText("Étape ajoutée à l'historique : Entretien.")).toBeDefined();
  await waitFor(() => expect(refusee().hasAttribute("disabled")).toBe(false));
  fireEvent.click(refusee());

  expect(await screen.findByText("Statut changé : Refusée.")).toBeDefined();
  expect(screen.queryByText("Étape ajoutée à l'historique : Entretien.")).toBeNull();
  expect(screen.getAllByRole("status")).toHaveLength(1);
  expect(resume().Statut).toBe("Refusée");
  expect(screen.getByText("La candidature est close : son statut ne change plus.")).toBeDefined();
});

test("une étape ajoutée efface l'annonce du dernier changement de statut (#82, point 8)", async () => {
  afficher();

  fireEvent.click(within(await screen.findByRole("group", { name: "Passer au statut :" })).getByRole("button", { name: "Refusée" }));
  expect(await screen.findByText("Statut changé : Refusée.")).toBeDefined();
  fireEvent.click(screen.getByRole("button", { name: "Ajouter à l'historique" }));

  expect(await screen.findByText("Étape ajoutée à l'historique : Entretien.")).toBeDefined();
  expect(screen.queryByText("Statut changé : Refusée.")).toBeNull();
  expect(screen.getAllByRole("status")).toHaveLength(1);
});

test("si la fiche ne peut être relue après un refus, la fiche le dit avec le motif", async () => {
  const lireLaFiche = vi
    .fn<ReturnType<typeof clientSimule>["lireLaFiche"]>()
    .mockResolvedValueOnce(ficheFictive())
    .mockRejectedValueOnce(new ErreurDeLApi(500));
  afficher(clientSimule({ lireLaFiche, changerLeStatut: async () => ({ faite: false, motif: "La candidature est déjà au statut Refusée." }) }));

  fireEvent.click(within(await screen.findByRole("group", { name: "Passer au statut :" })).getByRole("button", { name: "Refusée" }));

  expect((await screen.findByRole("alert")).textContent).toBe(
    "La candidature est déjà au statut Refusée. La fiche n'a pas pu être relue : fermez Sollicito, puis relancez-le.",
  );
});

test("« Modifier la candidature » mène à l'écran de modification", async () => {
  const { modifier } = afficher();

  fireEvent.click(await screen.findByRole("button", { name: "Modifier la candidature" }));

  expect(modifier).toHaveBeenCalledOnce();
});

test("une candidature faite depuis une offre mène à elle, et sa suppression dit que l'offre reste (#38)", async () => {
  const ouvrirLOffre = vi.fn();
  render(
    <FicheDUneCandidature
      client={clientSimule({ lireLaFiche: async (candidature) => ficheFictive({ id: candidature, offre: 12 }) })}
      candidature={7}
      revenir={vi.fn()}
      modifier={vi.fn()}
      quandSupprimee={vi.fn()}
      maintenant={maintenant}
      ouvrirLOffre={ouvrirLOffre}
    />,
  );

  fireEvent.click(await screen.findByRole("button", { name: "Voir l'offre" }));
  expect(ouvrirLOffre).toHaveBeenCalledWith(12);
  fireEvent.click(screen.getByRole("button", { name: "Supprimer la candidature" }));
  expect(within(confirmation()!).getByText(/^La suppression est définitive/u).textContent).toBe(
    "La suppression est définitive : elle emporte tout l'historique de la candidature. L'offre reste enregistrée : elle pourra recevoir une nouvelle candidature.",
  );
});

test("une candidature saisie sans offre ne mène à aucune offre", async () => {
  render(
    <FicheDUneCandidature
      client={clientSimule()}
      candidature={7}
      revenir={vi.fn()}
      modifier={vi.fn()}
      quandSupprimee={vi.fn()}
      maintenant={maintenant}
      ouvrirLOffre={vi.fn()}
    />,
  );

  await screen.findByRole("button", { name: "Modifier la candidature" });
  expect(screen.queryByRole("button", { name: "Voir l'offre" })).toBeNull();
});

test("« Supprimer la candidature » demande une confirmation dans la fiche, sans boîte du navigateur ; « Annuler » ne supprime rien", async () => {
  const boiteDuNavigateur = vi.spyOn(window, "confirm").mockReturnValue(true);
  const { client, quandSupprimee } = afficher();
  const supprimer = await screen.findByRole("button", { name: "Supprimer la candidature" });
  expect(confirmation()).toBeNull();

  fireEvent.click(supprimer);

  const question = confirmation()!;
  expect(within(question).getByText("La suppression est définitive : elle emporte tout l'historique de la candidature.")).toBeDefined();
  expect(supprimer.getAttribute("aria-expanded")).toBe("true");
  // La question reçoit le focus : on lit ce qu'on s'apprête à faire avant de choisir.
  await waitFor(() => expect(document.activeElement).toBe(within(question).getByRole("heading", { level: 3, name: "Supprimer cette candidature ?" })));

  fireEvent.click(within(question).getByRole("button", { name: "Annuler" }));

  expect(confirmation()).toBeNull();
  await waitFor(() => expect(document.activeElement).toBe(supprimer));
  expect(client.supprimerUneCandidature).not.toHaveBeenCalled();
  expect(quandSupprimee).not.toHaveBeenCalled();
  expect(boiteDuNavigateur).not.toHaveBeenCalled();
  boiteDuNavigateur.mockRestore();
});

test("Échap ferme la confirmation sans rien supprimer", async () => {
  const { client } = afficher();

  fireEvent.click(await screen.findByRole("button", { name: "Supprimer la candidature" }));
  fireEvent.keyDown(within(confirmation()!).getByRole("button", { name: "Supprimer définitivement" }), { key: "Escape" });

  expect(confirmation()).toBeNull();
  expect(client.supprimerUneCandidature).not.toHaveBeenCalled();
});

test("confirmée, la suppression part vers l'API, puis la fiche passe la main avec la candidature supprimée", async () => {
  const fiche = ficheFictive({ id: 7, poste: "Brasseuse", entreprise: { id: 4, nom: "Brasserie Lune Rousse" } });
  const { client, quandSupprimee } = afficher(clientSimule({ lireLaFiche: async () => fiche }));

  fireEvent.click(await screen.findByRole("button", { name: "Supprimer la candidature" }));
  fireEvent.click(within(confirmation()!).getByRole("button", { name: "Supprimer définitivement" }));

  await waitFor(() => expect(quandSupprimee).toHaveBeenCalledExactlyOnceWith(fiche));
  expect(client.supprimerUneCandidature).toHaveBeenCalledExactlyOnceWith(7);
});

test("pendant la suppression, les boutons attendent la réponse ; un échec se signale, et la confirmation reste ouverte", async () => {
  let repondre: (erreur: Error) => void = () => {};
  const supprimerUneCandidature = vi.fn(() => new Promise<void>((_, rejeter) => (repondre = rejeter)));
  const { quandSupprimee } = afficher(clientSimule({ supprimerUneCandidature }));

  fireEvent.click(await screen.findByRole("button", { name: "Supprimer la candidature" }));
  fireEvent.click(within(confirmation()!).getByRole("button", { name: "Supprimer définitivement" }));

  const enCours = await within(confirmation()!).findByRole("button", { name: "Suppression…" });
  expect(enCours.hasAttribute("disabled")).toBe(true);
  expect(screen.getByRole("button", { name: "Modifier la candidature" }).hasAttribute("disabled")).toBe(true);
  fireEvent.click(enCours);
  fireEvent.keyDown(enCours, { key: "Escape" });
  expect(supprimerUneCandidature).toHaveBeenCalledOnce();
  expect(confirmation()).not.toBeNull();

  repondre(new Error("panne"));
  expect((await screen.findByRole("alert")).textContent).toBe(
    "La candidature n'a pas pu être supprimée. Réessayez ; si l'erreur revient, fermez Sollicito, puis relancez-le.",
  );
  expect(quandSupprimee).not.toHaveBeenCalled();
  expect(within(confirmation()!).getByRole("button", { name: "Supprimer définitivement" }).hasAttribute("disabled")).toBe(false);
});

test("une candidature déjà supprimée ailleurs le dit, au lieu de la fiche", async () => {
  const { quandSupprimee } = afficher(clientSimule({ supprimerUneCandidature: () => Promise.reject(new ErreurDeLApi(404)) }));

  fireEvent.click(await screen.findByRole("button", { name: "Supprimer la candidature" }));
  fireEvent.click(within(confirmation()!).getByRole("button", { name: "Supprimer définitivement" }));

  expect((await screen.findByRole("alert")).textContent).toBe("Cette candidature n'existe pas, ou plus.");
  expect(screen.queryByRole("button", { name: "Modifier la candidature" })).toBeNull();
  expect(quandSupprimee).not.toHaveBeenCalled();
});

test("l'annonce d'une modification s'affiche sur la fiche, jusqu'à la prochaine action", async () => {
  afficher(clientSimule(), vi.fn(), "Candidature modifiée : Comptable, chez Lumière Verte SA.");

  expect((await screen.findByRole("status")).textContent).toBe("Candidature modifiée : Comptable, chez Lumière Verte SA.");
  fireEvent.click(within(screen.getByRole("group", { name: "Passer au statut :" })).getByRole("button", { name: "Entretien" }));

  expect(await screen.findByText("Statut changé : Entretien.")).toBeDefined();
  expect(screen.queryByText("Candidature modifiée : Comptable, chez Lumière Verte SA.")).toBeNull();
  expect(screen.getAllByRole("status")).toHaveLength(1);
});

test("une autre action ferme la confirmation de la suppression, qui portait sur la fiche d'avant", async () => {
  const { client } = afficher();

  fireEvent.click(await screen.findByRole("button", { name: "Supprimer la candidature" }));
  expect(confirmation()).not.toBeNull();
  fireEvent.click(within(screen.getByRole("group", { name: "Passer au statut :" })).getByRole("button", { name: "Entretien" }));

  expect(await screen.findByText("Statut changé : Entretien.")).toBeDefined();
  expect(confirmation()).toBeNull();
  expect(client.supprimerUneCandidature).not.toHaveBeenCalled();
});

// Les étapes d'une fiche dont l'appel du 10/11 a été corrigé une fois : l'appel, marqué comme corrigé, et sa correction.
function ficheAvecUneEtapeCorrigee() {
  return ficheFictive({
    historique: [
      etapeFictive({ id: 2, survenuLe: "2026-11-10T09:00:00Z", type: "Appel", note: "Rappel.", estCorrige: true }),
      etapeFictive({ id: 3, survenuLe: "2026-11-11T09:00:00Z", type: "Entretien", note: "Premier entretien.", corrige: 2 }),
    ],
  });
}

test("une étape corrigée reste dans l'historique, marquée comme corrigée ; seule la version en vigueur se corrige", async () => {
  afficher(clientSimule({ lireLaFiche: async () => ficheAvecUneEtapeCorrigee() }));

  const historique = (await screen.findByRole("heading", { level: 3, name: "Historique" })).closest("section")!;
  const lignes = within(historique).getAllByRole("listitem");
  expect(lignes.map((ligne) => ligne.textContent)).toEqual([
    "27/03/2026 23:30Candidature envoyée",
    "10/11/2026 10:00AppelcorrigéeRappel.",
    "11/11/2026 10:00Correction : EntretienPremier entretien.Corriger",
  ]);
  expect(within(historique).getAllByRole("button", { name: /^Corriger l'étape/u }).map((bouton) => bouton.getAttribute("aria-label"))).toEqual([
    "Corriger l'étape : Correction : Entretien, 11/11/2026 10:00",
  ]);
});

test("corriger une étape ouvre son formulaire prérempli, envoie la correction, puis l'annonce et ramène le focus sur l'historique", async () => {
  const fiche = ficheFictive({ historique: [etapeFictive({ id: 2, survenuLe: "2026-11-10T09:00:00Z", type: "Appel", note: "Rappel." })] });
  const apres = ficheAvecUneEtapeCorrigee();
  const { client } = afficher(
    clientSimule({ lireLaFiche: async () => fiche, corrigerUneEtape: vi.fn(async () => ({ issue: "faite" as const, fiche: apres })) }),
  );

  fireEvent.click(await screen.findByRole("button", { name: "Corriger l'étape : Appel, 10/11/2026 10:00" }));

  const formulaire = screen.getByRole("group", { name: "Corriger l'étape : Appel, 10/11/2026 10:00" });
  const type = within(formulaire).getByLabelText<HTMLSelectElement>("Type");
  expect(type.value).toBe("Appel");
  expect(within(formulaire).getByLabelText<HTMLInputElement>("Date et heure").value).toBe("2026-11-10T10:00");
  expect(within(formulaire).getByLabelText<HTMLTextAreaElement>("Note (facultative)").value).toBe("Rappel.");
  await waitFor(() => expect(document.activeElement).toBe(type));
  fireEvent.change(type, { target: { value: "Entretien" } });
  fireEvent.change(within(formulaire).getByLabelText("Date et heure"), { target: { value: "2026-11-11T10:00" } });
  fireEvent.click(within(formulaire).getByRole("button", { name: "Enregistrer la correction" }));

  expect((await screen.findByText("Étape corrigée : Entretien.")).getAttribute("role")).toBe("status");
  expect(client.corrigerUneEtape).toHaveBeenCalledExactlyOnceWith(7, 2, { type: "Entretien", survenuLe: "2026-11-11T10:00", note: "Rappel." });
  expect(screen.queryByRole("group", { name: /^Corriger l'étape/u })).toBeNull();
  expect(screen.getByText("Correction : Entretien")).toBeDefined();
  await waitFor(() => expect(document.activeElement).toBe(screen.getByRole("heading", { level: 3, name: "Historique" })));
  // Le statut n'a pas changé.
  expect(resume().Statut).toBe("Envoyée");
});

test("« Annuler » ferme la correction sans rien envoyer et rend le focus à son bouton", async () => {
  const fiche = ficheFictive({ historique: [etapeFictive({ id: 2, type: "Appel" })] });
  const { client } = afficher(clientSimule({ lireLaFiche: async () => fiche }));

  fireEvent.click(await screen.findByRole("button", { name: "Corriger l'étape : Appel, 10/11/2026 10:00" }));
  fireEvent.click(within(screen.getByRole("group", { name: "Corriger l'étape : Appel, 10/11/2026 10:00" })).getByRole("button", { name: "Annuler" }));

  expect(screen.queryByRole("group", { name: /^Corriger l'étape/u })).toBeNull();
  await waitFor(() => expect(document.activeElement).toBe(screen.getByRole("button", { name: "Corriger l'étape : Appel, 10/11/2026 10:00" })));
  expect(client.corrigerUneEtape).not.toHaveBeenCalled();
});

test("les refus d'une correction s'affichent à côté du champ, dans son formulaire, qui reste ouvert", async () => {
  const fiche = ficheFictive({ historique: [etapeFictive({ id: 2, type: "Appel" })] });
  afficher(
    clientSimule({
      lireLaFiche: async () => fiche,
      corrigerUneEtape: async () => ({ issue: "refusee", refus: { survenuLe: ["La date et l'heure ne peuvent pas précéder l'envoi de la candidature."] } }),
    }),
  );

  fireEvent.click(await screen.findByRole("button", { name: "Corriger l'étape : Appel, 10/11/2026 10:00" }));
  const formulaire = screen.getByRole("group", { name: "Corriger l'étape : Appel, 10/11/2026 10:00" });
  fireEvent.click(within(formulaire).getByRole("button", { name: "Enregistrer la correction" }));

  const date = within(formulaire).getByLabelText("Date et heure");
  await waitFor(() => expect(date.getAttribute("aria-invalid")).toBe("true"));
  expect(document.getElementById(date.getAttribute("aria-describedby")!)?.textContent).toBe(
    "La date et l'heure ne peuvent pas précéder l'envoi de la candidature.",
  );
  await waitFor(() => expect(document.activeElement).toBe(date));
  // Ses champs ont leurs propres identifiants : ceux de la note d'une étape restent libres.
  expect(date.id).toBe("correction-2-survenuLe");
  expect(screen.getAllByLabelText("Date et heure")).toHaveLength(2);
});

test("une étape déjà corrigée ailleurs : la fiche le dit, la relit, et ferme la correction", async () => {
  const lireLaFiche = vi
    .fn<ReturnType<typeof clientSimule>["lireLaFiche"]>()
    .mockResolvedValueOnce(ficheFictive({ historique: [etapeFictive({ id: 2, type: "Appel" })] }))
    .mockResolvedValueOnce(ficheAvecUneEtapeCorrigee());
  const motif = "Cette étape n'est pas la version en vigueur : elle a déjà été corrigée, ou la fiche a changé entre-temps.";
  afficher(clientSimule({ lireLaFiche, corrigerUneEtape: async () => ({ issue: "perimee", motif }) }));

  fireEvent.click(await screen.findByRole("button", { name: "Corriger l'étape : Appel, 10/11/2026 10:00" }));
  fireEvent.click(within(screen.getByRole("group", { name: /^Corriger l'étape/u })).getByRole("button", { name: "Enregistrer la correction" }));

  expect((await screen.findByRole("alert")).textContent).toBe(motif);
  await waitFor(() => expect(screen.getByText("Correction : Entretien")).toBeDefined());
  expect(screen.queryByRole("group", { name: /^Corriger l'étape/u })).toBeNull();
  expect(lireLaFiche).toHaveBeenCalledTimes(2);
});

test("une correction qui échoue se signale dans son formulaire, sans rien perdre", async () => {
  const fiche = ficheFictive({ historique: [etapeFictive({ id: 2, type: "Appel" })] });
  afficher(clientSimule({ lireLaFiche: async () => fiche, corrigerUneEtape: () => Promise.reject(new Error("panne")) }));

  fireEvent.click(await screen.findByRole("button", { name: "Corriger l'étape : Appel, 10/11/2026 10:00" }));
  const formulaire = screen.getByRole("group", { name: /^Corriger l'étape/u });
  fireEvent.change(within(formulaire).getByLabelText("Note (facultative)"), { target: { value: "Note corrigée" } });
  fireEvent.click(within(formulaire).getByRole("button", { name: "Enregistrer la correction" }));

  expect((await within(formulaire).findByRole("alert")).textContent).toBe(
    "La correction n'a pas pu être enregistrée. Réessayez ; si l'erreur revient, fermez Sollicito, puis relancez-le.",
  );
  expect(within(formulaire).getByLabelText<HTMLTextAreaElement>("Note (facultative)").value).toBe("Note corrigée");
});

test("une correction d'une candidature supprimée entre-temps montre qu'elle n'existe plus", async () => {
  const fiche = ficheFictive({ historique: [etapeFictive({ id: 2, type: "Appel" })] });
  afficher(clientSimule({ lireLaFiche: async () => fiche, corrigerUneEtape: () => Promise.reject(new ErreurDeLApi(404)) }));

  fireEvent.click(await screen.findByRole("button", { name: "Corriger l'étape : Appel, 10/11/2026 10:00" }));
  fireEvent.click(within(screen.getByRole("group", { name: /^Corriger l'étape/u })).getByRole("button", { name: "Enregistrer la correction" }));

  expect((await screen.findByRole("alert")).textContent).toBe("Cette candidature n'existe pas, ou plus.");
});

test("une action sur le statut efface l'annonce d'une correction d'étape", async () => {
  const fiche = ficheFictive({ historique: [etapeFictive({ id: 2, type: "Appel" })] });
  afficher(clientSimule({ lireLaFiche: async () => fiche, corrigerUneEtape: async () => ({ issue: "faite", fiche: ficheAvecUneEtapeCorrigee() }) }));

  fireEvent.click(await screen.findByRole("button", { name: "Corriger l'étape : Appel, 10/11/2026 10:00" }));
  fireEvent.click(within(screen.getByRole("group", { name: /^Corriger l'étape/u })).getByRole("button", { name: "Enregistrer la correction" }));
  expect(await screen.findByText("Étape corrigée : Appel.")).toBeDefined();
  fireEvent.click(within(screen.getByRole("group", { name: "Passer au statut :" })).getByRole("button", { name: "Entretien" }));

  expect(await screen.findByText("Statut changé : Entretien.")).toBeDefined();
  expect(screen.queryByText("Étape corrigée : Appel.")).toBeNull();
  expect(screen.getAllByRole("status")).toHaveLength(1);
});

test("l'envoi se range à son instant : seuls des événements corrigés peuvent le précéder, et il passe premier à égalité", async () => {
  const fiche = ficheFictive({
    envoyeeLe: "2026-11-12T09:00:00Z",
    historique: [
      etapeFictive({ id: 2, survenuLe: "2026-11-10T09:00:00Z", type: "Appel", estCorrige: true }),
      etapeFictive({ id: 4, survenuLe: "2026-11-12T09:00:00Z", type: "Entretien", corrige: 2 }),
      changementFictif({ id: 5, survenuLe: "2026-11-18T13:30:00Z" }),
    ],
  });
  afficher(clientSimule({ lireLaFiche: async () => fiche }));

  const historique = (await screen.findByRole("heading", { level: 3, name: "Historique" })).closest("section")!;
  expect(within(historique).getAllByRole("listitem").map((ligne) => ligne.textContent)).toEqual([
    "10/11/2026 10:00Appelcorrigée",
    "12/11/2026 10:00Candidature envoyée",
    "12/11/2026 10:00Correction : EntretienCorriger",
    "18/11/2026 14:30Statut passé d'Envoyée à Entretien",
  ]);
});

test("ouvrir la correction d'une étape ferme la confirmation de la suppression", async () => {
  const fiche = ficheFictive({ historique: [etapeFictive({ id: 2, type: "Appel" })] });
  afficher(clientSimule({ lireLaFiche: async () => fiche }));

  fireEvent.click(await screen.findByRole("button", { name: "Supprimer la candidature" }));
  expect(confirmation()).not.toBeNull();
  fireEvent.click(screen.getByRole("button", { name: "Corriger l'étape : Appel, 10/11/2026 10:00" }));

  expect(confirmation()).toBeNull();
  expect(screen.getByRole("group", { name: "Corriger l'étape : Appel, 10/11/2026 10:00" })).toBeDefined();
});

test("pendant l'envoi d'une correction d'étape, ni la modification, ni la suppression, ni un passage de statut ne se lancent (#85, point 5)", async () => {
  let repondre: () => void = () => {};
  const fiche = ficheFictive({ historique: [etapeFictive({ id: 2, type: "Appel" })] });
  const { client } = afficher(
    clientSimule({
      lireLaFiche: async () => fiche,
      corrigerUneEtape: vi.fn(
        () => new Promise<{ issue: "faite"; fiche: Fiche }>((resoudre) => (repondre = () => resoudre({ issue: "faite", fiche: ficheAvecUneEtapeCorrigee() }))),
      ),
    }),
  );

  fireEvent.click(await screen.findByRole("button", { name: "Corriger l'étape : Appel, 10/11/2026 10:00" }));
  fireEvent.click(within(screen.getByRole("group", { name: /^Corriger l'étape/u })).getByRole("button", { name: "Enregistrer la correction" }));

  const inactif = (bouton: HTMLElement) => bouton.hasAttribute("disabled");
  await waitFor(() => expect(inactif(screen.getByRole("button", { name: "Supprimer la candidature" }))).toBe(true));
  expect(inactif(screen.getByRole("button", { name: "Modifier la candidature" }))).toBe(true);
  expect(inactif(within(screen.getByRole("group", { name: "Passer au statut :" })).getByRole("button", { name: "Refusée" }))).toBe(true);
  fireEvent.click(screen.getByRole("button", { name: "Supprimer la candidature" }));
  expect(confirmation()).toBeNull();

  repondre();
  expect(await screen.findByText("Étape corrigée : Appel.")).toBeDefined();
  expect(inactif(screen.getByRole("button", { name: "Supprimer la candidature" }))).toBe(false);
  expect(client.corrigerUneEtape).toHaveBeenCalledOnce();
});

test("pendant un changement de statut, l'envoi d'une note est inactif, et un envoi forcé ne part pas (#85, point 5)", async () => {
  let repondre: () => void = () => {};
  const { client } = afficher(
    clientSimule({
      changerLeStatut: () =>
        new Promise<{ faite: true; fiche: Fiche }>((resoudre) => (repondre = () => resoudre({ faite: true, fiche: ficheFictive({ statut: "Refusee", passagesPermis: [] }) }))),
    }),
  );

  fireEvent.click(within(await screen.findByRole("group", { name: "Passer au statut :" })).getByRole("button", { name: "Refusée" }));

  const ajouter = () => screen.getByRole("button", { name: "Ajouter à l'historique" });
  await waitFor(() => expect(ajouter().hasAttribute("disabled")).toBe(true));
  // Un envoi que le bouton inactif n'arrête pas, par exemple la touche Entrée dans un champ : la garde le refuse.
  fireEvent.submit(ajouter().closest("form")!);
  expect(client.noterUneEtape).not.toHaveBeenCalled();

  repondre();
  expect(await screen.findByText("Statut changé : Refusée.")).toBeDefined();
  await waitFor(() => expect(ajouter().hasAttribute("disabled")).toBe(false));
});

test("pendant un changement de statut, l'envoi d'une correction ouverte est inactif (#85, point 5)", async () => {
  let repondre: () => void = () => {};
  const fiche = ficheFictive({ historique: [etapeFictive({ id: 2, type: "Appel" })] });
  afficher(
    clientSimule({
      lireLaFiche: async () => fiche,
      changerLeStatut: () =>
        new Promise<{ faite: true; fiche: Fiche }>((resoudre) => (repondre = () => resoudre({ faite: true, fiche: ficheFictive({ ...fiche, statut: "Refusee", passagesPermis: [] }) }))),
    }),
  );

  fireEvent.click(await screen.findByRole("button", { name: "Corriger l'étape : Appel, 10/11/2026 10:00" }));
  fireEvent.click(within(screen.getByRole("group", { name: "Passer au statut :" })).getByRole("button", { name: "Refusée" }));

  const enregistrer = () => within(screen.getByRole("group", { name: /^Corriger l'étape/u })).getByRole("button", { name: "Enregistrer la correction" });
  await waitFor(() => expect(enregistrer().hasAttribute("disabled")).toBe(true));

  repondre();
  expect(await screen.findByText("Statut changé : Refusée.")).toBeDefined();
  await waitFor(() => expect(enregistrer().hasAttribute("disabled")).toBe(false));
});

test("une réponse des relances, arrivée après celle d'une note qui la suit dans l'historique, ne remplace pas la fiche montrée", async () => {
  // Les relances et les contacts gardent leur garde, hors de celle de la fiche : leurs réponses peuvent arriver dans le
  // désordre, et la réponse la plus récente est celle qui porte le plus d'événements.
  let repondreALaRelance: () => void = () => {};
  const apresLaRelance = ficheFictive({ relances: [relanceFictive({ etat: "Faite" })], historique: [clotureFictive()] });
  const apresLaNote = ficheFictive({
    relances: [relanceFictive({ etat: "Faite" })],
    historique: [clotureFictive(), etapeFictive({ id: 5, type: "Appel", note: "Appel reçu après la relance." })],
  });
  afficher(
    clientSimule({
      lireLaFiche: async () => ficheFictive({ relances: [relanceFictive()] }),
      marquerLaRelanceFaite: vi.fn(
        () => new Promise<{ faite: true; fiche: Fiche }>((resoudre) => (repondreALaRelance = () => resoudre({ faite: true, fiche: apresLaRelance }))),
      ),
      noterUneEtape: async () => ({ notee: true as const, fiche: apresLaNote }),
    }),
  );

  fireEvent.click(await screen.findByRole("button", { name: "Marquer faite" }));
  fireEvent.click(screen.getByRole("button", { name: "Ajouter à l'historique" }));
  expect(await screen.findByText("Appel reçu après la relance.", { selector: "p.note" })).toBeDefined();

  repondreALaRelance();
  expect(await screen.findByText("Relance marquée faite : elle entre dans l'historique.")).toBeDefined();
  expect(screen.getByText("Appel reçu après la relance.", { selector: "p.note" })).toBeDefined();
});

test("pendant la suppression, « Revenir au tableau de bord » attend la réponse : la suppression ne se termine pas hors de l'écran (#85, point 6)", async () => {
  let repondre: () => void = () => {};
  const { revenir, quandSupprimee } = afficher(
    clientSimule({ supprimerUneCandidature: () => new Promise<undefined>((resoudre) => (repondre = () => resoudre(undefined))) }),
  );

  fireEvent.click(await screen.findByRole("button", { name: "Supprimer la candidature" }));
  fireEvent.click(within(confirmation()!).getByRole("button", { name: "Supprimer définitivement" }));

  const retour = screen.getByRole("button", { name: "Revenir au tableau de bord" });
  await waitFor(() => expect(retour.hasAttribute("disabled")).toBe(true));
  fireEvent.click(retour);
  expect(revenir).not.toHaveBeenCalled();

  repondre();
  await waitFor(() => expect(quandSupprimee).toHaveBeenCalledOnce());
});

test("pendant l'envoi d'une note, la suppression ne se lance pas, même si sa confirmation est ouverte avant elle (#85, point 5)", async () => {
  let repondre: () => void = () => {};
  const supprimerUneCandidature = vi.fn(async () => undefined);
  const { quandSupprimee } = afficher(
    clientSimule({
      noterUneEtape: () => new Promise((resoudre) => (repondre = () => resoudre({ notee: true, fiche: ficheFictive({ historique: [etapeFictive({ id: 2 })] }) }))),
      supprimerUneCandidature,
    }),
  );

  fireEvent.click(await screen.findByRole("button", { name: "Supprimer la candidature" }));
  fireEvent.click(screen.getByRole("button", { name: "Ajouter à l'historique" }));

  const supprimer = () => within(confirmation()!).getByRole("button", { name: "Supprimer définitivement" });
  await waitFor(() => expect(supprimer().hasAttribute("disabled")).toBe(true));
  fireEvent.click(supprimer());
  expect(supprimerUneCandidature).not.toHaveBeenCalled();

  repondre();
  expect(await screen.findByText("Étape ajoutée à l'historique : Entretien.")).toBeDefined();
  expect(quandSupprimee).not.toHaveBeenCalled();
  // La note a fermé la confirmation, qui portait sur la fiche d'avant : rien ne reste à confirmer.
  expect(confirmation()).toBeNull();
});

test("pendant l'envoi d'une correction, « Annuler » attend la réponse : la correction ne s'abandonne pas à moitié (#85, point 6)", async () => {
  let repondre: () => void = () => {};
  const fiche = ficheFictive({ historique: [etapeFictive({ id: 2, type: "Appel" })] });
  afficher(
    clientSimule({
      lireLaFiche: async () => fiche,
      corrigerUneEtape: () => new Promise((resoudre) => (repondre = () => resoudre({ issue: "faite" as const, fiche: ficheAvecUneEtapeCorrigee() }))),
    }),
  );

  fireEvent.click(await screen.findByRole("button", { name: "Corriger l'étape : Appel, 10/11/2026 10:00" }));
  const formulaire = screen.getByRole("group", { name: /^Corriger l'étape/u });
  fireEvent.click(within(formulaire).getByRole("button", { name: "Enregistrer la correction" }));

  const annuler = within(formulaire).getByRole("button", { name: "Annuler" });
  await waitFor(() => expect(annuler.hasAttribute("disabled")).toBe(true));
  fireEvent.click(annuler);
  expect(screen.getByRole("group", { name: /^Corriger l'étape/u })).toBeDefined();

  repondre();
  expect(await screen.findByText("Étape corrigée : Appel.")).toBeDefined();
});

test("pendant une autre action de la fiche, aucune étape ne s'ouvre à la correction", async () => {
  let repondre: () => void = () => {};
  const fiche = ficheFictive({ historique: [etapeFictive({ id: 2, type: "Appel" })] });
  afficher(
    clientSimule({
      lireLaFiche: async () => fiche,
      changerLeStatut: () => new Promise((resoudre) => (repondre = () => resoudre({ faite: true, fiche: ficheFictive({ ...fiche, statut: "Refusee", passagesPermis: [] }) }))),
    }),
  );

  fireEvent.click(within(await screen.findByRole("group", { name: "Passer au statut :" })).getByRole("button", { name: "Refusée" }));

  const corriger = screen.getByRole("button", { name: "Corriger l'étape : Appel, 10/11/2026 10:00" });
  await waitFor(() => expect(corriger.hasAttribute("disabled")).toBe(true));
  repondre();
  await waitFor(() => expect(screen.getByRole("button", { name: "Corriger l'étape : Appel, 10/11/2026 10:00" }).hasAttribute("disabled")).toBe(false));
});

test("la clôture d'une relance entre dans l'historique, avec son issue, son destinataire et son échéance (#14)", async () => {
  afficher(
    clientSimule({
      lireLaFiche: async () =>
        ficheFictive({
          relances: [relanceFictive({ etat: "Faite", destinataire: contactFictif() }), relanceFictive({ id: 8, etat: "Abandonnee", echeance: "2026-04-10" })],
          historique: [
            clotureFictive(),
            clotureFictive({ id: 4, relance: 8, etat: "Abandonnee", echeance: "2026-04-10", destinataire: null, survenuLe: "2026-04-10T08:00:00Z" }),
          ],
        }),
    }),
  );

  await screen.findByRole("heading", { name: "Historique" });
  const lignes = within(document.querySelector<HTMLElement>("ol.historique")!).getAllByRole("listitem").map((ligne) => ligne.textContent);
  expect(lignes).toEqual([
    "27/03/2026 23:30Candidature envoyée",
    "03/04/2026 10:00Relance faite, à Jeanne Martin : échéance du vendredi 3 avril 2026",
    "10/04/2026 10:00Relance abandonnée, sans destinataire : échéance du vendredi 10 avril 2026",
  ]);
  // Une clôture ne se corrige pas.
  expect(screen.queryByRole("button", { name: /Corriger l'étape/u })).toBeNull();
});

test("la fiche suit la relance et les contacts de l'entreprise de la candidature (#14)", async () => {
  const client = clientSimule({ listerLesContacts: vi.fn(async () => [contactFictif()]) });
  afficher(client);

  expect(await screen.findByRole("heading", { name: "Relance" })).toBeDefined();
  expect(await screen.findByRole("heading", { name: "Contacts de Lumière Verte SA" })).toBeDefined();
  expect(await screen.findByText("Jeanne Martin")).toBeDefined();
  expect(client.listerLesContacts).toHaveBeenCalledWith(1);
  fireEvent.click(screen.getByRole("button", { name: "Planifier une relance" }));
  // Le seul contact de l'entreprise est proposé d'office.
  expect((screen.getByLabelText("Destinataire") as HTMLSelectElement).value).toBe("4");
});

// L'aide d'une relance sans destinataire dit « ajoutez-en un plus bas » : les contacts restent sous elle, dans sa colonne.
test("à gauche ce qu'on fait, les contacts sous la relance ; à droite l'historique, lu en dernier", async () => {
  const { container } = afficher();
  await screen.findByRole("heading", { name: "Historique" });

  const titres = (parent: Element | undefined) => [...(parent?.querySelectorAll("h3") ?? [])].map((titre) => titre.textContent);
  const [gauche, droite] = [...container.querySelector(".colonnes-de-la-fiche")!.children];
  expect(titres(gauche)).toEqual(["Faire avancer la candidature", "Relance", "Contacts de Lumière Verte SA", "Noter un entretien ou un échange"]);
  expect(titres(droite)).toEqual(["Historique"]);
});
