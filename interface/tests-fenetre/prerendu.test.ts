// Les liens de prérendu et de préconnexion (#155) : un script de la page qui ajoutait un <link rel="prerender"> vers une
// autre origine faisait partir une requête vers elle, que ni la politique de sécurité du contenu ni le filtre des
// requêtes de la fenêtre ne retenaient. Un témoin TCP écoute sur 127.0.0.1, sur un autre port que l'API, donc une autre
// origine. Le prérendu n'y ouvre plus rien. Un <link rel="preconnect"> y ouvre encore une connexion, sans requête : c'est
// une limite écrite dans le modèle de menaces, que le second test garde.
import { createServer, type Server } from "node:net";
import { afterAll, beforeAll, expect, test } from "vitest";
import { attendre, lancerLaFenetre, type FenetreLancee } from "./outils/fenetre.ts";

let temoin: Server | undefined;
let portDuTemoin = 0;
const recu: { rel: string; quoi: string }[] = [];
let relCourant = "";
let fenetre: FenetreLancee;

beforeAll(async () => {
  const serveur = createServer((socket) => {
    const rel = relCourant;
    recu.push({ rel, quoi: "connexion" });
    socket.once("data", (donnees) => recu.push({ rel, quoi: donnees.toString("latin1").split("\r\n")[0] ?? "" }));
    socket.on("error", () => undefined);
    setTimeout(() => socket.destroy(), 2_000);
  });
  temoin = serveur;
  await new Promise<void>((resoudre) => serveur.listen(0, "127.0.0.1", () => resoudre()));
  const adresse = serveur.address();
  portDuTemoin = typeof adresse === "object" && adresse !== null ? adresse.port : 0;
  fenetre = await lancerLaFenetre();
});

afterAll(async () => {
  await fenetre?.nettoyer();
  await new Promise<void>((resoudre) => (temoin ? temoin.close(() => resoudre()) : resoudre()));
});

// Ajoute un lien de cette sorte vers le témoin, attend, puis rend ce que le témoin a reçu pendant ce temps.
async function essayer(rel: string) {
  relCourant = rel;
  await fenetre.page.evaluate(
    async ({ rel, adresse }) => {
      const lien = document.createElement("link");
      lien.rel = rel;
      lien.href = adresse;
      document.head.append(lien);
      await new Promise((resoudre) => setTimeout(resoudre, 4_000));
      lien.remove();
    },
    { rel, adresse: `http://127.0.0.1:${portDuTemoin}/essai-${rel}` },
  );
  await attendre(1_000);
  return recu.filter((evenement) => evenement.rel === rel).map((evenement) => evenement.quoi);
}

test("un lien de prérendu vers une autre origine n'y ouvre rien", async () => {
  expect(await essayer("prerender")).toEqual([]);
});

test("un lien de préconnexion vers une autre origine n'y envoie aucune requête", async () => {
  expect((await essayer("preconnect")).filter((quoi) => quoi !== "connexion")).toEqual([]);
});
