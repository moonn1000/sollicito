// Les crochets de démarrage de .NET (#120) : la variable DOTNET_STARTUP_HOOKS fait charger un assembly avant Main. La
// fenêtre les coupe (StartupHookSupport à false). La version de test se lance ici avec un crochet dont l'assembly
// n'existe pas : un exe qui honore les crochets s'arrête avant Main, faute de pouvoir le charger ; un exe qui les coupe
// n'en charge aucun, et la fenêtre s'ouvre. Le crochet vise un dossier temporaire neuf, jamais un assembly réel.
import { mkdtemp, rm } from "node:fs/promises";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { afterAll, beforeAll, expect, test } from "vitest";
import { lancerLaFenetre, type FenetreLancee } from "./outils/fenetre.ts";

let dossierDuCrochet = "";
let fenetre: FenetreLancee;

beforeAll(async () => {
  dossierDuCrochet = await mkdtemp(join(tmpdir(), "sollicito-crochet-"));
  fenetre = await lancerLaFenetre({
    environnement: { DOTNET_STARTUP_HOOKS: join(dossierDuCrochet, "CrochetAbsent.dll") },
  });
});

afterAll(async () => {
  await fenetre?.nettoyer();
  if (dossierDuCrochet !== "") {
    await rm(dossierDuCrochet, { recursive: true, force: true });
  }
});

test("un crochet de démarrage passé par DOTNET_STARTUP_HOOKS n'empêche pas la fenêtre de s'ouvrir", () => {
  expect(fenetre.page.url().startsWith(fenetre.origineDeLApi)).toBe(true);
  expect(fenetre.sortie()).not.toContain("Startup hook");
});
