// Les variables WEBVIEW2_* (#121 ; ADR-0003, « Conséquences ») : la version de test se lance avec deux d'entre elles,
// l'une qui déplacerait le profil du navigateur intégré, l'autre qui lui ajouterait un argument. La fenêtre les efface
// avant de créer le navigateur. Le dossier de données et l'autre dossier de profil sont des dossiers temporaires neufs :
// jamais ceux de l'utilisateur. Le débogage distant de la version de test passe par ses propres arguments, pas par ces
// variables : l'effacement ne le coupe pas.
import { existsSync } from "node:fs";
import { mkdtemp, readdir, rm } from "node:fs/promises";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { afterAll, beforeAll, expect, test } from "vitest";
import { lancerLaFenetre, type FenetreLancee } from "./outils/fenetre.ts";

// Une marque reconnaissable, que l'argument ajouté mettrait dans l'agent utilisateur du navigateur intégré.
const MARQUE = "SollicitoSurchargeWebView2";

let autreProfil = "";
let fenetre: FenetreLancee;

beforeAll(async () => {
  autreProfil = await mkdtemp(join(tmpdir(), "sollicito-autre-profil-"));
  fenetre = await lancerLaFenetre({
    environnement: {
      WEBVIEW2_USER_DATA_FOLDER: autreProfil,
      // Windows lit les noms sans tenir compte de la casse : une variable écrite autrement compte aussi.
      WebView2_Additional_Browser_Arguments: `--user-agent=${MARQUE}`,
    },
  });
});

afterAll(async () => {
  await fenetre?.nettoyer();
  if (autreProfil !== "") {
    await rm(autreProfil, { recursive: true, force: true, maxRetries: 20, retryDelay: 500 });
  }
});

test("une variable WEBVIEW2_* n'ajoute aucun argument au navigateur intégré", async () => {
  const agent = await fenetre.page.evaluate(() => navigator.userAgent);

  expect(agent).not.toContain(MARQUE);
});

test("une variable WEBVIEW2_* ne déplace pas le profil, qui naît dans le dossier de données", async () => {
  expect(existsSync(join(fenetre.dossierDeDonnees, "WebView2", "EBWebView"))).toBe(true);
  expect(await readdir(autreProfil)).toEqual([]);
});
