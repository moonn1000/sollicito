// La notification d'une relance échue (#31, ADR-0023) dans la vraie fenêtre, version de test. Le dossier de données est un
// dossier temporaire neuf : jamais celui de l'utilisateur. La version de test note la notification dans un fichier au lieu
// de l'afficher : aucune ne paraît à l'écran. Un premier lancement crée une relance échue fictive et règle la case ; un
// second pose le dernier jour traité du rappel à la veille, pour que le changement de jour parte à la première
// vérification, une minute après le lancement. Le passage de minuit lui-même se prouve côté .NET, sous une horloge de test.
import { existsSync } from "node:fs";
import { mkdtemp, readFile, rm } from "node:fs/promises";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { afterAll, beforeAll, expect, test } from "vitest";
import { attendre, lancerLaFenetre, type FenetreLancee } from "./outils/fenetre.ts";

const CONNECTEE = "Connectée à l'API locale.";
const CASE = "Prévenir par une notification de Windows quand une relance est échue";
const NOTIFICATIONS = "notifications.txt";

let dossier = "";
let fenetre: FenetreLancee | undefined;

beforeAll(async () => {
  dossier = await mkdtemp(join(tmpdir(), "sollicito-notification-"));
});

afterAll(async () => {
  await fenetre?.nettoyer();
  if (dossier !== "") {
    await rm(dossier, { recursive: true, force: true, maxRetries: 20, retryDelay: 500 });
  }
});

// Le jour d'avant aujourd'hui, heure du poste, en AAAA-MM-JJ.
function hier(): string {
  const jour = new Date();
  jour.setDate(jour.getDate() - 1);
  const deuxChiffres = (nombre: number) => String(nombre).padStart(2, "0");
  return `${jour.getFullYear()}-${deuxChiffres(jour.getMonth() + 1)}-${deuxChiffres(jour.getDate())}`;
}

test("la case de la notification s'enregistre dans les réglages, hors de la base", async () => {
  fenetre = await lancerLaFenetre({ dossierDeDonnees: dossier });
  const { page } = fenetre;
  await page.getByText(CONNECTEE).waitFor();

  // Une candidature envoyée le 27 mars 2026, sa relance à sept jours : échue.
  await page.getByRole("button", { name: "Nouvelle candidature" }).click();
  await page.getByLabel("Entreprise").fill("Lumière Verte SA");
  await page.getByLabel("Poste").fill("Comptable");
  await page.getByLabel("Date et heure d'envoi").fill("2026-03-27T09:00");
  await page.getByRole("button", { name: "Enregistrer la candidature", exact: true }).click();
  await page.getByRole("button", { name: "Comptable, chez Lumière Verte SA : ouvrir la fiche" }).click();
  await page.getByRole("button", { name: "Planifier une relance" }).click();
  await page.getByRole("button", { name: "Planifier la relance" }).click();
  await page.getByText("Relance planifiée.").waitFor();

  await page.getByRole("button", { name: "Réglages", exact: true }).click();
  const coche = page.getByLabel(CASE);
  expect(await coche.isChecked()).toBe(true);
  await coche.uncheck();
  await page.getByText("Notification des relances coupée.", { exact: true }).waitFor();
  expect(JSON.parse(await readFile(join(dossier, "reglages.json"), "utf8")).notificationsDesRelances).toBe(false);
  await coche.check();
  await page.getByText("Notification des relances activée.", { exact: true }).waitFor();
  expect(JSON.parse(await readFile(join(dossier, "reglages.json"), "utf8")).notificationsDesRelances).toBe(true);

  expect(await fenetre.fermer()).toBe(0);
  fenetre = undefined;
  // Rien n'est parti au lancement, ni pendant ce premier lancement.
  expect(existsSync(join(dossier, NOTIFICATIONS))).toBe(false);
});

test("au changement de jour, une seule notification part, avec le nombre et sans aucun nom", { timeout: 240_000 }, async () => {
  fenetre = await lancerLaFenetre({ dossierDeDonnees: dossier, environnement: { SOLLICITO_TEST_DERNIER_JOUR_TRAITE: hier() } });
  await fenetre.page.getByText(CONNECTEE).waitFor();

  const fichier = join(dossier, NOTIFICATIONS);
  const limite = Date.now() + 120_000;
  while (!existsSync(fichier)) {
    expect(Date.now() < limite, "Aucune notification n'est partie.").toBe(true);
    await attendre(1_000);
  }

  // Une vérification de plus au moins, le même jour : rien d'autre ne part.
  await attendre(75_000);
  expect(await readFile(fichier, "utf8")).toBe("Relances à faire | Une relance est échue. Retrouvez-la dans le tableau de bord de Sollicito.\r\n");
});
