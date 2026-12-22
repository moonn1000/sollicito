// Une base abîmée au lancement, dans la vraie fenêtre (#96, ADR-0024), en version de test : le dialogue y est remplacé par
// un fichier du dossier de données, et un point d'arrêt permet de tuer l'exe à chaque étape. Le dossier de données est un
// dossier temporaire, jamais celui de l'utilisateur. L'exe se tue par son PID.
import { existsSync } from "node:fs";
import { copyFile, mkdir, mkdtemp, open, readdir, readFile, rm, writeFile } from "node:fs/promises";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { DatabaseSync } from "node:sqlite";
import type { Page } from "playwright-core";
import { afterAll, beforeAll, beforeEach, expect, test } from "vitest";
import { attendre, lancerLaFenetre, lancerSansFenetre } from "./outils/fenetre.ts";

const CONNECTEE = "Connectée à l'API locale.";
const QUESTION = /^Votre base ne s'ouvre plus\. Restaurer la copie du \d{1,2}(er)? [a-zéû]+ \d{4} à \d{2}:\d{2} \?$/u;

// Le même dossier de données sert à tous les tests, remis en état avant chacun : l'installation se tire de son chemin, et
// seules les copies de cette installation se proposent. La réserve garde ce que chaque test y remet.
let dossier = "";
let reserve = "";
let abimee: Buffer;

async function fichiers(chemin: string): Promise<string[]> {
  return existsSync(chemin) ? (await readdir(chemin)).sort() : [];
}

async function saisir(page: Page, entreprise: string, poste: string) {
  await page.getByRole("button", { name: "Nouvelle candidature" }).click();
  await page.getByLabel("Entreprise").fill(entreprise);
  await page.getByLabel("Poste").fill(poste);
  await page.getByLabel("Date et heure d'envoi").fill("2026-03-27T10:00");
  await page.getByRole("button", { name: "Enregistrer la candidature" }).click();
  await page.getByText(`Candidature enregistrée : ${poste}, chez ${entreprise}.`).waitFor();
  await page.getByRole("row").nth(1).waitFor();
}

// La base relue par le SQLite de Node, l'exe arrêté : son contrôle d'intégrité et ses postes.
function relire(fichier: string): { integrite: string; postes: string[] } {
  const base = new DatabaseSync(fichier, { readOnly: true });
  try {
    const integrite = (base.prepare("PRAGMA integrity_check").get() as { integrity_check: string }).integrity_check;
    const lignes = base.prepare("SELECT Poste FROM Candidatures ORDER BY Poste").all() as { Poste: string }[];
    return { integrite, postes: lignes.map((ligne) => ligne.Poste) };
  } finally {
    base.close();
  }
}

async function questions(): Promise<string[]> {
  const fichier = join(dossier, "restaurations-demandees.txt");
  const lignes = existsSync(fichier) ? (await readFile(fichier, "utf8")).split(/\r?\n/u) : [];
  return lignes.filter((ligne) => ligne.startsWith("Votre base ne s'ouvre plus."));
}

async function direOui() {
  await writeFile(join(dossier, "restauration-a-confirmer.txt"), "restaurer", "utf8");
}

async function copiesBrutes(): Promise<string[]> {
  return (await fichiers(join(dossier, "Sauvegardes"))).filter((nom) => /^sollicito-avant-restauration-\d{8}-\d{9}-brute\.db$/u.test(nom));
}

// Aucun reste : ni copie de travail, ni fichier provisoire. La sauvegarde n'a pas changé.
async function sansReste() {
  expect((await fichiers(dossier)).filter((nom) => nom.includes(".restauration"))).toEqual([]);
  expect((await fichiers(join(dossier, "Sauvegardes"))).filter((nom) => nom.endsWith(".partielle"))).toEqual([]);
}

async function rienNAChange() {
  expect((await readFile(join(dossier, "sollicito.db"))).equals(abimee)).toBe(true);
  for (const nom of await fichiers(join(reserve, "Sauvegardes"))) {
    expect((await readFile(join(dossier, "Sauvegardes", nom))).equals(await readFile(join(reserve, "Sauvegardes", nom)))).toBe(true);
  }
  await sansReste();
}

beforeAll(async () => {
  dossier = await mkdtemp(join(tmpdir(), "sollicito-base-abimee-"));
  reserve = await mkdtemp(join(tmpdir(), "sollicito-base-abimee-reserve-"));
  const fenetre = await lancerLaFenetre({ dossierDeDonnees: dossier });
  try {
    const { page } = fenetre;
    await page.getByText(CONNECTEE).waitFor();
    await saisir(page, "Atelier Azur fictif", "Comptable A");
    await page.getByRole("button", { name: "Réglages" }).click();
    await page.getByRole("button", { name: "Sauvegarder maintenant" }).click();
    await page.getByText("Copie du jour faite.").waitFor();
    await page.getByRole("button", { name: "Tableau de bord" }).click();
    await saisir(page, "Beta Logistique fictif", "Chauffeur B");
  } finally {
    // Tuée, et non fermée : sa copie de fermeture referait la copie du jour, avec B.
    await fenetre.tuer();
  }

  // Le journal WAL se reporte dans la base et s'efface, puis l'en-tête s'écrase : elle ne s'ouvre plus.
  const base = new DatabaseSync(join(dossier, "sollicito.db"));
  base.exec("PRAGMA wal_checkpoint(TRUNCATE)");
  base.close();
  await copyFile(join(dossier, "sollicito.db"), join(reserve, "sollicito.db"));
  const flux = await open(join(reserve, "sollicito.db"), "r+");
  await flux.write(Buffer.alloc(100, 0x5a), 0, 100, 0);
  await flux.close();
  abimee = await readFile(join(reserve, "sollicito.db"));
  await mkdir(join(reserve, "Sauvegardes"));
  for (const nom of await fichiers(join(dossier, "Sauvegardes"))) {
    await copyFile(join(dossier, "Sauvegardes", nom), join(reserve, "Sauvegardes", nom));
  }
  expect(await fichiers(join(reserve, "Sauvegardes"))).toHaveLength(1);
});

beforeEach(async () => {
  for (const nom of await fichiers(dossier)) {
    if (/^sollicito\.db|^sauvegardes\.json$|^Sauvegardes$|\.txt$/u.test(nom)) {
      await rm(join(dossier, nom), { recursive: true, force: true, maxRetries: 20, retryDelay: 250 });
    }
  }
  await copyFile(join(reserve, "sollicito.db"), join(dossier, "sollicito.db"));
  await mkdir(join(dossier, "Sauvegardes"));
  for (const nom of await fichiers(join(reserve, "Sauvegardes"))) {
    await copyFile(join(reserve, "Sauvegardes", nom), join(dossier, "Sauvegardes", nom));
  }
});

afterAll(async () => {
  for (const chemin of [dossier, reserve]) {
    await rm(chemin, { recursive: true, force: true, maxRetries: 20, retryDelay: 500 });
  }
});

test("sur le oui, la base abîmée se restaure et la fenêtre s'ouvre dans le même lancement", async () => {
  await direOui();
  const fenetre = await lancerLaFenetre({ dossierDeDonnees: dossier });
  try {
    const { page } = fenetre;
    await page.getByText(CONNECTEE).waitFor();
    await page.getByRole("row").nth(1).waitFor();
    expect(await page.getByRole("cell", { name: "Comptable A" }).count()).toBe(1);
    expect(await page.getByRole("cell", { name: "Chauffeur B" }).count()).toBe(0);
    expect(await fenetre.fermer()).toBe(0);
  } finally {
    await fenetre.nettoyer();
  }

  const posees = await questions();
  expect(posees).toHaveLength(1);
  expect(posees[0]).toMatch(QUESTION);
  expect(relire(join(dossier, "sollicito.db"))).toEqual({ integrite: "ok", postes: ["Comptable A"] });
  const brutes = await copiesBrutes();
  expect(brutes).toHaveLength(1);
  expect((await readFile(join(dossier, "Sauvegardes", brutes[0]!))).equals(abimee)).toBe(true);
  await sansReste();
});

test("sur le non, Sollicito se ferme sans rien changer, et le lancement suivant repose la question", async () => {
  for (const attendues of [1, 2]) {
    const { code, sortieDErreur } = await lancerSansFenetre(dossier).attendreLaFin();
    expect(code).toBe(1);
    expect(sortieDErreur).toBe("");
    expect(await questions()).toHaveLength(attendues);
    await rienNAChange();
  }
});

test("sans aucune copie utilisable, un message le dit, et rien ne change", async () => {
  await rm(join(dossier, "Sauvegardes"), { recursive: true });
  await direOui();

  const { code, sortieDErreur } = await lancerSansFenetre(dossier).attendreLaFin();

  expect(code).toBe(1);
  // Les lettres accentuées s'y lisent sur un ou deux octets, selon la page de code de Windows.
  expect(sortieDErreur).toMatch(/Votre base est ab.{1,2}m.{1,2}e et ne s'ouvre plus\. Sollicito n'a trouv.{1,2} aucune sauvegarde utilisable et n'a rien chang.{1,2}\./u);
  expect(sortieDErreur).not.toContain(":\\");
  expect(await questions()).toEqual([]);
  expect((await readFile(join(dossier, "sollicito.db"))).equals(abimee)).toBe(true);
});

// Ce que l'arrêt laisse : la base abîmée telle quelle, ou la base restaurée. Les deux premières étapes passent dès la
// recherche de la copie, avant la question.
const ETAPES: { etape: string; question: boolean; restauree: boolean; copieBrute: boolean }[] = [
  { etape: "CopieDeTravailEcrite", question: false, restauree: false, copieBrute: false },
  { etape: "CopieDeTravailVerifiee", question: false, restauree: false, copieBrute: false },
  { etape: "PorteFermee", question: true, restauree: false, copieBrute: false },
  { etape: "CopieDAvantEcrite", question: true, restauree: false, copieBrute: false },
  { etape: "CopieDAvantFaite", question: true, restauree: false, copieBrute: true },
  { etape: "PendantLeRemplacement", question: true, restauree: false, copieBrute: true },
  { etape: "BaseRemplacee", question: true, restauree: true, copieBrute: true },
];

test.each(ETAPES)(
  "un arrêt brutal à l'étape $etape laisse la base abîmée telle quelle, et la question revient, ou la base restaurée",
  async ({ etape, question, restauree, copieBrute }) => {
    await direOui();
    const arretee = lancerSansFenetre(dossier, { SOLLICITO_TEST_ARRET_RESTAURATION: etape });
    try {
      for (let essai = 1; !existsSync(join(dossier, "restauration-arretee.txt")); essai++) {
        expect(essai, "l'étape n'a pas été atteinte").toBeLessThan(240);
        await attendre(125);
      }
    } finally {
      await arretee.tuer();
    }
    expect(await readFile(join(dossier, "restauration-arretee.txt"), "utf8")).toBe(etape);
    expect(await questions()).toHaveLength(question ? 1 : 0);
    await rm(join(dossier, "restauration-a-confirmer.txt"));

    if (restauree) {
      // La base est restaurée : la fenêtre s'ouvre, sans autre question.
      const relancee = await lancerLaFenetre({ dossierDeDonnees: dossier });
      try {
        await relancee.page.getByText(CONNECTEE).waitFor();
        await relancee.page.getByRole("row").nth(1).waitFor();
        expect(await relancee.fermer()).toBe(0);
      } finally {
        await relancee.nettoyer();
      }
      expect(await questions()).toHaveLength(1);
      expect(relire(join(dossier, "sollicito.db"))).toEqual({ integrite: "ok", postes: ["Comptable A"] });
      await sansReste();
    } else {
      expect((await lancerSansFenetre(dossier).attendreLaFin()).code).toBe(1);
      expect(await questions()).toHaveLength(question ? 2 : 1);
      await rienNAChange();
    }

    const brutes = await copiesBrutes();
    expect(brutes).toHaveLength(copieBrute ? 1 : 0);
    for (const nom of brutes) {
      expect((await readFile(join(dossier, "Sauvegardes", nom))).equals(abimee)).toBe(true);
    }
  },
);
